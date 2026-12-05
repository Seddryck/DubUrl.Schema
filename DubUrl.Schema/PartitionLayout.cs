using System.Collections.Immutable;

namespace DubUrl.Schema;

public enum PartitionStrategy
{
    Range = 1,
    List,
    Hash
}

/// <summary>Special range endpoints. These are distinct from literal strings.</summary>
public enum PartitionInfinity
{
    Minimum,
    Maximum
}

public enum PartitionSupportOwnership
{
    TableOwned = 1,
    External,
    Shared
}

/// <summary>Identifies a provider-specific support object by its role and full identity.</summary>
/// <remarks>External and shared objects are pre-existing, read-only dependencies of this layout.</remarks>
public sealed record PartitionSupportObject(DatabaseObjectName Identity, string Kind, PartitionSupportOwnership Ownership);

public sealed record TablePartition(DatabaseObjectName Identity, PartitionBounds Bounds);

/// <summary>An ordered tuple of typed literal values or range infinity markers.</summary>
public sealed class PartitionTuple
{
    private readonly ImmutableArray<object?> values;

    public PartitionTuple(IEnumerable<object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        this.values = values.Select(SnapshotValue).ToImmutableArray();
        if (this.values.IsEmpty)
            throw new ArgumentException("A partition tuple requires at least one value.", nameof(values));
    }

    public IReadOnlyList<object?> Values => values.Select(SnapshotValue).ToImmutableArray();

    internal int Count => values.Length;
    internal bool ContainsRangeOnlyValue => values.Any(value => value is PartitionInfinity);
    internal bool ContainsNull => values.Any(value => value is null);

    private static object? SnapshotValue(object? value) => value switch
    {
        null or string or bool or byte or sbyte or short or ushort or int or uint or long or ulong
            or decimal or DateTime or DateTimeOffset or TimeSpan or Guid => value,
        float single when float.IsFinite(single) => single,
        double number when double.IsFinite(number) => number,
        byte[] binary => binary.ToArray(),
        PartitionInfinity marker when Enum.IsDefined(marker) => marker,
        _ => throw new ArgumentException("Partition tuples require supported scalar literals or range endpoints.")
    };
}

public abstract record PartitionBounds;
public sealed record RangePartitionBounds(PartitionTuple Lower, PartitionTuple Upper,
    bool LowerInclusive = true, bool UpperInclusive = false) : PartitionBounds;
public sealed record HashPartitionBounds(int Modulus, int Remainder) : PartitionBounds;
public sealed record DefaultPartitionBounds : PartitionBounds;

public sealed record ListPartitionBounds : PartitionBounds
{
    public ListPartitionBounds(IEnumerable<PartitionTuple> tuples)
    {
        ArgumentNullException.ThrowIfNull(tuples);
        Tuples = tuples.ToImmutableArray();
    }

    public ImmutableArray<PartitionTuple> Tuples { get; }
}

/// <summary>An explicit layout for the containing table, with keys and children in declaration order.</summary>
public sealed class PartitionLayout
{
    public PartitionStrategy Strategy { get; }
    public ImmutableArray<string> Keys { get; }
    public ImmutableArray<TablePartition> Partitions { get; }
    public ImmutableArray<PartitionSupportObject> SupportObjects { get; }

    public PartitionLayout(PartitionStrategy strategy, IEnumerable<string> keys, IEnumerable<TablePartition> partitions,
        IEnumerable<PartitionSupportObject>? supportObjects = null)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(partitions);
        if (!Enum.IsDefined(strategy))
            throw new ArgumentException("An explicit partition strategy is required.", nameof(strategy));

        Strategy = strategy;
        Keys = keys.ToImmutableArray();
        Partitions = partitions.ToImmutableArray();
        SupportObjects = supportObjects?.ToImmutableArray() ?? [];
        if (Keys.IsEmpty || Keys.Any(string.IsNullOrWhiteSpace) || Keys.Distinct(StringComparer.Ordinal).Count() != Keys.Length)
            throw new ArgumentException("Partition keys must be nonempty and unique.", nameof(keys));
        if (Partitions.IsEmpty)
            throw new ArgumentException("A partition layout requires at least one partition.", nameof(partitions));

