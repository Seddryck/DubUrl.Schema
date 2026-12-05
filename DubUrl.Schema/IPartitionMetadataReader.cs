using System.Collections.Immutable;
using System.Data.Common;
using DubUrl.Discovery;

namespace DubUrl.Schema;

/// <summary>Optional provider access to explicit partition layouts during schema discovery.</summary>
public interface IPartitionMetadataReader
{
    /// <summary>Reads representable layouts and reports gaps for the selected scope.</summary>
    /// <remarks>Report incomplete coverage if strategy, bounds, ownership or child-specific features
    /// cannot be represented. Only return layouts whose entire declaration is known.</remarks>
    Task<PartitionMetadata> ReadPartitionsAsync(DbConnection connection, DiscoveryOptions options,
        SchemaMetadata metadata, CancellationToken cancellationToken);
}

/// <summary>Partition layouts by parent identity, with coverage for the requested discovery scope.</summary>
/// <remarks>Available means every layout in scope was recovered. Absent means the provider verified
/// there are no layouts in scope. Layouts may also accompany incomplete coverage.</remarks>
public sealed class PartitionMetadata
{
    public MetadataCoverage Coverage { get; }
    public IReadOnlyDictionary<DatabaseObjectName, PartitionLayout> Layouts { get; }

    public PartitionMetadata(MetadataCoverage coverage,
        IReadOnlyDictionary<DatabaseObjectName, PartitionLayout>? layouts = null)
    {
        Coverage = coverage;
        Layouts = layouts?.ToImmutableDictionary() ?? ImmutableDictionary<DatabaseObjectName, PartitionLayout>.Empty;
        if (!Enum.IsDefined(coverage) || (coverage == MetadataCoverage.Absent && Layouts.Count > 0)
            || Layouts.Values.Any(layout => layout is null))
            throw new ArgumentException("Partition coverage and layouts must be consistent.");
    }
}
