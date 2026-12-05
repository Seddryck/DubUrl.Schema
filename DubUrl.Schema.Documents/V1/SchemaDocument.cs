namespace DubUrl.Schema.Documents.V1;

public sealed class SchemaDocument : ISchemaDocument
{
    public const int SupportedVersion = 1;

    public int Version { get; set; }
    public List<TableDocument> Tables { get; set; } = [];
    public List<IndexDocument> Indexes { get; set; } = [];
    public List<ViewDocument> Views { get; set; } = [];
}

public sealed class DatabaseObjectNameDocument
{
    public string? Catalog { get; set; }
    public string? Database { get; set; }
    public string? Schema { get; set; }
    public string? Name { get; set; }
}

public sealed class TableDocument
{
    public DatabaseObjectNameDocument Identity { get; set; } = new();
    public string? Description { get; set; }
    public Dictionary<string, string>? Annotations { get; set; }
    public Dictionary<string, string>? Tags { get; set; }
    public List<ColumnDocument> Columns { get; set; } = [];
    public PrimaryKeyDocument? PrimaryKey { get; set; }
    public HierarchyDocument? Hierarchy { get; set; }
    public PartitionLayoutDocument? Partitioning { get; set; }
    public List<UniqueConstraintDocument> UniqueConstraints { get; set; } = [];
    public List<CheckDocument> Checks { get; set; } = [];
    public List<ForeignKeyDocument> ForeignKeys { get; set; } = [];
}

public sealed class HierarchyDocument
{
    public string? NodeKey { get; set; }
    public string? ParentColumnName { get; set; }
    public bool? RequireParentExists { get; set; }
}

public sealed class ColumnDocument
{
    public string? Name { get; set; }
    public string? Type { get; set; }
    public StructuredColumnTypeDocument? StructuredType { get; set; }
    public int? Length { get; set; }
    public byte? Precision { get; set; }
    public byte? Scale { get; set; }
    public int? FractionalSecondsPrecision { get; set; }
    public bool? Nullable { get; set; }
    public bool? Unique { get; set; }
    public LiteralDocument? Default { get; set; }
    public DefaultExpressionDocument? DefaultExpression { get; set; }
    public string? Description { get; set; }
    public Dictionary<string, string>? Annotations { get; set; }
    public Dictionary<string, string>? Tags { get; set; }
    public SensitivityClassificationDocument? SensitivityClassification { get; set; }
    public NativeTypeDocument? NativeType { get; set; }
    public IdentityColumnDocument? Identity { get; set; }
    public GeneratedColumnDocument? Generated { get; set; }
    public List<CheckDocument> Checks { get; set; } = [];
}

public sealed class SensitivityClassificationDocument
{
    public string? Label { get; set; }
    public string? LabelId { get; set; }
    public string? InformationType { get; set; }
    public string? InformationTypeId { get; set; }
    public string? Rank { get; set; }
}

public sealed class StructuredColumnTypeDocument
{
    public string? Storage { get; set; }
    public StructuredTypeDocument? Shape { get; set; }
}

public sealed class StructuredTypeDocument
{
    public string? Kind { get; set; }
    public string? Type { get; set; }
    public StructuredTypeDocument? ObjectShape { get; set; }
    public StructuredTypeDocument? Element { get; set; }
    public bool? ElementNullable { get; set; }
    public StructuredTypeDocument? Key { get; set; }
    public StructuredTypeDocument? Value { get; set; }
    public bool? ValueNullable { get; set; }
    public List<StructFieldDocument>? Fields { get; set; }
    public int? Dimensions { get; set; }
}

public sealed class StructFieldDocument
{
    public string? Name { get; set; }
    public StructuredTypeDocument? Type { get; set; }
    public bool? Nullable { get; set; }
}

public sealed class DefaultExpressionDocument
{
    public string? Kind { get; set; }
    public int? FractionalSecondsPrecision { get; set; }
    public string? Representation { get; set; }
    public string? ByteOrder { get; set; }
    public DatabaseObjectNameDocument? Sequence { get; set; }
}