        var identities = new HashSet<DatabaseObjectName>();
        ValidatePartitions(Partitions, identities);
        ValidateSupportObjects(SupportObjects, identities);
    }

    private void ValidatePartitions(ImmutableArray<TablePartition> partitions, HashSet<DatabaseObjectName> identities)
    {
        var hashes = new HashSet<HashPartitionBounds>();
        var hasDefault = false;
        foreach (var child in partitions)
        {
            if (child?.Identity is null || !identities.Add(child.Identity))
                throw new ArgumentException("Partition identities must be present and unique.", nameof(partitions));
            if (!ValidateBounds(child.Bounds, hashes, ref hasDefault))
                throw new ArgumentException($"Partition '{child.Identity}' has missing or inconsistent {Strategy} bounds.", nameof(partitions));
        }
    }

    private static void ValidateSupportObjects(ImmutableArray<PartitionSupportObject> supportObjects, HashSet<DatabaseObjectName> identities)
    {
        foreach (var support in supportObjects)
        {
            if (support?.Identity is null || !identities.Add(support.Identity)
                || string.IsNullOrWhiteSpace(support.Kind) || !Enum.IsDefined(support.Ownership))
                throw new ArgumentException("Partition support objects require unique identities, a kind and explicit ownership.", nameof(supportObjects));
        }
    }

    internal void ValidateTable(DatabaseObjectName identity, IEnumerable<string> columns)
    {
        var names = columns.ToHashSet(StringComparer.Ordinal);
        if (Keys.Any(key => !names.Contains(key)))
            throw new ArgumentException($"Partition keys on '{identity}' must reference existing columns.");
        if (Partitions.Any(child => child.Identity == identity) || SupportObjects.Any(support => support.Identity == identity))
            throw new ArgumentException($"Partition and support identities cannot reuse their parent table identity '{identity}'.");
    }

    private bool ValidateBounds(PartitionBounds bounds, HashSet<HashPartitionBounds> hashes, ref bool hasDefault)
    {
        if (bounds is DefaultPartitionBounds && Strategy is PartitionStrategy.Range or PartitionStrategy.List)
        {
            if (hasDefault)
                return false;
            hasDefault = true;
            return true;
        }

        return (Strategy, bounds) switch
        {
            (PartitionStrategy.Range, RangePartitionBounds range) =>
                IsRangeTuple(range.Lower) && IsRangeTuple(range.Upper),
            (PartitionStrategy.List, ListPartitionBounds list) =>
                !list.Tuples.IsEmpty && list.Tuples.All(tuple => tuple is not null && tuple.Count == Keys.Length && !tuple.ContainsRangeOnlyValue),
            (PartitionStrategy.Hash, HashPartitionBounds hash) =>
                hash.Modulus > 0 && hash.Remainder >= 0 && hash.Remainder < hash.Modulus && hashes.Add(hash),
            _ => false
        };
    }

    private bool IsRangeTuple(PartitionTuple? tuple)
        => tuple is not null && tuple.Count == Keys.Length && !tuple.ContainsNull;
}

internal sealed class PartitionIdentityRegistry(IEnumerable<DatabaseObjectName> existing)
{
    private readonly HashSet<DatabaseObjectName> relations = existing.ToHashSet();
    private readonly HashSet<DatabaseObjectName> children = [];
    private readonly Dictionary<DatabaseObjectName, PartitionSupportObject> supportObjects = [];

    internal void Add(PartitionLayout layout)
    {
        foreach (var child in layout.Partitions)
        {
            if (relations.Contains(child.Identity) || supportObjects.ContainsKey(child.Identity) || children.Contains(child.Identity))
                throw new ArgumentException($"Partition identity '{child.Identity}' is already declared.");
        }

        foreach (var support in layout.SupportObjects)
        {
            if (relations.Contains(support.Identity) || children.Contains(support.Identity)
                || (supportObjects.TryGetValue(support.Identity, out var previous)
                    && (support.Ownership == PartitionSupportOwnership.TableOwned || previous != support)))
                throw new ArgumentException($"Partition support object '{support.Identity}' has conflicting declarations or ownership.");
        }

        children.UnionWith(layout.Partitions.Select(child => child.Identity));
        foreach (var support in layout.SupportObjects)
            supportObjects.TryAdd(support.Identity, support);
    }
}
