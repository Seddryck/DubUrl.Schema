---
title: Build schemas in C#
parent: Working with schemas
nav_order: 6
permalink: /schema-model/
---

`DubUrl.Schema` provides a provider-neutral runtime model and fluent builders for tables, columns, constraints, indexes, and views. `SchemaScriptRenderer` turns that model into SQL for a selected DubUrl dialect. Declaration order is preserved unless dependencies require a different safe order.

## Build a schema

The fluent API keeps primary keys at table level, supports identity and expression-generated columns, records index uniqueness and sort direction, and describes views as structured projections:

```csharp
using System.Data;
using DubUrl.Schema;
using DubUrl.Schema.Builders;
using DubUrl.Schema.Constraints;

var products = new DatabaseObjectName("products", schema: "sales");

var schema = new SchemaBuilder()
    .WithTables(tables => tables.Add(table => table
        .WithIdentity(products)
        .WithColumns(columns => columns
            .Add(column => column.WithName("id")
                .WithType(DbType.Int64)
                .WithIdentity())
            .Add(column => column.WithName("name")
                .WithType(DbType.String)
                .WithLength(120))
            .Add(column => column.WithName("name_length")
                .WithType(DbType.Int32)
                .WithGenerated(
                    new FunctionColumnIdentityExpression("Length", "name"),
                    GeneratedColumnStorage.Stored)))
        .WithConstraints(constraints => constraints
            .AddPrimaryKey(key => key.WithName("pk_products").WithColumnName("id")))))
    .WithIndexes(indexes => indexes.Add(index => index
        .WithName("ix_products_name_length")
        .OnTable(products)
        .WithColumns(columns => columns
            .Add(column => column.WithName("name_length").Ascending()))))
    .WithViews(views => views.Add(view => view
        .WithName("product_name_lengths")
        .From(products)
        .WithProjections(projections => projections
            .Add(projection => projection.WithColumn("id"))
            .Add(projection => projection.WithColumn("name_length").As("length")))))
    .Build();
```

Use `DatabaseObjectName` when catalog, database, or schema qualifiers matter. Tables, indexes, and views have independent identities, but a table and view cannot share the same identity.

## Constraints and column generation

Primary keys are represented canonically as table constraints. This supports named and composite keys and preserves key-column order. The older column-level primary-key builder remains renderable, but new models should prefer `AddPrimaryKey`.

Checks may be attached to columns or tables. Comparison, membership, and regular-expression constraints retain their names, expression structure, values, and null behavior in the rendering model. Regular-expression SQL is dialect-dependent and produces an actionable `NotSupportedException` when unavailable.

A column can have one generation mechanism:

- `IdentityColumnGeneration` stores a seed and a non-zero increment.
- `GeneratedColumnGeneration` stores a structured expression and either `Stored` or `Virtual` storage.
- Generated and identity columns cannot also define a default value.

Generation syntax is necessarily dialect-specific:

| Feature | Supported dialects and limits |
|---|---|
| Identity | SQL Server and PostgreSQL/CockroachDB support seed and increment. MySQL/SingleStore support the default `(1, 1)` values. Other dialects reject provider-neutral identity columns when they cannot represent them safely. |
| Stored generated column | SQL Server, PostgreSQL, CockroachDB, MySQL, SingleStore, and SQLite. |
| Virtual generated column | SQL Server, MySQL, SingleStore, SQLite, and DuckDB. |

Expressions use the selected dialect's identifier, value, and function mappings. An unknown function or unsupported expression fails instead of emitting unverified SQL.

## Table partitions

Tables are unpartitioned by default. Call `WithPartitioning` on a table builder to declare the physical layout explicitly.

```csharp
var layout = new PartitionLayout(
    PartitionStrategy.Range,
    ["sale_date"],
    [
        new(new DatabaseObjectName("sales_2026", schema: "archive"),
            new RangePartitionBounds(
                new([new DateTime(2026, 1, 1)]),
                new([new DateTime(2027, 1, 1)])))
    ]);
```

The containing table supplies the parent identity. Declare child and support-object identities with their own qualifiers. The layout preserves key and child order. Range tuples carry typed endpoints with inclusion flags and optional minimum or maximum markers. List tuples carry explicit typed values. Hash partitions carry a modulus and zero-based remainder. Range and list layouts may include one default partition.

Schema v1 JSON and YAML support the optional `partitioning` property. They use `range`, `list`, or `hash` for `strategy`, and `kind` on each child selects the applicable fields. Tuple values use the document's typed literal format. Range infinity markers use `{"type":"minimum"}` or `{"type":"maximum"}`. Documents that omit `partitioning` continue to describe unpartitioned tables.

Support objects have an explicit role and ownership. `table-owned` gives one layout responsibility for creation and removal. `external` and `shared` refer to pre-existing dependencies that the plan can reference. The same read-only object can appear in several layouts when its role and ownership agree.

Creation, replacement with `DropIfExists`, and drop-only operations require a provider that supports the exact declaration. Use `SchemaScriptRenderer.PlanDrop` to obtain ordered drop commands or `connection.DropSchema(schema)` to execute them. The provider determines native validity and support for the requested strategy and version.

## Indexes

Indexes are schema-level objects that reference a table identity and an ordered set of columns. They can be unique, and each column can independently specify `Ascending`, `Descending`, or no explicit direction. Schema construction rejects missing tables and columns rather than producing invalid DDL.

## Views

The view model intentionally describes a portable subset: one table-or-view source and an ordered list of column, value, or function projections with optional aliases. It does not model raw SQL, joins, grouping, aggregation, ordering, pagination, common table expressions, or set operations.

DubUrl validates source relations, output aliases, table/view identity collisions, and dependency cycles. Views are created in stable dependency order and dropped in reverse dependency order. Rendering is supported for SQL Server, PostgreSQL, CockroachDB, MySQL, SingleStore, SQLite, and DuckDB; other dialects fail with an actionable diagnostic.

## Render the lifecycle

See [Generate SQL]({{ '/docs/generate-sql/#render-the-lifecycle' | relative_url }}) for renderer construction, creation options, ordering, and provider capability limits.
