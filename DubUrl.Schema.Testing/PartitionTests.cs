using System.Data;
using System.Data.Common;
using DubUrl.Discovery;
using DubUrl.Mapping;
using DubUrl.Provider.Sqlite.Sql;
using DubUrl.Querying.Dialects;
using DubUrl.Schema.Builders;
using DubUrl.Schema.Constraints;
using DubUrl.Schema.Renderers;
using Moq;
using NUnit.Framework;

namespace DubUrl.Schema.Testing;

public class PartitionTests
{
    private static readonly DatabaseObjectName Parent = new("sales", "warehouse");
    private static readonly DatabaseObjectName Child = new("sales_2026", "history");
    private static readonly DatabaseObjectName Owned = new("rule", "warehouse");
    private static readonly DatabaseObjectName Shared = new("shared_pool", "infrastructure");
    private static readonly DatabaseObjectName External = new("external_pool", "infrastructure");

    [Test]
    public void BuildDefaultsToUnpartitionedAndValidatesKeysAgainstColumns()
    {
        Assert.That(new TableBuilder().WithName("plain").WithColumns(columns => columns).Build().Partitioning, Is.Null);
        Assert.That(() => new TableBuilder().WithIdentity(Parent).WithColumns(columns => columns)
            .WithPartitioning(Range()).Build(), Throws.ArgumentException.With.Message.Contains("existing columns"));
    }

