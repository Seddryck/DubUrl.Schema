using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DubUrl.Schema.Constraints;

namespace DubUrl.Schema;
public class Column
{
    private readonly ImmutableSortedDictionary<string, string> annotations = ImmutableSortedDictionary<string, string>.Empty;

    public string Name { get; }
    /// <summary>Gets the scalar type.</summary>
    /// <value>The scalar type, or <see cref="System.Data.DbType.Object"/> for a structured column.</value>
    public System.Data.DbType Type { get; }
    /// <summary>Gets the literal default.</summary>
    /// <value>The literal value, DBNull.Value for an explicit SQL NULL, or null if omitted.</value>
    public object? DefaultValue { get; }
    public ColumnDefaultExpression? DefaultExpression { get; }
    public ConstraintCollection Constraints { get; }
    public string? Description { get; }
    public IReadOnlyDictionary<string, string> Annotations
    {
        get => annotations;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            annotations = value.ToImmutableSortedDictionary(StringComparer.Ordinal);
            if (annotations.Values.Any(annotation => annotation is null))
                throw new ArgumentException("Column annotations require string values.", nameof(value));
        }
    }
    private readonly IReadOnlyDictionary<string, string> tags = SchemaTags.Empty;

    /// <summary>Gets the column's case-sensitive string tags.</summary>
    /// <value>An immutable snapshot, empty by default.</value>
    public IReadOnlyDictionary<string, string> Tags
    {
        get => tags;
        init => tags = SchemaTags.Snapshot(value);
    }

    /// <summary>Gets the sensitivity classification, if one is assigned to this column.</summary>
    /// <value>The assigned classification, or null for an unclassified column.</value>
    public ColumnSensitivityClassification? SensitivityClassification { get; init; }

    public NativeDatabaseType? NativeType { get; }
    public StructuredColumnType? StructuredType { get; }
    public NativeTypeFallback NativeTypeFallback { get; }
    public ColumnGeneration? Generation { get; }

    private readonly int? fractionalSecondsPrecision;

    /// <summary>Gets the number of fractional digits in the declared temporal type.</summary>
    /// <value>The declared precision, or null when the provider chooses the default.</value>
    public int? FractionalSecondsPrecision
    {
        get => fractionalSecondsPrecision;
        init
        {
            if (value is < 0 or > 9)
                throw new ArgumentOutOfRangeException(nameof(value), "Fractional seconds precision must be between 0 and 9.");
            if (value is not null && (!SupportsFractionalSecondsPrecision(Type) || NativeType is not null))
                throw new ArgumentException("Fractional seconds precision requires a logical time or timestamp type without a native override.", nameof(value));
            fractionalSecondsPrecision = value;
        }
    }

    internal static bool SupportsFractionalSecondsPrecision(System.Data.DbType type)
        => type is System.Data.DbType.Time or System.Data.DbType.DateTime or System.Data.DbType.DateTime2 or System.Data.DbType.DateTimeOffset;

    public Column(string name, System.Data.DbType type, object? defaultValue, IConstraint[]? constraints,
        string? description, NativeDatabaseType? nativeType, NativeTypeFallback nativeTypeFallback, ColumnGeneration? generation)
        : this(name, type, defaultValue, constraints, description, nativeType, nativeTypeFallback, generation, null)
    { }

    public Column(string name, System.Data.DbType type, object? defaultValue = null, IConstraint[]? constraints = null,
        string? description = null, NativeDatabaseType? nativeType = null, NativeTypeFallback nativeTypeFallback = NativeTypeFallback.Error,
        ColumnGeneration? generation = null, ColumnDefaultExpression? defaultExpression = null)
        : this(name, type, defaultValue, constraints, description, nativeType, nativeTypeFallback, generation,
            defaultExpression, null, null, null)
    { }

    private protected Column(string name, System.Data.DbType type, object? defaultValue, IConstraint[]? constraints,
        string? description, NativeDatabaseType? nativeType, NativeTypeFallback nativeTypeFallback, ColumnGeneration? generation,
        ColumnDefaultExpression? defaultExpression, int? length, int? precision, int? scale)
    {
        ValidateDefaultDeclarations(defaultValue, defaultExpression, generation);
        defaultExpression?.ValidateDestination(type, length, precision, scale);

        (Name, Type, DefaultValue, DefaultExpression, Constraints, Description, NativeType, NativeTypeFallback, Generation) =
            (name, type, defaultValue, defaultExpression, CreateConstraints(constraints, defaultExpression),
                NormalizeDescription(description), nativeType, nativeTypeFallback, generation);
    }

    public Column(string name, StructuredColumnType structuredType, object? defaultValue = null,
        IConstraint[]? constraints = null, string? description = null, GeneratedColumnGeneration? generation = null)
        : this(name, System.Data.DbType.Object, defaultValue, constraints, description, generation: generation)
    {
        StructuredType = structuredType ?? throw new ArgumentNullException(nameof(structuredType));
        if (defaultValue is not (null or DBNull))
            throw new ArgumentException("Structured columns support only SQL NULL as a literal default.", nameof(defaultValue));
        ValidateStructuredNullability();
    }

    internal void ValidateStructuredNullability(bool isPrimaryKey = false)
    {
        isPrimaryKey |= Constraints.Get<PrimaryKeyConstraint>() is not null;
        var notNullable = isPrimaryKey || Constraints.Get<NotNullableConstraint>() is not null;
        if (Constraints.Get<NullableConstraint>() is not null
            && notNullable)
            throw new ArgumentException($"Structured column '{Name}' has conflicting nullability constraints.");
        if (DefaultValue is DBNull && notNullable)
            throw new ArgumentException($"Structured column '{Name}' cannot default to NULL.");
    }

    private static void ValidateDefaultDeclarations(object? defaultValue, ColumnDefaultExpression? defaultExpression,
        ColumnGeneration? generation)
    {
        switch (defaultValue, defaultExpression, generation)
        {
            case (ColumnDefaultExpression, _, _) or (not null, not null, _):
                throw new ArgumentException("Literal and expression defaults must be declared separately and are mutually exclusive.", nameof(defaultValue));
            case (not null, _, not null) or (_, not null, not null):
                throw new ArgumentException("A generated column cannot also define a default value.", nameof(generation));
        }
    }

    private static ConstraintCollection CreateConstraints(IConstraint[]? constraints, ColumnDefaultExpression? defaultExpression)
    {
        constraints ??= [];
        if (defaultExpression?.IsContext is true && !constraints.Any(constraint => constraint is NullableConstraint or NotNullableConstraint))
            constraints = [.. constraints, new NotNullableConstraint()];
        return new ConstraintCollection(constraints);
    }

    private static string? NormalizeDescription(string? description)
        => string.IsNullOrWhiteSpace(description) ? null : description;
}
