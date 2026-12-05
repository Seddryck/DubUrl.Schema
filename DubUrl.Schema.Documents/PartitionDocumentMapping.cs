using DubUrl.Schema.Documents.V1;

namespace DubUrl.Schema.Documents;

internal static class PartitionDocumentMapping
{
    internal static PartitionLayout Map(PartitionLayoutDocument document, SchemaDocumentValueConverter converter)
        => new(document.Strategy switch
        {
            "range" => PartitionStrategy.Range,
            "list" => PartitionStrategy.List,
            "hash" => PartitionStrategy.Hash,
            _ => throw new ArgumentException("Partition strategy must be range, list or hash.")
        },
        document.Keys,
        (document.Partitions ?? []).Select(child => MapChild(child, converter)),
        (document.SupportObjects ?? []).Select(MapSupport));

    private static TablePartition MapChild(TablePartitionDocument child, SchemaDocumentValueConverter converter)
    {
        ArgumentNullException.ThrowIfNull(child);
        var bounds = child switch
        {
            { Kind: "range", Values: null, Modulus: null, Remainder: null, Lower: { } lower, Upper: { } upper }
                => (PartitionBounds)new RangePartitionBounds(Tuple(lower, converter), Tuple(upper, converter),
                    child.LowerInclusive ?? true, child.UpperInclusive ?? false),
            { Kind: "list", Modulus: null, Remainder: null, Values: { } values } when !HasRangeFields(child)
                => new ListPartitionBounds(values.Select(tuple => Tuple(tuple, converter))),
            { Kind: "hash", Values: null, Modulus: { } modulus, Remainder: { } remainder } when !HasRangeFields(child)
                => new HashPartitionBounds(modulus, remainder),
            { Kind: "default", Values: null, Modulus: null, Remainder: null } when !HasRangeFields(child)
                => new DefaultPartitionBounds(),
            _ => throw new ArgumentException("A partition must supply the fields for its declared bounds kind.")
        };
        return new(Name(child.Identity), bounds);
    }

    private static bool HasRangeFields(TablePartitionDocument child)
        => child.Lower is not null || child.Upper is not null || child.LowerInclusive is not null || child.UpperInclusive is not null;

    private static PartitionSupportObject MapSupport(PartitionSupportObjectDocument support)
    {
        ArgumentNullException.ThrowIfNull(support);
        return new(Name(support.Identity), support.Kind!, support.Ownership switch
        {
            "table-owned" => PartitionSupportOwnership.TableOwned,
            "external" => PartitionSupportOwnership.External,
            "shared" => PartitionSupportOwnership.Shared,
            _ => throw new ArgumentException("Partition support ownership must be table-owned, external or shared.")
        });
    }

    internal static DatabaseObjectName Name(DatabaseObjectNameDocument? identity)
        => SchemaDocumentMapper.MapIdentity(identity ?? throw new ArgumentException("A partition object identity is required."));

    private static PartitionTuple Tuple(List<LiteralDocument> tuple, SchemaDocumentValueConverter converter)
    {
        ArgumentNullException.ThrowIfNull(tuple);
        return new(tuple.Select(literal => ReadValue(literal, converter)));
    }

    private static object? ReadValue(LiteralDocument literal, SchemaDocumentValueConverter converter)
    {
        ArgumentNullException.ThrowIfNull(literal);
        return literal switch
        {
            { Type: "minimum", Value: null } => PartitionInfinity.Minimum,
            { Type: "maximum", Value: null } => PartitionInfinity.Maximum,
            _ when converter.TryConvert(literal, out var value, out _) => value,
            _ => throw new ArgumentException("A partition tuple contains an invalid typed value.")
        };
    }

    internal static PartitionLayoutDocument Export(PartitionLayout layout) => new()
    {
        Strategy = layout.Strategy.ToString().ToLowerInvariant(),
        Keys = layout.Keys.ToList(),
        Partitions = layout.Partitions.Select(ExportChild).ToList(),
        SupportObjects = layout.SupportObjects.Select(support => new PartitionSupportObjectDocument
        {
            Identity = SchemaDocumentExporter.Name(support.Identity),
            Kind = support.Kind,
            Ownership = support.Ownership switch
            {
                PartitionSupportOwnership.TableOwned => "table-owned",
                PartitionSupportOwnership.External => "external",
                PartitionSupportOwnership.Shared => "shared",
                _ => throw new NotSupportedException("Unsupported partition ownership.")
            }
        }).ToList()
    };

    private static TablePartitionDocument ExportChild(TablePartition child)
    {
        var document = child.Bounds switch
        {
            RangePartitionBounds range => new TablePartitionDocument
            {
                Kind = "range", Lower = ExportTuple(range.Lower), Upper = ExportTuple(range.Upper),
                LowerInclusive = range.LowerInclusive, UpperInclusive = range.UpperInclusive
            },
            ListPartitionBounds list => new() { Kind = "list", Values = list.Tuples.Select(ExportTuple).ToList() },
            HashPartitionBounds hash => new() { Kind = "hash", Modulus = hash.Modulus, Remainder = hash.Remainder },
            DefaultPartitionBounds => new() { Kind = "default" },
            _ => throw new NotSupportedException("Unsupported partition bounds.")
        };
        document.Identity = SchemaDocumentExporter.Name(child.Identity);
        return document;
    }

    private static List<LiteralDocument> ExportTuple(PartitionTuple tuple)
        => tuple.Values.Select(value => value switch
        {
            PartitionInfinity.Minimum => new() { Type = "minimum" },
            PartitionInfinity.Maximum => new() { Type = "maximum" },
            _ => SchemaDocumentExporter.Literal(value)
        }).ToList();
}
