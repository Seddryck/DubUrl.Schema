using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Didot.Core.TemplateEngines;
using Didot.Core;
using System.Reflection;
using DubUrl.Querying.TypeMapping;
using DubUrl.Schema.Templating;
using DubUrl.Querying.Dialects;
using DubUrl.Querying.Dialects.Renderers;
using DubUrl.Querying.Dialects.Functions;
using DubUrl.Schema.Constraints;

namespace DubUrl.Schema.Renderers;

public class CreateSchemaRenderer : RendererEngine
{
    public CreateSchemaRenderer(IDialect dialect, NativeTypeRegistry? nativeTypes = null)
        : this(dialect, nativeTypes, false)
    { }

    public CreateSchemaRenderer(IDialect dialect, NativeTypeRegistry? nativeTypes, bool dropIdentitySequences)
        : this(dialect, nativeTypes, dropIdentitySequences, true)
    { }

    internal CreateSchemaRenderer(IDialect dialect, NativeTypeRegistry? nativeTypes, bool dropIdentitySequences,
        bool includeIdentityPrerequisites, bool defaultsAlreadyPlanned = false)
        : this(dialect.DbTypeMapper, dialect.SqlFunctionMapper, CreateSchemaHelpers(dialect, nativeTypes ?? NativeTypeRegistry.Default,
            dropIdentitySequences, includeIdentityPrerequisites, defaultsAlreadyPlanned))
    {
        nativeTypes ??= NativeTypeRegistry.Default;
        AddFormatter("tabledescription", value => value is TableViewModel { Description: not null } table && dialect.SchemaSqlRenderer is ITableDescriptionSqlRenderer renderer
            ? renderer.RenderTableDescription(dialect, new(table.Identity.Name, table.Identity.Schema, table.Identity.Database, table.Identity.Catalog), table.Description) : "");
        AddFormatter("tableoptions", value => value is TableViewModel table && dialect.SchemaSqlRenderer is ISchemaCommandSqlRenderer renderer
            ? renderer.RenderTableOptions(dialect, table.Columns.Any(column => column.HasDefault)) : "");
        AddFormatter("columncomment", value => dialect.SchemaSqlRenderer.RenderColumnComment(dialect, (string)value!));
        AddFormatter("check", value => RenderCheck(value, dialect));
        AddFormatter("predicatecheck", value => RenderPredicateCheck((PredicateCheckConstraint)value!, dialect));
        AddFormatter("membership", value => RenderMembership(value, dialect));
        AddFormatter("regex", value => RenderRegex(value, dialect));
        AddFormatter("columntype", value => RenderColumnType(value, dialect, nativeTypes));
        AddFormatter("columnspec", value => RenderColumnSpecification(value, dialect, nativeTypes));
    }

    private static IDictionary<string, Func<object?, string>> CreateSchemaHelpers(IDialect dialect, NativeTypeRegistry nativeTypes,
        bool dropExisting, bool includeIdentityPrerequisites, bool defaultsAlreadyPlanned)
    {
        var helpers = CreateIndexRenderer.CreateIndexHelpers(dialect);
        helpers.Add("identityprerequisites", value =>
        {
            if (value is TableViewModel table)
            {
                if (table.RequiresExplicitUniquePlan && !table.ExplicitUniqueConstraintsPlanned)
                    throw new NotSupportedException("Explicit UNIQUE constraints require schema-level planning.");
                if (!defaultsAlreadyPlanned)
                    ColumnDefaultPlanning.Apply(dialect, nativeTypes, table);
                PrepareColumnPlans(table, dialect, nativeTypes);
            }
            return includeIdentityPrerequisites ? RenderIdentityPrerequisites(value, dialect, dropExisting) : "";
        });
        return helpers;
    }

