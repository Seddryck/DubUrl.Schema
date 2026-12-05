using DubUrl.Querying.Dialects;

namespace DubUrl.Schema.Renderers;

internal static class PartitionPlanning
{
    internal static void RequireProvider(IDialect dialect, Schema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        if (dialect.SchemaSqlRenderer is not IPartitionSqlRenderer
            && schema.Tables.Values.FirstOrDefault(table => table.Partitioning is not null) is { } table)
            throw Unsupported(dialect, table, "The provider does not implement partition planning.");
    }

    internal static IReadOnlyList<SchemaSqlCommand> Plan(IDialect dialect, PartitionPlanningContext context)
    {
        var renderer = (IPartitionSqlRenderer)dialect.SchemaSqlRenderer;
        var plan = renderer.PlanPartitions(dialect, context);
        if (plan is null || !plan.IsSupported)
            throw Unsupported(dialect, context.Table, plan?.Diagnostic ?? "The provider did not return a partition plan.");

        var managed = context.Layout.Partitions.Select(partition => partition.Identity)
            .Concat(context.Layout.SupportObjects.Where(support => support.Ownership == PartitionSupportOwnership.TableOwned)
                .Select(support => support.Identity))
            .Append(context.Table.Identity).ToHashSet();
        var affected = new HashSet<DatabaseObjectName>();
        foreach (var entry in plan.Commands)
        {
            if (entry?.Command is null || string.IsNullOrWhiteSpace(entry.Command.CommandText)
                || entry.AffectedObjects is not { Count: > 0 } || entry.AffectedObjects.Any(identity => !managed.Contains(identity)))
                throw Unsupported(dialect, context.Table, "A partition command is empty or changes an object outside the layout's ownership.");
            affected.UnionWith(entry.AffectedObjects);
        }

        if (!affected.SetEquals(managed))
            throw Unsupported(dialect, context.Table, "The partition plan does not account for every managed object.");
        return plan.Commands.Select(entry => entry.Command).ToArray();
    }

    private static NotSupportedException Unsupported(IDialect dialect, Table table, string reason)
        => new($"Partitioning on table '{table.Identity}' for '{dialect.GetType().Name}': {reason}");
}
