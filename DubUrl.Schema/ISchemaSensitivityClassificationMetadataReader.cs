using System.Collections.Immutable;
using System.Data.Common;
using DubUrl.Discovery;

namespace DubUrl.Schema;

/// <summary>Optional provider capability for discovering column sensitivity classifications.</summary>
public interface ISchemaSensitivityClassificationMetadataReader : ISchemaMetadataReader
{
    /// <summary>Reads classifications for columns in the supplied metadata snapshot.</summary>
    Task<SchemaSensitivityClassificationMetadata> ReadSensitivityClassificationsAsync(DbConnection connection,
        DiscoveryOptions options, SchemaMetadata metadata, CancellationToken cancellationToken);
}

/// <summary>Discovered column sensitivity classifications and their coverage.</summary>
public sealed record SchemaSensitivityClassificationMetadata
{
    public MetadataCoverage Coverage { get; init; } = MetadataCoverage.Unsupported;
    public IReadOnlyDictionary<(MetadataName Table, string Column), ColumnSensitivityClassification> Columns { get; init; }
        = ImmutableDictionary<(MetadataName Table, string Column), ColumnSensitivityClassification>.Empty;
}