    private static string RenderCheck(object? value, IDialect dialect)
    {
        if (value is not CheckConstraint constraint)
            throw new ArgumentException("The check formatter requires a check constraint.", nameof(value));

        return $"{RenderExpression(constraint.Left, dialect)} {constraint.Operator} {RenderExpression(constraint.Right, dialect)}";
    }

    private static string RenderPredicateCheck(PredicateCheckConstraint check, IDialect dialect)
        => CheckPredicateSqlRenderer.Render(check.Predicate, dialect);

    internal static IReadOnlyList<SchemaCheckDefinition> RenderTableChecks(TableViewModel table, IDialect dialect)
    {
        IEnumerable<SchemaCheckDefinition> Render(CheckConstraint[] comparisons, PredicateCheckConstraint[] predicates,
            MembershipCheckConstraint[] memberships, RegexCheckConstraint[] regexes)
            => comparisons.Select(check => new SchemaCheckDefinition(check.Name, RenderCheck(check, dialect)))
                .Concat(predicates.Select(check => new SchemaCheckDefinition(check.Name, RenderPredicateCheck(check, dialect))))
                .Concat(memberships.Select(check => new SchemaCheckDefinition(check.Name, RenderMembership(check, dialect))))
                .Concat(regexes.Select(check => new SchemaCheckDefinition(check.Name, RenderRegex(check, dialect))));

        return table.Columns.Where(column => column.RenderChecks)
            .SelectMany(column => Render(column.Checks, column.PredicateChecks, column.MembershipChecks, column.RegexChecks))
            .Concat(Render(table.Checks, table.PredicateChecks, table.MembershipChecks, table.RegexChecks)).ToArray();
    }

    private static string RenderExpression(Expression expression, IDialect dialect)
        => SqlExpressionRenderer.Render(expression, dialect);

    internal static string RenderColumnType(object? value, IDialect dialect, NativeTypeRegistry nativeTypes)
    {
        if (value is not ColumnViewModel column)
            throw new ArgumentException("The column type formatter requires a column view model.", nameof(value));
        return SelectColumnType(column, dialect, nativeTypes).Type;
    }

    private static (string Type, bool IsNative) SelectColumnType(ColumnViewModel column, IDialect dialect, NativeTypeRegistry nativeTypes)
    {
        if (column.Source.FractionalSecondsPrecision is { } precision)
        {
            var type = (dialect.SchemaSqlRenderer as ITemporalColumnSqlRenderer)
                ?.RenderTemporalColumnType(dialect, column.Source.Type, precision);
            return (type ?? throw new NotSupportedException(
                $"Dialect '{dialect.GetType().Name}' cannot render {column.Type} with fractional seconds precision {precision}."), false);
        }
        if (column.Source.StructuredType is not null)
            return (column.PlannedStructuredType ?? throw new NotSupportedException("A structured type requires a table-aware provider plan."), false);
        if (column.NativeType is { } native)
        {
            if (nativeTypes.TryResolve(dialect, native, out var nativeType))
                return (nativeType, true);
            if (column.NativeTypeFallback != NativeTypeFallback.LogicalType)
            {
                throw new NotSupportedException(
                    $"Native type '{native.Name}' is not supported by dialect '{dialect.GetType().Name}'.");
            }
        }

        return (dialect.DbTypeMapper.ToDictionary()[column.Type].ToString()!, false);
    }

    private static string RenderColumnSpecification(object? value, IDialect dialect, NativeTypeRegistry nativeTypes)
    {
        if (value is not ColumnViewModel column)
            throw new ArgumentException("The column specification formatter requires a column view model.", nameof(value));

        if (column.PlannedSpecification is not null) return column.PlannedSpecification;
        var type = ResolveColumnType(column, dialect, nativeTypes);
        return RenderGeneration(column, dialect, type.SqlType);
    }

