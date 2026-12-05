using System.Data;
using System.Globalization;
using DubUrl.Schema.Constraints;
using DubUrl.Schema.Documents.V1;

namespace DubUrl.Schema.Documents;

/// <summary>Converts domain schemas to the existing v1 contract, rejecting lossy conversions.</summary>
public sealed class SchemaDocumentExporter
{
    public SchemaDocument Map(Schema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        try
        {
            if (schema.Tables.Values.Any(table => table.PhysicalOptions is not null) ||
                schema.Indexes.Values.Any(index => index.Structure != DubUrl.Querying.Dialects.SchemaIndexStructure.Default))
                throw new NotSupportedException("Document v1 cannot represent physical table/index options.");
            var document = new SchemaDocument
            {
                Version = 1,
                Tables = schema.Tables.Values.Select(Table).ToList(),
                Indexes = schema.Indexes.Values.Select(index => new IndexDocument
                {
                    Identity = Name(index.Identity),
                    Table = Name(index.TableIdentity),
                    Unique = index.IsUnique,
                    Columns = index.Columns.Values.Select(column => new IndexColumnDocument
                    {
                        Name = column.Name,
                        Direction = column.SortDirection switch
                        {
                            IndexSortDirection.Ascending => "ascending",
                            IndexSortDirection.Descending => "descending",
                            _ => null
                        }
                    }).ToList()
                }).ToList(),
                Views = schema.Views.Values.Select(view => new ViewDocument
                {
                    Identity = Name(view.Identity),
                    Query = new ViewQueryDocument
                    {
                        Source = Name(view.Query.Source),
                        Projections = view.Query.Projections.Select(projection => new ViewProjectionDocument
                        { Expression = Expression(projection.Expression), Alias = projection.Alias }).ToList()
                    }
                }).ToList()
            };
            var diagnostics = new SchemaDocumentValidator().Validate(document);
            if (diagnostics.Any(item => item.Severity == SchemaDocumentDiagnosticSeverity.Error))
                throw new SchemaDocumentMappingException(diagnostics);
            return document;
        }
        catch (SchemaDocumentMappingException) { throw; }
        catch (Exception exception) when (exception is NotSupportedException or ArgumentException or OverflowException)
        { throw new SchemaDocumentMappingException("The schema contains a construct that v1 cannot represent without loss.", exception); }
    }

    private static TableDocument Table(Table table)
    {
        var result = new TableDocument
        {
            Identity = Name(table.Identity),
            Description = table.Description,
            Annotations = new Dictionary<string, string>(table.Annotations, StringComparer.Ordinal),
            Tags = table.Tags.Count == 0 ? null : new Dictionary<string, string>(table.Tags, StringComparer.Ordinal),
            Columns = table.Columns.Values.Select(Column).ToList(),
            Partitioning = table.Partitioning is { } layout ? PartitionDocumentMapping.Export(layout) : null,
            Hierarchy = table.Hierarchy is { } hierarchy
                ? new() { NodeKey = hierarchy.NodeKey, ParentColumnName = hierarchy.ParentColumnName, RequireParentExists = hierarchy.RequireParentExists }
                : null
        };
        foreach (var constraint in table.Constraints)
        {
            switch (constraint)
            {
                case PrimaryKeyConstraint pk:
                    if (result.PrimaryKey is not null) throw new NotSupportedException();
                    result.PrimaryKey = new() { Name = pk.Name, Columns = pk.Columns.Keys.ToList() }; break;
                case UniquenessConstraint unique:
                    result.UniqueConstraints.Add(new()
                    {
                        Name = unique.Name,
                        Columns = unique.Columns.Select(column => column.Name).ToList(),
                        NullPolicy = UniqueNullPolicyNames.Format(unique.NullPolicy)
                    }); break;
                case DubUrl.Schema.Constraints.ForeignKeyConstraint fk:
                    result.ForeignKeys.Add(new()
                    {
                        Name = fk.Name,
                        SourceColumns = fk.SourceColumns.ToList(),
                        TargetTable = Name(fk.TargetTable),
                        TargetColumns = fk.TargetColumns.ToList()
                    }); break;
                case CheckConstraint or PredicateCheckConstraint or MembershipCheckConstraint or RegexCheckConstraint:
                    result.Checks.Add(Check(constraint)); break;
                default: throw new NotSupportedException("Unsupported table constraint.");
            }
        }

        MapInlineUniqueKeys(table, result);
        NormalizePrimaryKey(table, result);
        return result;
    }

