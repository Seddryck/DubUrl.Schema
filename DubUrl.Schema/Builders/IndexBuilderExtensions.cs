using DubUrl.Querying.Dialects;

namespace DubUrl.Schema.Builders;

public static class IndexBuilderExtensions
{
    /// <summary>Builds an ordered index, retaining the provider default unless explicitly overridden.</summary>
    public static OrderedIndex BuildOrdered(this IIndexBuilder builder, bool useProviderDefault = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var index = builder.WithStructure(useProviderDefault ? SchemaIndexStructure.Default : SchemaIndexStructure.Ordered)
            .Build().ToTypedIndex();
        return index as OrderedIndex
            ?? throw new InvalidOperationException("The builder did not produce an ordered index.");
    }

    /// <summary>Builds a hash index with unordered equality keys.</summary>
    public static HashIndex BuildHash(this IIndexBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var index = builder.WithStructure(SchemaIndexStructure.Hash).Build().ToTypedIndex();
        return index as HashIndex
            ?? throw new InvalidOperationException("A hash index must have keys without a sort direction.");
    }
}