    internal static ColumnTypeResolution ResolveColumnType(ColumnViewModel column, IDialect dialect, NativeTypeRegistry nativeTypes)
    {
        var (type, isNative) = SelectColumnType(column, dialect, nativeTypes);
        var renderer = dialect.SchemaSqlRenderer;
        var resolution = column.Source.StructuredType is null && column.Source.FractionalSecondsPrecision is null
            ? renderer.ResolveColumnType(dialect, type, column.DeclaredLength, column.Precision, column.Scale, isNative)
            : new ColumnTypeResolution(type, StringLengthEnforcement.Unknown);

        if (column.IsKey)
            renderer.ValidateKeyColumn(dialect, resolution.SqlType, column.TableIdentity?.ToString() ?? "unknown", column.Name);

        return resolution;
    }

    internal static string PlanStructuredType(TableViewModel table, ColumnViewModel column,
        StructuredColumnType type, IDialect dialect)
    {
        var label = $"Structured column '{table.Identity}.{column.Name}'";
        var isPrimaryKey = column.Source.Constraints.Get<PrimaryKeyConstraint>() is not null
            || table.PrimaryKey?.Columns.Any(key => key.Name == column.Name) is true;
        column.Source.ValidateStructuredNullability(isPrimaryKey);
        if (type.Shape.HasUnknownNullability)
            throw new NotSupportedException($"{label} has incomplete nested nullability.");

        bool? nullable = isPrimaryKey || column.NotNullable is not null ? false : column.Nullable is not null ? true : null;
        if (dialect.SchemaSqlRenderer is not IStructuredColumnSqlRenderer renderer)
            throw new NotSupportedException($"{label} requires a provider that supports structured types.");

        var sql = renderer.RenderStructuredType(dialect,
            new(table.Identity, column.Source, type, nullable, column.IsKey, table.PhysicalOptions));
        if (string.IsNullOrWhiteSpace(sql))
            throw new NotSupportedException($"{label} has no provider type plan for the requested {type.Storage} storage.");
        return sql;
    }

    private static string RenderGeneration(ColumnViewModel column, IDialect dialect, string type)
        => column.Generation switch
        {
            null => type,
            ProviderDefaultIdentityColumnGeneration when dialect.SchemaSqlRenderer is IProviderDefaultIdentitySqlRenderer identity =>
                identity.RenderProviderDefaultIdentity(dialect, type),
            IdentityColumnGeneration when dialect.SchemaSqlRenderer is ISequenceIdentitySqlRenderer sequence =>
                sequence.RenderIdentityColumn(dialect, IdentityContext(column), type),
            IdentityColumnGeneration identity => dialect.SchemaSqlRenderer.RenderIdentity(
                dialect, type, identity.Seed, identity.Increment),
            GeneratedColumnGeneration generated => dialect.SchemaSqlRenderer.RenderGenerated(
                dialect, type, RenderExpression(generated.Expression, dialect),
                generated.Storage == GeneratedColumnStorage.Stored),
            _ => throw new NotSupportedException(
                $"Column generation '{column.Generation.GetType().Name}' is not supported by dialect '{dialect.GetType().Name}'.")
        };

    private static void PrepareColumnPlans(TableViewModel table, IDialect dialect, NativeTypeRegistry nativeTypes)
    {
        foreach (var column in table.Columns)
        {
            column.PlannedSpecification = null;
            column.RenderedClauses = ColumnDefinitionClauses.None;
            column.PlannedStructuredType = column.Source.StructuredType is { } type
                ? PlanStructuredType(table, column, type, dialect) : null;
        }
        if (dialect.SchemaSqlRenderer is not IColumnDefinitionSqlRenderer renderer) return;
        var primaryColumns = table.PrimaryKey?.Columns.Select(column => column.Name).ToArray()
            ?? table.Columns.Where(column => column.PrimaryKey is not null).Select(column => column.Name).ToArray();
        foreach (var column in table.Columns)
        {
            var context = ColumnContext(table, column, primaryColumns, dialect, nativeTypes);
            var plan = renderer.RenderColumnDefinition(dialect, context);
            if (plan is null) continue;
            ValidateColumnPlan(table, column, primaryColumns, plan);
            column.PlannedSpecification = plan.Specification;
            column.RenderedClauses = plan.Clauses;
        }
    }

