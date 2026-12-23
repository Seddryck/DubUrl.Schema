using DubUrl.Querying.Dialects;

namespace DubUrl.Schema;

/// <summary>An index on equality keys, whose columns have no sort direction.</summary>
public sealed class HashIndex : Index
{
    public HashIndex(string name, string tableName, string[] keys, bool isUnique = false)
        : this(new DatabaseObjectName(name), new DatabaseObjectName(tableName), keys, isUnique)
    { }

    public HashIndex(DatabaseObjectName identity, DatabaseObjectName tableIdentity, string[] keys, bool isUnique = false)
        : base(identity, tableIdentity, (keys ?? throw new ArgumentNullException(nameof(keys)))
            .Select(key => new IndexColumn(key)).ToArray(), isUnique, SchemaIndexStructure.Hash)
    { }

    public IEnumerable<string> Keys => Columns.Keys;
}