    [Test]
    public void RejectsIncompleteBoundsAndAmbiguousOwnership()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => new PartitionLayout(default, ["id"], Range().Partitions), Throws.ArgumentException);
            Assert.That(() => new PartitionLayout(PartitionStrategy.Hash, ["id"], []), Throws.ArgumentException);
            Assert.That(() => new PartitionLayout(PartitionStrategy.Hash, ["id", "id"], [new(Child, new HashPartitionBounds(2, 1))]),
                Throws.ArgumentException);
            Assert.That(() => new PartitionLayout(PartitionStrategy.Hash, ["id"], [new(Child, new HashPartitionBounds(2, 2))]),
                Throws.ArgumentException);
            Assert.That(() => new PartitionLayout(PartitionStrategy.Range, ["id", "extra"], Range().Partitions),
                Throws.ArgumentException);
            Assert.That(() => new PartitionLayout(PartitionStrategy.Range, ["id"], [.. Range().Partitions, .. Range().Partitions]),
                Throws.ArgumentException);
            Assert.That(() => new Schema([Partitioned(Parent, Range()), new Table(Child, [new Column("id", DbType.Int32)])]),
                Throws.ArgumentException.With.Message.Contains(Child.ToString()));

            var next = new DatabaseObjectName("next_range", "warehouse");
            var otherParent = new DatabaseObjectName("next_parent", "warehouse");
            var repeatedOwner = new PartitionLayout(PartitionStrategy.List, ["id"], [new(next, new DefaultPartitionBounds())],
                [new(Owned, "rule", PartitionSupportOwnership.Shared)]);
            Assert.That(() => new Schema([Partitioned(Parent, Range()), Partitioned(otherParent, repeatedOwner)]),
                Throws.ArgumentException.With.Message.Contains("ownership"));
            var sharedDependency = new PartitionLayout(PartitionStrategy.List, ["id"], [new(next, new DefaultPartitionBounds())],
                [new(Shared, "pool", PartitionSupportOwnership.Shared)]);
            Assert.That(() => new Schema([Partitioned(Parent, Range()), Partitioned(otherParent, sharedDependency)]),
                Throws.Nothing);
        }
    }

    [Test]
    public void OrdersProviderCommandsAroundDependentObjectsAndKeepsBoundaries()
    {
        var parent = Partitioned(Parent, Range());
        var key = new Constraints.ForeignKeyConstraint("fk", ["id"], Parent, ["id"]);
        var dependent = new Table(new DatabaseObjectName("dependent", "warehouse"), [new Column("id", DbType.Int32)], [key]);
        var view = new View("report", new ViewQuery(Parent, new ViewProjection(new ColumnIdentityExpression("id"))));
        var schema = new Schema([parent, dependent], [], [view]);
        var dialect = Dialect(new StubRenderer());
        var renderer = new SchemaScriptRenderer(dialect, SchemaCreationOptions.DropIfExists);

        var plan = renderer.Plan(schema);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(renderer.Plan(schema), Is.EqualTo(plan));
            Assert.That(plan.Select(command => command.ObjectName),
                Is.EqualTo(new[] { "report", dependent.Identity.ToString(), Child.ToString(), Parent.ToString(), Owned.ToString(),
                    Owned.ToString(), Parent.ToString(), Child.ToString(), dependent.Identity.ToString(), dependent.Identity.ToString(), "report" }));
            Assert.That(plan[5].CommandText, Is.EqualTo("BEGIN step('a;b'); step('c'); END;"));
            Assert.That(plan[5].IsProceduralBlock, Is.True);
            Assert.That(plan[7].CommandText, Is.EqualTo("create child using shared_pool and external_pool"));
            Assert.That(new SchemaScriptRenderer(dialect).PlanDrop(schema), Is.EqualTo(plan.Take(5)));
            Assert.That(renderer.Render(schema), Does.Contain(plan[5].CommandText));
        }
    }

    [Test]
    public void DropSchemaExecutesOnlyTheOrderedDropCommands()
    {
        var table = Partitioned(Parent, Range());
        var schema = new Schema([table]);
        var dialect = Dialect(new StubRenderer());
        var expected = new SchemaScriptRenderer(dialect).PlanDrop(schema);
        var executed = new List<string>();
        var command = new Mock<IDbCommand>();
        command.SetupAllProperties();
        command.Setup(value => value.ExecuteNonQuery()).Callback(() => executed.Add(command.Object.CommandText));
        var connection = new Mock<IDbConnection>();
        connection.Setup(value => value.CreateCommand()).Returns(command.Object);
        var url = new Mock<ConnectionUrl>("sqlite://test.db", Mock.Of<ISchemeRegistry>());
        url.SetupGet(value => value.Dialect).Returns(dialect);
        url.Setup(value => value.Open()).Returns(connection.Object);

        url.Object.DropSchema(schema);

        Assert.That(executed, Is.EqualTo(expected.Select(step => step.CommandText)));
        url.Verify(value => value.Open(), Times.Once);
    }

    [Test]
    public void UnsupportedStrategyFailsBeforeOpeningAConnection()
    {
        var schema = new Schema([Partitioned(Parent, new(PartitionStrategy.Hash, ["id"], [new(Child, new HashPartitionBounds(2, 0))]))]);
        var url = new Mock<ConnectionUrl>("sqlite://test.db", Mock.Of<ISchemeRegistry>());
        url.SetupGet(connection => connection.Dialect).Returns(Dialect(new StubRenderer()));

        Assert.That(() => url.Object.DeploySchema(schema, SchemaCreationOptions.DropIfExists),
            Throws.TypeOf<NotSupportedException>().With.Message.Contains("hash partitioning"));
        url.Verify(connection => connection.Open(), Times.Never);
        Assert.That(() => new SchemaScriptRenderer(Dialect(new StandardSchemaSqlRenderer())).Render(schema),
            Throws.TypeOf<NotSupportedException>().With.Message.Contains("does not implement partition planning"));
    }

    [TestCase(PartitionOperation.Create)]
    [TestCase(PartitionOperation.Drop)]
    public void RejectsCommandsThatChangePreExistingSupportObjects(PartitionOperation operation)
    {
        var schema = new Schema([Partitioned(Parent, Range())]);
        var renderer = new SchemaScriptRenderer(Dialect(new StubRenderer(operation)));
        Assert.That(() =>
        {
            if (operation == PartitionOperation.Create)
                renderer.Plan(schema);
            else
                renderer.PlanDrop(schema);
        }, Throws.TypeOf<NotSupportedException>().With.Message.Contains("outside the layout's ownership"));
    }

    [TestCase(MetadataCoverage.Available, true)]
    [TestCase(MetadataCoverage.Unrepresentable, false)]
    public async Task InspectionFoldsKnownChildrenAndReportsIncompleteCoverage(MetadataCoverage coverage, bool complete)
    {
        var options = new DiscoveryOptions { Features = [SchemaFeature.Tables, SchemaFeature.Columns] };
        var metadata = new SchemaMetadata([Metadata(Parent), Metadata(Child)],
            options.Features.ToDictionary(feature => feature, _ => MetadataCoverage.Available), []);
        var reader = new Mock<ISchemaMetadataReader>();
        var partitions = reader.As<IPartitionMetadataReader>();
        var connection = new Mock<DbConnection>();
        connection.SetupGet(value => value.State).Returns(ConnectionState.Open);
        reader.Setup(value => value.ReadAsync(connection.Object, options, default)).ReturnsAsync(metadata);
        var layout = Range();
        partitions.Setup(value => value.ReadPartitionsAsync(connection.Object, options, metadata, default))
            .ReturnsAsync(new PartitionMetadata(coverage, new Dictionary<DatabaseObjectName, PartitionLayout> { [Parent] = layout }));

        var result = await new SchemaInspector().InspectAsync(connection.Object, reader.Object, options);
        var strict = new SchemaInspector { RequirePartitionMetadata = true }.Map(metadata, options);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.PartitionCoverage, Is.EqualTo(coverage));
            Assert.That(result.IsComplete, Is.EqualTo(complete));
            Assert.That(result.IsSuccess, Is.EqualTo(complete));
            Assert.That(result.Schema!.Tables.Count, Is.EqualTo(1));
            Assert.That(result.Schema.GetTable(Parent).Partitioning, Is.SameAs(layout));
            Assert.That(result.Diagnostics.Any(item => item.Code == "SDI025"), Is.EqualTo(!complete));
            Assert.That(strict.PartitionCoverage, Is.EqualTo(MetadataCoverage.Unsupported));
            Assert.That(strict.IsComplete, Is.False);
        }
    }

    [Test]
    public void InspectingOnlyAKnownChildReportsTheMissingParentLayout()
    {
        var options = new DiscoveryOptions
        {
            Features = [SchemaFeature.Tables, SchemaFeature.Columns],
            Tables = [new(Child.Name, Child.Schema)],
            AllowPartial = true
        };
        var metadata = new SchemaMetadata([Metadata(Parent), Metadata(Child)],
            options.Features.ToDictionary(feature => feature, _ => MetadataCoverage.Available), []);
        var partitions = new PartitionMetadata(MetadataCoverage.Available,
            new Dictionary<DatabaseObjectName, PartitionLayout> { [Parent] = Range() });

        var result = new SchemaInspector().MapWithPartitions(metadata, partitions, options);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.PartitionCoverage, Is.EqualTo(MetadataCoverage.Unrepresentable));
            Assert.That(result.IsComplete, Is.False);
            Assert.That(result.IsSuccess, Is.True);
        }
    }

    private static MetadataTable Metadata(DatabaseObjectName name) =>
        new(new(name.Name, name.Schema), [new("id", 1, DbType.Int32, false)]);

    private static Table Partitioned(DatabaseObjectName name, PartitionLayout layout)
    {
        var key = new Column("id", DbType.Int32);
        return new(name, [key], [new PrimaryKeyConstraint(key)], null, null, null, null, layout);
    }

    private static PartitionLayout Range() => new(PartitionStrategy.Range, ["id"],
        [new(Child, new RangePartitionBounds(new([1]), new([100])))],
        [new(Owned, "rule", PartitionSupportOwnership.TableOwned), new(Shared, "pool", PartitionSupportOwnership.Shared),
            new(External, "pool", PartitionSupportOwnership.External)]);

    private static IDialect Dialect(ISchemaSqlRenderer renderer)
    {
        var builder = new DialectRegistryBuilder();
        builder.AddDialect<SqliteDialect>(["test"]);
        return new ProviderDialect(builder.Build().Get<SqliteDialect>(), renderer);
    }

    private sealed class ProviderDialect(IDialect source, ISchemaSqlRenderer renderer)
        : BaseDialect(source.Language, source.Aliases, source.Renderer, source.Casters, source.DbTypeMapper, source.SqlFunctionMapper)
    {
        public override DialectCapabilities Capabilities => source.Capabilities;
        public override ISchemaSqlRenderer SchemaSqlRenderer => renderer;
    }

    private sealed class StubRenderer(PartitionOperation? invalidOperation = null) : StandardSchemaSqlRenderer, IPartitionSqlRenderer
    {
        public PartitionCommandPlan PlanPartitions(IDialect dialect, PartitionPlanningContext context)
        {
            if (context.Layout.Strategy == PartitionStrategy.Hash)
                return PartitionCommandPlan.Unsupported("This provider does not implement hash partitioning.");
            var operation = context.Operation == PartitionOperation.Create ? SchemaSqlOperation.CreateTable : SchemaSqlOperation.DropTable;
            PartitionSqlCommand Step(string sql, DatabaseObjectName target, bool procedural = false)
                => new(new(sql, operation, target.ToString(), IsProceduralBlock: procedural), [target]);
            if (context.Operation == invalidOperation)
                return new([Step("modify shared pool", Shared)]);

            var parent = new PartitionSqlCommand(context.DefaultTableCommand, [context.Table.Identity]);
            return context.Operation == PartitionOperation.Create
                ? new([Step("BEGIN step('a;b'); step('c'); END;", Owned, procedural: true), parent,
                    Step("create child using shared_pool and external_pool", Child)])
                : new([Step("drop child", Child), parent, Step("drop owned rule", Owned)]);
        }
    }
}
