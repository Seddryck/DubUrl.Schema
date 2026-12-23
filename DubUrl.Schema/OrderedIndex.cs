using DubUrl.Querying.Dialects;

namespace DubUrl.Schema;

/// <summary>A column index supporting ordered keys and optional uniqueness.</summary>
public sealed class OrderedIndex : Index
{
    public bool UseProviderDefault => Structure == SchemaIndexStructure.Default;

    public OrderedIndex(string name, string tableName, IndexColumn[] columns, bool isUnique = false,
        bool useProviderDefault = true)
        : this(new DatabaseObjectName(name), new DatabaseObjectName(tableName), columns, isUnique, useProviderDefault)
    { }

    public OrderedIndex(DatabaseObjectName identity, DatabaseObjectName tableIdentity, IndexColumn[] columns,
        bool isUnique = false, bool useProviderDefault = true)
        : base(identity, tableIdentity, columns, isUnique,
            useProviderDefault ? SchemaIndexStructure.Default : SchemaIndexStructure.Ordered)
    { }
}