    private static ColumnDefinitionContext ColumnContext(TableViewModel table, ColumnViewModel column,
        string[] primaryColumns, IDialect dialect, NativeTypeRegistry nativeTypes)
    {
        var identity = table.Identity;
        return new(new(identity.Name, identity.Schema, identity.Database, identity.Catalog),
            column.Name, ResolveColumnType(column, dialect, nativeTypes).SqlType, primaryColumns,
            table.PrimaryKey?.Name ?? column.PrimaryKey?.Name, table.PrimaryKey is not null,
            column.Nullable is not null, column.NotNullable is not null, column.Unique is not null,
            GenerationContext(column, dialect),
            column.HasDefault ? RenderDefault(column, value => dialect.Renderer.Render(value, "value")) : null,
            column.Checks.Select(check => RenderCheck(check, dialect))
                .Concat(column.MembershipChecks.Select(check => RenderMembership(check, dialect)))
                .Concat(column.RegexChecks.Select(check => RenderRegex(check, dialect))).ToArray(), column.Description);
    }

    private static ColumnGenerationContext? GenerationContext(ColumnViewModel column, IDialect dialect)
        => column.Generation switch
        {
            IdentityColumnGeneration identity => new(true, identity.Seed, identity.Increment),
            GeneratedColumnGeneration generated => new(false,
                Expression: RenderExpression(generated.Expression, dialect), Stored: generated.Storage == GeneratedColumnStorage.Stored),
            _ => null
        };

    private static string RenderDefault(ColumnViewModel column, Func<object?, string> literalRenderer)
        => column.Source.DefaultExpression is not null
            ? column.PlannedDefaultExpression ?? throw new ColumnDefaultPlanningException(
                ColumnDefaultPlanningException.Incomplete, "The typed default requires provider planning.")
            : column.DefaultValue is DBNull ? "NULL" : literalRenderer(column.DefaultValue);

    private static void ValidateColumnPlan(TableViewModel table, ColumnViewModel column,
        string[] primaryColumns, ColumnDefinitionPlan plan)
    {
        if (!table.PortableKeys && (plan.Clauses.HasFlag(ColumnDefinitionClauses.PrimaryKey)
            || plan.Clauses.HasFlag(ColumnDefinitionClauses.Unique)))
            throw new NotSupportedException("Column and table definition plans cannot both own primary/unique clauses.");
        if (string.IsNullOrWhiteSpace(plan.Specification))
            throw new NotSupportedException("A column definition plan requires a SQL specification.");
        if (column.Generation is not null && !plan.Clauses.HasFlag(ColumnDefinitionClauses.Generation))
            throw new NotSupportedException("A column definition plan must account for declared generation.");
        if (plan.Clauses.HasFlag(ColumnDefinitionClauses.PrimaryKey)
            && (primaryColumns.Length != 1 || primaryColumns[0] != column.Name))
            throw new NotSupportedException("A column definition plan can consume only its own single-column primary key.");
    }

    private static IdentityColumnContext IdentityContext(ColumnViewModel column)
    {
        var table = column.TableIdentity ?? throw new NotSupportedException("Sequence-backed identities require a containing table.");
        return new(table.Name, column.Name, table.Schema, table.Database, table.Catalog);
    }

    private static string RenderIdentityPrerequisites(object? value, IDialect dialect, bool dropExisting)
    {
        if (dialect.SchemaSqlRenderer is not ISequenceIdentitySqlRenderer sequence) return "";
        if (value is not TableViewModel table) throw new ArgumentException("Identity prerequisites require a table view model.");
        var statements = string.Join("\r\n", table.Columns.Where(column => column.Generation is IdentityColumnGeneration && !column.RenderedClauses.HasFlag(ColumnDefinitionClauses.Generation)).Select(column =>
        {
            var identity = (IdentityColumnGeneration)column.Generation!;
            return sequence.RenderIdentityPrerequisite(dialect, IdentityContext(column), identity.Seed, identity.Increment, dropExisting);
        }));
        return statements.Length == 0 ? "" : statements + "\r\n";
    }

