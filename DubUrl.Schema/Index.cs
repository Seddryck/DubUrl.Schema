using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DubUrl.Schema.Constraints;
using DubUrl.Querying.Dialects;

namespace DubUrl.Schema;
public class Index : IIndex
{
    public string Name { get; }
    public string TableName { get; }
    public DatabaseObjectName Identity { get; }
    public DatabaseObjectName TableIdentity { get; }
    public OrderedImmutableDictionary<string, IndexColumn> Columns { get; }
    public bool IsUnique { get; }
    public DubUrl.Querying.Dialects.SchemaIndexStructure Structure { get; }

    /// <summary>Converts a legacy index into its equivalent typed model.</summary>
    public Index ToTypedIndex()
    {
        if (GetType() != typeof(Index))
            return this;

        return Structure switch
        {
            SchemaIndexStructure.Default or SchemaIndexStructure.Ordered =>
                new OrderedIndex(Identity, TableIdentity, Columns.Values.ToArray(), IsUnique,
                    useProviderDefault: Structure == SchemaIndexStructure.Default),
            SchemaIndexStructure.Hash when Columns.Values.All(column => column.SortDirection is null) =>
                new HashIndex(Identity, TableIdentity, Columns.Keys.ToArray(), IsUnique),
            // Preserve legacy invalid input for the existing provider validation path.
            SchemaIndexStructure.Hash => this,
            _ => throw new ArgumentOutOfRangeException(nameof(Structure))
        };
    }

    public Index(string name, string tableName, IndexColumn[] columns)
        : this(new DatabaseObjectName(name), new DatabaseObjectName(tableName), columns, false)
    { }

    public Index(string name, string tableName, IndexColumn[] columns, bool isUnique)
        : this(new DatabaseObjectName(name), new DatabaseObjectName(tableName), columns, isUnique)
    { }

    public Index(DatabaseObjectName identity, DatabaseObjectName tableIdentity, IndexColumn[] columns)
        : this(identity, tableIdentity, columns, false)
    { }

    public Index(DatabaseObjectName identity, DatabaseObjectName tableIdentity, IndexColumn[] columns, bool isUnique)
        : this(identity, tableIdentity, columns, isUnique, DubUrl.Querying.Dialects.SchemaIndexStructure.Default) { }

    public Index(DatabaseObjectName identity, DatabaseObjectName tableIdentity, IndexColumn[] columns, bool isUnique, DubUrl.Querying.Dialects.SchemaIndexStructure structure)
    {
        if (!Enum.IsDefined(structure)) throw new ArgumentException("Unknown index structure.", nameof(structure));
        Structure = structure;
        Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        TableIdentity = tableIdentity ?? throw new ArgumentNullException(nameof(tableIdentity));
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Length == 0)
            throw new ArgumentException("An index must contain at least one column.", nameof(columns));
        var duplicateNames = columns.GroupBy(column => column.Name, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();
        if (duplicateNames.Length > 0)
        {
            throw new ArgumentException(
                $"Index column names must be unique: {string.Join(", ", duplicateNames)}.",
                nameof(columns));
        }

        Name = identity.Name;
        TableName = tableIdentity.Name;
        IsUnique = isUnique;
        Columns = OrderedImmutableDictionary<string, IndexColumn>.From(
                    columns.Select(c => new KeyValuePair<string, IndexColumn>(c.Name, c)));
    }
}
