namespace DubUrl.Schema;

/// <summary>Common identity of an index and its owning table.</summary>
public interface IIndex
{
    DatabaseObjectName Identity { get; }
    DatabaseObjectName TableIdentity { get; }
}