public sealed class NativeTypeDocument
{
    public string? Name { get; set; }
    public string Fallback { get; set; } = "error";
}

public sealed class IdentityColumnDocument
{
    public string? Mode { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    [YamlDotNet.Serialization.YamlIgnore]
    public long Seed { get => ResolveNumericSetting(DeclaredSeed); set => DeclaredSeed = value; }

    [System.Text.Json.Serialization.JsonIgnore]
    [YamlDotNet.Serialization.YamlIgnore]
    public long Increment { get => ResolveNumericSetting(DeclaredIncrement); set => DeclaredIncrement = value; }

    [System.Text.Json.Serialization.JsonPropertyName("seed")]
    [YamlDotNet.Serialization.YamlMember(Alias = "seed")]
    public long? DeclaredSeed { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("increment")]
    [YamlDotNet.Serialization.YamlMember(Alias = "increment")]
    public long? DeclaredIncrement { get; set; }

    private long ResolveNumericSetting(long? value)
        => Mode != "provider-defaults" ? value ?? 1
            : throw new InvalidOperationException("Provider-managed identity has no numeric seed or increment.");
}

public sealed class GeneratedColumnDocument
{
    public ExpressionDocument Expression { get; set; } = new();
    public string Storage { get; set; } = "stored";
}

public sealed class LiteralDocument
{
    public string? Type { get; set; }
    public string? Value { get; set; }
}

public sealed class ExpressionDocument
{
    public string? Kind { get; set; }
    public string? Name { get; set; }
    public string? Function { get; set; }
    public LiteralDocument? Value { get; set; }
    public List<ExpressionDocument> Arguments { get; set; } = [];
}

public sealed class CheckPredicateDocument
{
    public string? Kind { get; set; }
    public string? Name { get; set; }
    public string? QuoteStyle { get; set; }
    public string? Operator { get; set; }
    public LiteralDocument? Value { get; set; }
    public List<CheckPredicateDocument> Operands { get; set; } = [];
}

public sealed class CheckDocument
{
    public CheckPredicateDocument? Predicate { get; set; }
    public string? Name { get; set; }
    public string? Kind { get; set; }
    public ExpressionDocument? Left { get; set; }
    public string? Operator { get; set; }
    public ExpressionDocument? Right { get; set; }
    public ExpressionDocument? Expression { get; set; }
    public List<LiteralDocument> Values { get; set; } = [];
    public string? NullBehavior { get; set; }
    public string? Pattern { get; set; }
}

public sealed class PrimaryKeyDocument
{
    public string? Name { get; set; }
    public List<string> Columns { get; set; } = [];
}

public sealed class UniqueConstraintDocument
{
    public string? Name { get; set; }
    public List<string> Columns { get; set; } = [];
    public string? NullPolicy { get; set; }
}

public sealed class ForeignKeyDocument
{
    public string? Name { get; set; }
    public List<string> SourceColumns { get; set; } = [];
    public DatabaseObjectNameDocument TargetTable { get; set; } = new();
    public List<string> TargetColumns { get; set; } = [];
}

public sealed class IndexDocument
{
    public DatabaseObjectNameDocument Identity { get; set; } = new();
    public DatabaseObjectNameDocument Table { get; set; } = new();
    public bool Unique { get; set; }
    public List<IndexColumnDocument> Columns { get; set; } = [];
}

public sealed class IndexColumnDocument
{
    public string? Name { get; set; }
    public string? Direction { get; set; }
}

public sealed class ViewDocument
{
    public DatabaseObjectNameDocument Identity { get; set; } = new();
    public ViewQueryDocument Query { get; set; } = new();
}

public sealed class ViewQueryDocument
{
    public DatabaseObjectNameDocument Source { get; set; } = new();
    public List<ViewProjectionDocument> Projections { get; set; } = [];
}

public sealed class ViewProjectionDocument
{
    public ExpressionDocument Expression { get; set; } = new();
    public string? Alias { get; set; }
}
