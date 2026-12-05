using System.Data;
using DubUrl.Schema.Documents.V1;
using NUnit.Framework;

namespace DubUrl.Schema.Documents.Testing;

public class PartitionDocumentTests
{
    [TestCase(SchemaDocumentFormat.Json, PartitionStrategy.Range)]
    [TestCase(SchemaDocumentFormat.Yaml, PartitionStrategy.Range)]
    [TestCase(SchemaDocumentFormat.Json, PartitionStrategy.List)]
    [TestCase(SchemaDocumentFormat.Yaml, PartitionStrategy.List)]
    [TestCase(SchemaDocumentFormat.Json, PartitionStrategy.Hash)]
    [TestCase(SchemaDocumentFormat.Yaml, PartitionStrategy.Hash)]
    public void RoundTripPreservesStrategyKeyOrderBoundsIdentitiesAndOwnership(SchemaDocumentFormat format, PartitionStrategy strategy)
    {
        var parent = new DatabaseObjectName("sales", "warehouse", "reporting", "catalog");
        var child = new DatabaseObjectName("bucket", "archive", "reporting", "catalog");
        var support = new PartitionSupportObject(new("pool", "infra"), "placement", PartitionSupportOwnership.Shared);
        PartitionBounds bounds = strategy switch
        {
            PartitionStrategy.Range => new RangePartitionBounds(new([PartitionInfinity.Minimum, 1]),
                new([PartitionInfinity.Maximum, 3]), LowerInclusive: false, UpperInclusive: true),
            PartitionStrategy.List => new ListPartitionBounds([new(["north", 1]), new([null, 2])]),
            _ => new HashPartitionBounds(8, 3)
        };
        var layout = new PartitionLayout(strategy, ["region", "id"], [new(child, bounds)], [support]);
        var table = new Table(parent, [new Column("id", DbType.Int32), new Column("region", DbType.String)],
            null, null, null, null, null, layout);
        var exporter = new SchemaDocumentExporter();
        var writer = new SchemaDocumentWriter();
        using var encoded = new MemoryStream();
        writer.Write(encoded, exporter.Map(new([table])), format);
        encoded.Position = 0;
        var mapped = new SchemaDocumentMapper().Map(new SchemaDocumentReader().Read(encoded, format));
        var partitioning = mapped.GetTable(parent).Partitioning!;
        using var reencoded = new MemoryStream();
        writer.Write(reencoded, exporter.Map(mapped), format);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(partitioning.Strategy, Is.EqualTo(strategy));
            Assert.That(partitioning.Keys, Is.EqualTo(new[] { "region", "id" }));
            Assert.That(partitioning.Partitions.Single().Identity, Is.EqualTo(child));
            Assert.That(partitioning.SupportObjects.Single(), Is.EqualTo(support));
            Assert.That(reencoded.ToArray(), Is.EqualTo(encoded.ToArray()));
            switch (partitioning.Partitions.Single().Bounds)
            {
                case RangePartitionBounds range:
                    Assert.That(range.Lower.Values, Is.EqualTo(new object[] { PartitionInfinity.Minimum, 1 }));
                    Assert.That(range.Upper.Values, Is.EqualTo(new object[] { PartitionInfinity.Maximum, 3 }));
                    Assert.That(range.LowerInclusive, Is.False);
                    Assert.That(range.UpperInclusive, Is.True);
                    break;
                case ListPartitionBounds list:
                    Assert.That(list.Tuples[0].Values, Is.EqualTo(new object[] { "north", 1 }));
                    Assert.That(list.Tuples[1].Values, Is.EqualTo(new object?[] { null, 2 }));
                    break;
                default:
                    Assert.That(partitioning.Partitions.Single().Bounds, Is.EqualTo(new HashPartitionBounds(8, 3)));
                    break;
            }
        }
    }

    [TestCase("missing-key")]
    [TestCase("mixed-parameters")]
    [TestCase("duplicate-table-identity")]
    [TestCase("missing-ownership")]
    public void ValidatorRejectsInvalidPartitionDeclarations(string invalid)
    {
        var child = new TablePartitionDocument { Identity = new() { Name = "p0" }, Kind = "hash", Modulus = 2, Remainder = 0 };
        var layout = new PartitionLayoutDocument { Strategy = "hash", Keys = ["id"], Partitions = [child] };
        var table = new TableDocument { Identity = new() { Name = "parent" }, Columns = [new() { Name = "id", Type = "int32" }],
            Partitioning = layout };
        var document = new SchemaDocument { Version = 1, Tables = [table] };
        switch (invalid)
        {
            case "missing-key": layout.Keys = ["other"]; break;
            case "mixed-parameters": child.UpperInclusive = true; break;
            case "duplicate-table-identity":
                document.Tables.Add(new() { Identity = child.Identity!, Columns = table.Columns });
                break;
            case "missing-ownership":
                layout.SupportObjects.Add(new() { Identity = new() { Name = "pool" }, Kind = "placement" });
                break;
        }

        Assert.That(new SchemaDocumentValidator().Validate(document).Select(diagnostic => (diagnostic.Code, diagnostic.Path)),
            Does.Contain((SchemaDocumentDiagnosticCodes.InvalidPartitioning, "tables[0].partitioning")));
    }
}
