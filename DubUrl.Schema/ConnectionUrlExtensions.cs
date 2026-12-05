using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DubUrl.Schema.Builders;
using DubUrl.Schema.Renderers;

namespace DubUrl.Schema;
public static class ConnectionUrlExtensions
{
    public static IReadOnlyList<HierarchyPlan> PreflightHierarchies(this ConnectionUrl connectionUrl, Schema schema,
        SchemaCreationOptions options = SchemaCreationOptions.None)
        => new SchemaScriptRenderer(connectionUrl.Dialect, options).PreflightHierarchies(schema);

    /// <summary>Drops the modeled views and tables on one connection using ordered provider commands.</summary>
    public static void DropSchema(this ConnectionUrl connectionUrl, Schema schema)
    {
        var plan = new SchemaScriptRenderer(connectionUrl.Dialect).PlanDrop(schema);
        new SchemaScriptDeployer().DeploySchema(connectionUrl, plan);
    }

    public static void DeploySchema(this ConnectionUrl connectionUrl, Schema schema, SchemaCreationOptions options = SchemaCreationOptions.None)
    {
        var plan = new SchemaScriptRenderer(connectionUrl.Dialect, options).Plan(schema);
        var deployer = new SchemaScriptDeployer();
        deployer.DeploySchema(connectionUrl, plan);
    }

    public static void DeploySchema(this ConnectionUrl connectionUrl, Func<ITableCollectionBuilder, ISchemaBuilder> builder, SchemaCreationOptions options = SchemaCreationOptions.None)
        => DeploySchema(connectionUrl, builder(new SchemaBuilder()).Build(), options);

    public static string ScriptSchema(this ConnectionUrl connectionUrl, Schema schema, SchemaCreationOptions options = SchemaCreationOptions.None)
    {
        var renderer = new SchemaScriptRenderer(connectionUrl.Dialect, options);
        var sql = renderer.Render(schema);
        return sql;
    }

    public static string ScriptSchema(this ConnectionUrl connectionUrl, Func<ITableCollectionBuilder, ISchemaBuilder> builder, SchemaCreationOptions options = SchemaCreationOptions.None)
        => ScriptSchema(connectionUrl, builder(new SchemaBuilder()).Build(), options);
}
