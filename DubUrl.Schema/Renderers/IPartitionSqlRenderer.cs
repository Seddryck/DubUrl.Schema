using DubUrl.Querying.Dialects;

namespace DubUrl.Schema.Renderers;

/// <summary>Optional provider integration for physical partition layouts.</summary>
public interface IPartitionSqlRenderer
{
    /// <summary>Returns the ordered commands for the requested lifecycle operation.</summary>
    /// <remarks>Validate native key, bounds, version and dependency rules here.
    /// Each command is an execution boundary, including statements grouped into a procedural block.</remarks>
    PartitionCommandPlan PlanPartitions(IDialect dialect, PartitionPlanningContext context);
}

public enum PartitionOperation
{
    Create,
    Drop
}

/// <summary>The selected layout and the normal parent-table command for this phase.</summary>
/// <remarks>The provider can use, replace, or wrap the normal command. Schema still plans unrelated
/// objects and out-of-line constraints, comments and indexes. Drop commands must tolerate absence.</remarks>
public sealed record PartitionPlanningContext(Schema Schema, Table Table, PartitionLayout Layout,
    PartitionOperation Operation, SchemaSqlCommand DefaultTableCommand, SchemaCreationOptions Options);

/// <summary>A trusted provider command with the qualified identities it changes, including implicit effects.</summary>
public sealed record PartitionSqlCommand(SchemaSqlCommand Command, IReadOnlyList<DatabaseObjectName> AffectedObjects);

/// <summary>An ordered provider plan, or an unsupported result with a diagnostic.</summary>
public sealed class PartitionCommandPlan
{
    public bool IsSupported { get; }
    public string? Diagnostic { get; }
    public IReadOnlyList<PartitionSqlCommand> Commands { get; }

    public PartitionCommandPlan(IEnumerable<PartitionSqlCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        IsSupported = true;
        Commands = Array.AsReadOnly(commands.ToArray());
    }

    private PartitionCommandPlan(string diagnostic)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(diagnostic);
        Diagnostic = diagnostic;
        Commands = [];
    }

    public static PartitionCommandPlan Unsupported(string diagnostic) => new(diagnostic);
}