    private static void MapInlineUniqueKeys(Table table, TableDocument result)
    {
        foreach (var column in table.Columns.Values)
        {
            var unique = column.Constraints.Get<UniquenessConstraint>();
            if (unique?.Name is not null)
                result.UniqueConstraints.Add(new() { Name = unique.Name, Columns = [column.Name] });
        }
    }

    private static void NormalizePrimaryKey(Table table, TableDocument result)
    {
        if (result.PrimaryKey is null)
        {
            var inlineKeys = table.Columns.Values.Where(column => column.Constraints.Get<PrimaryKeyConstraint>() is not null).ToArray();
            if (inlineKeys.Length > 1)
                throw new NotSupportedException("Multiple inline primary keys require an explicit composite primary key.");
            if (inlineKeys is [var key])
                result.PrimaryKey = new() { Name = key.Constraints.Get<PrimaryKeyConstraint>()!.Name, Columns = [key.Name] };
        }
        foreach (var column in result.Columns.Where(column => result.PrimaryKey?.Columns.Contains(column.Name!) is true))
        {
            if (table.Columns[column.Name!].Constraints.Get<NullableConstraint>() is null)
                column.Nullable = false;
        }
    }

    private static ColumnDocument Column(Column column)
    {
        ValidateColumn(column);
        var result = new ColumnDocument
        {
            Name = column.Name,
            Type = column.StructuredType is null ? TypeName(column.Type) : null,
            StructuredType = column.StructuredType is { } structured ? StructuredTypeMapping.Export(structured) : null,
            Description = column.Description,
            Annotations = column.Annotations.Count == 0 ? null : new Dictionary<string, string>(column.Annotations, StringComparer.Ordinal),
            Tags = column.Tags.Count == 0 ? null : new Dictionary<string, string>(column.Tags, StringComparer.Ordinal),
            SensitivityClassification = column.SensitivityClassification is { } classification
                ? SensitivityClassificationMapping.Export(classification) : null,
            Nullable = !column.Constraints.OfType<NotNullableConstraint>().Any(),
            Default = ColumnDefaultLiteral(column),
            DefaultExpression = column.DefaultExpression is null ? null : DefaultExpressionMapping.Export(column.DefaultExpression),
            NativeType = column.NativeType is null ? null : new()
            {
                Name = column.NativeType.Name,
                Fallback = column.NativeTypeFallback == NativeTypeFallback.LogicalType ? "logical-type" : "error"
            }
        };
        MapColumnFacets(column, result);
        MapColumnGeneration(column, result);
        MapColumnConstraints(column, result);
        return result;
    }

    private static void ValidateColumn(Column column)
    {
        if (column.GetType() != typeof(Column) && column.GetType() != typeof(VarLengthColumn) && column.GetType() != typeof(NumericColumn))
            throw new NotSupportedException("Custom column types cannot be exported.");
        if (column.NativeType?.Dialects.Count > 0)
            throw new NotSupportedException("v1 does not encode native dialect scopes.");
        if (column.Constraints.OfType<NullableConstraint>().Any() && column.Constraints.OfType<NotNullableConstraint>().Any())
            throw new NotSupportedException("Conflicting nullability constraints cannot be exported.");
    }

    private static LiteralDocument? ColumnDefaultLiteral(Column column)
    {
        if (column.DefaultValue is null)
            return null;
        var literal = Literal(column.DefaultValue is DBNull ? null : column.DefaultValue);
        var usesColumnType = (column.DefaultValue, column.Type) switch
        {
            (string, DbType.AnsiString or DbType.AnsiStringFixedLength or DbType.StringFixedLength or DbType.Xml or DbType.Object) => true,
            (DateTime, DbType.Date or DbType.DateTime2) => true,
            (decimal, DbType.Currency or DbType.VarNumeric) => true,
            _ => false
        };
        if (usesColumnType)
            literal.Type = TypeName(column.Type);
        return literal;
    }

    private static void MapColumnFacets(Column column, ColumnDocument result)
    {
        result.FractionalSecondsPrecision = column.FractionalSecondsPrecision;
        if (column is VarLengthColumn length) result.Length = length.Length;
        if (column is NumericColumn numeric)
        { result.Precision = checked((byte)numeric.Precision); result.Scale = checked((byte)numeric.Scale); }
    }