    protected CreateSchemaRenderer(IDbTypeMapper typeMapper, ISqlFunctionMapper sqlFunctionMapper, IDictionary<string, Func<object?, string>> helpers)
        : base(typeof(CreateSchemaRenderer).Assembly, $"{typeof(CreateSchemaRenderer).Namespace}.Templates.CreateTables.sql.hbs")
    {
        AddPartial("createIndex", CreateIndexRenderer.StatementTemplate);
        AddPartial("uniqueConstraint", $"{typeof(CreateSchemaRenderer).Namespace}.Templates.UniqueConstraint.sql.hbs");
        AddFormatter("tabledescription", _ => "");
        AddFormatter("tableoptions", _ => "");
        AddFormatter("columndefault", value => RenderDefault((ColumnViewModel)value!, helpers["value"]));
        if (!helpers.ContainsKey("identityprerequisites"))
            AddFormatter("identityprerequisites", _ => "");
        AddMappings("dbtype", typeMapper.ToDictionary());
        AddMappings("function", sqlFunctionMapper.ToDictionary());
        foreach (var helper in helpers)
            AddFormatter(helper.Key, helper.Value);
    }

    private static string RenderMembership(object? value, IDialect dialect)
    {
        if (value is not MembershipCheckConstraint constraint)
            throw new ArgumentException("The membership formatter requires a membership check constraint.", nameof(value));

        var expression = constraint.Expression switch
        {
            ColumnIdentityExpression column => dialect.SchemaSqlRenderer.RenderIdentifier(dialect, column.Name),
            FunctionColumnIdentityExpression function =>
                $"{SqlExpressionRenderer.ResolveFunction(function.Function, dialect.SqlFunctionMapper)}({dialect.SchemaSqlRenderer.RenderIdentifier(dialect, function.Name)})",
            _ => throw new ArgumentException(
                $"Expression type '{constraint.Expression.GetType().Name}' is not supported for membership checks.",
                nameof(value))
        };
        var values = constraint.Values
            .Where(item => item is not null)
            .Select(item => dialect.Renderer.Render(item, "value"))
            .ToArray();
        var matchNull = constraint.NullBehavior == NullMembershipBehavior.MatchNull
                        && constraint.Values.Any(item => item is null);

        if (values.Length == 0)
            return $"{expression} IS NULL";

        var membership = $"{expression} IN ({string.Join(", ", values)})";
        return matchNull ? $"({membership} OR {expression} IS NULL)" : membership;
    }

    private static string RenderRegex(object? value, IDialect dialect)
    {
        if (value is not RegexCheckConstraint constraint)
            throw new ArgumentException("The regex formatter requires a regex check constraint.", nameof(value));

        var expression = constraint.Expression switch
        {
            ColumnIdentityExpression column => dialect.Renderer.Render(column.Name, "identity"),
            FunctionColumnIdentityExpression function =>
                $"{SqlExpressionRenderer.ResolveFunction(function.Function, dialect.SqlFunctionMapper)}({dialect.Renderer.Render(function.Name, "identity")})",
            _ => throw new ArgumentException(
                $"Expression type '{constraint.Expression.GetType().Name}' is not supported for regex checks.",
                nameof(value))
        };
        var pattern = dialect.Renderer.Render(constraint.Pattern, "value");
        var predicate = dialect.SchemaSqlRenderer.RenderRegex(dialect, expression, pattern);

        return constraint.NullBehavior == RegexNullBehavior.RejectNull
            ? $"({expression} IS NOT NULL AND {predicate})"
            : predicate;
    }
}
