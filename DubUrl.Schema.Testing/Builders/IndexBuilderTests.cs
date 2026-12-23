using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DubUrl.Schema.Builders;
using DubUrl.Schema.Constraints;
using NUnit.Framework;
using NUnit.Framework.Constraints;

namespace DubUrl.Schema.Testing.Builders;

public class IndexBuilderTests
{
    [Test]
    public void Build_Simple_Expected()
    {
        var builder = new IndexBuilder()
                            .WithName("idx")
                            .OnTable("table")
                            .WithColumns(cols =>
                                cols.Add(col => col.WithName("id"))
                                .Add(col => col.WithName("name"))
                            );
        var index = builder.Build();
        Assert.Multiple(() =>
        {
            Assert.That(index, Is.Not.Null);
            Assert.That(index, Is.TypeOf<OrderedIndex>());
        });
        Assert.Multiple(() =>
        {
            Assert.That(index.Name, Is.EqualTo("idx"));
            Assert.That(index.TableName, Is.EqualTo("table"));
            Assert.That(index.Columns, Has.Count.EqualTo(2));
            Assert.That(index.Columns, Does.ContainKey("id"));
            Assert.That(index.Columns, Does.ContainKey("name"));
        });
    }

    [Test]
    public void Build_UniqueWithMixedSortDirections_PreservesMetadataAndOrder()
    {
        var index = new IndexBuilder()
            .WithName("idx_customer_name")
            .WithUnique()
            .OnTable("customer")
            .WithColumns(columns => columns
                .Add(column => column.WithName("last_name").Ascending())
                .Add(column => column.WithName("first_name").Descending()))
            .Build();

        Assert.Multiple(() =>
        {
            Assert.That(index.IsUnique, Is.True);
            Assert.That(index.Columns.Keys, Is.EqualTo(new[] { "last_name", "first_name" }));
            Assert.That(index.Columns["last_name"].SortDirection, Is.EqualTo(IndexSortDirection.Ascending));
            Assert.That(index.Columns["first_name"].SortDirection, Is.EqualTo(IndexSortDirection.Descending));
        });
    }

    [Test]
    public void Build_Hash_ReturnsTypedHashIndex()
    {
        var index = new IndexBuilder().WithName("ix").OnTable("orders")
            .WithColumns(columns => columns.Add(column => column.WithName("id")))
            .WithStructure(DubUrl.Querying.Dialects.SchemaIndexStructure.Hash).Build();
        Assert.That(index, Is.TypeOf<HashIndex>());
        Assert.That(((HashIndex)index).Keys, Is.EqualTo(new[] { "id" }));
    }

    [Test]
    public void BuildTypedIndexes_ExpressFamilySpecificChoices()
    {
        var builder = new IndexBuilder().WithName("ix").OnTable("orders")
            .WithColumns(columns => columns.Add(column => column.WithName("id")));
        var ordered = builder.BuildOrdered(useProviderDefault: false);
        var hash = builder.BuildHash();
        Assert.Multiple(() =>
        {
            Assert.That(ordered.UseProviderDefault, Is.False);
            Assert.That(hash.Keys, Is.EqualTo(new[] { "id" }));
        });
    }

    [Test]
    public void BuildHash_RejectsSortDirectionWithoutBreakingLegacyBuilder()
    {
        var builder = new IndexBuilder().WithName("ix").OnTable("orders")
            .WithColumns(columns => columns.Add(column => column.WithName("id").Descending()));
        Assert.Throws<InvalidOperationException>(() => builder.BuildHash());
        var legacy = builder.WithStructure(DubUrl.Querying.Dialects.SchemaIndexStructure.Hash).Build();
        Assert.That(legacy.Columns["id"].SortDirection, Is.EqualTo(IndexSortDirection.Descending));
    }
}