    private static void MapColumnGeneration(Column column, ColumnDocument result)
    {
        if (column.Generation is IdentityColumnGeneration identity)
        {
            result.Identity = new() { Seed = identity.Seed, Increment = identity.Increment };
        }
        else if (column.Generation is ProviderDefaultIdentityColumnGeneration)
        {
            result.Identity = new() { Mode = "provider-defaults" };
        }
        else if (column.Generation is GeneratedColumnGeneration generated)
        {
            result.Generated = new()
            {
                Expression = Expression(generated.Expression),
                Storage = generated.Storage == GeneratedColumnStorage.Stored ? "stored" : "virtual"
            };
        }
        else if (column.Generation is not null)
        {
            throw new NotSupportedException();
        }
    }

    private static void MapColumnConstraints(Column column, ColumnDocument result)
    {
        foreach (var constraint in column.Constraints)
        {
            switch (constraint)
            {
                case NullableConstraint or NotNullableConstraint or PrimaryKeyConstraint: break;
                case UniquenessConstraint { Name: null }: result.Unique = true; break;
                case UniquenessConstraint: break;
                case CheckConstraint or PredicateCheckConstraint or MembershipCheckConstraint or RegexCheckConstraint: result.Checks.Add(Check(constraint)); break;
                default: throw new NotSupportedException("Unsupported column constraint.");
            }
        }
    }

    private static CheckDocument Check(IConstraint constraint) => constraint switch
    {
        CheckConstraint check => new()
        {
            Name = check.Name,
            Kind = "comparison",
            Left = Expression(check.Left),
            Operator = check.Operator,
            Right = Expression(check.Right)
        },
        PredicateCheckConstraint check => new()
        {
            Name = check.Name,
            Kind = "predicate",
            Predicate = CheckPredicateMapping.Export(check.Predicate)
        },
        MembershipCheckConstraint membership => new()
        {
            Name = membership.Name,
            Kind = "membership",
            Expression = Expression(membership.Expression),
            Values = membership.Values.Select(Literal).ToList(),
            NullBehavior = membership.NullBehavior == NullMembershipBehavior.MatchNull ? "match-null" : "sql-three-valued-logic"
        },
        RegexCheckConstraint regex => new()
        {
            Name = regex.Name,
            Kind = "regex",
            Expression = Expression(regex.Expression),
            Pattern = regex.Pattern,
            NullBehavior = regex.NullBehavior == RegexNullBehavior.RejectNull ? "reject-null" : "allow-null"
        },
        _ => throw new NotSupportedException()
    };
    private static ExpressionDocument Expression(Expression expression) => expression switch
    {
        ColumnIdentityExpression column => new() { Kind = "column", Name = column.Name },
        ColumnExpression column => new() { Kind = "column", Name = column.Column.Name },
        ValueExpression value => new() { Kind = "value", Value = Literal(value.Value) },
        FunctionExpression function => new()
        {
            Kind = "function",
            Function = function.Function,
            Arguments = function.Expressions.Select(Expression).ToList()
        },
        FunctionColumnIdentityExpression function => new()
        {
            Kind = "function",
            Function = function.Function,
            Arguments = [new() { Kind = "column", Name = function.Name }]
        },
        _ => throw new NotSupportedException("Unsupported expression.")
    };
    internal static LiteralDocument Literal(object? value) => value switch
    {
        null => new() { Type = "null" },
        byte[] binary => new() { Type = "binary", Value = Convert.ToBase64String(binary) },
        string text => new() { Type = "string", Value = text },
        bool boolean => new() { Type = "boolean", Value = boolean ? "true" : "false" },
        DateTime date => new() { Type = "datetime", Value = date.ToString("O", CultureInfo.InvariantCulture) },
        DateTimeOffset date => new() { Type = "datetime-offset", Value = date.ToString("O", CultureInfo.InvariantCulture) },
        TimeSpan time => new() { Type = "time", Value = time.ToString("c", CultureInfo.InvariantCulture) },
        Guid guid => new() { Type = "guid", Value = guid.ToString("D") },
        byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => new()
        {
            Type = value switch
            {
                byte => "byte",
                sbyte => "sbyte",
                short => "int16",
                ushort => "uint16",
                int => "int32",
                uint => "uint32",
                long => "int64",
                ulong => "uint64",
                float => "single",
                double => "double",
                _ => "decimal"
            },
            Value = Convert.ToString(value, CultureInfo.InvariantCulture)
        },
        _ => throw new NotSupportedException("Unsupported literal type.")
    };
    private static string TypeName(DbType type) => SchemaDocumentTypes.GetName(type);
    internal static DatabaseObjectNameDocument Name(DatabaseObjectName name) =>
        new() { Name = name.Name, Schema = name.Schema, Database = name.Database, Catalog = name.Catalog };
}
