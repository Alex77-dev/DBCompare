# DB Compare

A desktop tool for comparing and synchronizing two Microsoft SQL Server databases: Source → Target.
C#, .NET 8, WPF, MVVM, Microsoft.Data.SqlClient, no paid components.

> **Status: phase 1 of the build.** The schema comparison engine, the SQL Server metadata reader and their tests
> are done. The WPF project is a scaffold. The UI, SQL script generation, synchronization and data comparison
> come in later phases (see [Roadmap](#roadmap)).

**Safety first.** Nothing in this codebase modifies a database yet. The metadata reader issues one batch of
`SELECT` statements against `sys.*` catalog views and nothing else. Later phases will only modify Target after the
user has seen the SQL and confirmed it.

## Solution layout

```
DBCompare.sln
├── src/
│   ├── DbCompare.Domain          Models, SQL normalizer, schema comparison engine. Pure logic, no I/O, no packages.
│   │   ├── Models                Table, Column, DataType, KeyConstraint, ForeignKey, TableIndex, View, ...
│   │   ├── Comparison            ObjectDifference, ComparisonOptions, Table/View/Procedure/Function/Trigger comparers
│   │   └── Sql                   T-SQL tokenizer and definition normalizer
│   ├── DbCompare.Application     Use cases and ports: ISchemaComparisonService, IDatabaseMetadataReader, ...
│   ├── DbCompare.Infrastructure  SQL Server: connections, metadata reader, error translation, profile storage (DPAPI)
│   └── DbCompare.Wpf             WPF app (scaffold): Views, ViewModels, Controls, DI composition root
└── tests/
    ├── DbCompare.Tests           Unit tests, plus integration tests that run against a real SQL Server
    └── sql/                      source.sql / target.sql: sample databases with planted differences
```

Dependencies point inwards: `Wpf → Application + Infrastructure → Application → Domain`.
The comparison engine lives in Domain so it can be tested, and reused, without SQL Server or the UI.
ViewModels only call application services.

## Build and test

Requirements: .NET 8 SDK. Visual Studio 2022 (17.8+) or `dotnet` CLI.

```bash
dotnet build DBCompare.sln
dotnet test tests/DbCompare.Tests
```

The WPF app runs on Windows only. The other projects, and the tests, also build and run on Linux and macOS
(`EnableWindowsTargeting` in `Directory.Build.props` lets the WPF project compile there too).

### Integration tests

Integration tests are skipped unless `DBCOMPARE_TEST_SQLSERVER` holds a connection string to a **disposable**
SQL Server 2016+ instance whose login may create and drop databases. They create two scratch databases from
`tests/sql/source.sql` and `tests/sql/target.sql`, compare them, and drop them.

```bash
docker run -d --name dbcompare-sql -e ACCEPT_EULA=Y -e 'MSSQL_SA_PASSWORD=Your!Passw0rd' -p 1433:1433 \
  mcr.microsoft.com/mssql/server:2022-latest

DBCOMPARE_TEST_SQLSERVER='Server=localhost,1433;User ID=sa;Password=Your!Passw0rd;TrustServerCertificate=True' \
  dotnet test tests/DbCompare.Tests
```

CI (`.github/workflows/ci.yml`) runs the full suite, integration tests included, against SQL Server 2022 in a service container.

The two sample scripts double as hand-testing databases: run each in an empty database and compare them.
`target.sql` marks every planted difference with a comment.

## What is compared

| Object | Compared |
|---|---|
| Tables | existence, memory-optimized, and all children below |
| Columns | existence, data type, length, precision, scale, nullability, identity (+ seed, increment), computed definition, persisted, collation, ROWGUIDCOL, sparse, relative order |
| Primary keys | columns and order, ASC/DESC, clustered, index options |
| Unique constraints | as primary keys |
| Foreign keys | columns, referenced table and columns, ON DELETE / ON UPDATE, enabled, trusted, NOT FOR REPLICATION |
| Check constraints | normalized definition, enabled, trusted, NOT FOR REPLICATION |
| Default constraints | normalized definition (matched by column) |
| Indexes | type, unique, key columns and direction, included columns (any order), filter, enabled, IGNORE_DUP_KEY, row/page locks, optionally fill factor |
| Views | definition, ANSI_NULLS, QUOTED_IDENTIFIER, SCHEMABINDING, indexes of indexed views, INSTEAD OF triggers |
| Stored procedures | definition, SET options, parameters (name, position, type, direction, READONLY) |
| Functions | scalar, inline and multi-statement table-valued, CLR: kind, return type, parameters, definition |
| Triggers | table/view/database scope, AFTER vs INSTEAD OF, events, enabled, definition |

Each result is an `ObjectDifference`: `ObjectType`, `Schema`, `Name`, `Status` (`Equal`, `SourceOnly`, `TargetOnly`,
`Modified`, `Error`), `SourceDefinition`, `TargetDefinition`, a list of property `Differences`, and `Children`.
Tables carry columns, keys, constraints, indexes and triggers as children, which maps straight onto the UI tree.

### Definition normalization

Two definitions are equal when they differ only in formatting. `SqlNormalizer` tokenizes T-SQL (strings, quoted
identifiers, nested comments) and then, controlled by `SqlNormalizationOptions`:

- collapses whitespace and line endings (never inside string literals),
- folds keyword, type and built-in function case (`select` = `SELECT`), but keeps identifier case unless asked,
- drops brackets around regular identifiers (`[dbo].[Users]` = `dbo.Users`; `[Order]` keeps its brackets),
- treats `CREATE OR ALTER` as `CREATE`, ignores trailing semicolons and comments above `CREATE`,
- in defaults, checks, computed columns and index filters, drops the redundant parentheses SQL Server adds
  (`((0))` = `0`, `([Qty]>(0))` = `Qty > 0`).

Comments inside a body are compared by default (they are code people review); `IgnoreComments` turns that off.
The original text is always kept for display.

### Name matching

Names match case-insensitively by default (`ComparisonOptions.IdentifierComparer`). System-named constraints
(`DF__Users__Creat__3B75D760`) are matched by what they do rather than by name, and defaults are matched by column,
so two databases built from the same script do not show false differences.

## Synchronizing views, procedures, functions and triggers

`ISqlScriptGenerator` (Infrastructure/SqlGeneration) turns selected differences into a `SyncScript`, and
`ISynchronizationService` runs it against Target. Nothing runs unless the UI calls `ExecuteAsync` after the user
has confirmed.

- **What gets generated:** Source's stored text, byte for byte, with `CREATE` changed to `CREATE OR ALTER`
  (plain `ALTER`/`CREATE` before SQL Server 2016 SP1), preceded by Source's `ANSI_NULLS` and `QUOTED_IDENTIFIER`
  settings. Objects only in Target are dropped, and those steps are marked destructive. Trigger enabled state follows Source.
  A function that changes between scalar and table-valued is dropped and recreated, with a warning about permissions.
- **Order:** drops first, then creates and alters in dependency order from Source's `sys.sql_expression_dependencies`.
- **Refused, with a reason:** tables (not yet), encrypted or CLR modules, and definitions whose name does not match
  the object (renamed with `sp_rename`).
- **One transaction:** the service runs every batch in a single transaction and rolls everything back on any error.
  `SyncScript.ToSql()` renders the same script for View SQL, copy or save. It uses `XACT_ABORT` and a `SET NOEXEC ON`
  guard after every batch, so running it in SSMS also stops and rolls back at the first error.
- **Stale comparisons:** before changing anything, the service re-reads each object in Target. If it was created,
  dropped or edited since the comparison, nothing is applied and the user is asked to compare again.
- **Logging:** each executed batch is logged with the Target name and duration, and so are the start and the commit or rollback.

## Design decisions for known hard cases

These are designed for in phase 1 and completed in later phases.

- **Changes ALTER cannot make.** Every property difference carries a `ChangeImpact`: `Alter`, `DropAndRecreate` or
  `TableRebuild`. Column order, adding/removing IDENTITY, seed/increment and memory optimization are flagged
  `TableRebuild`, and `ObjectDifference.RequiresTableRebuild` rolls this up to the table with a warning. The script
  generator will use it to choose between `ALTER TABLE`, drop-and-recreate, and the rebuild pattern (create new
  table, copy data, swap names, recreate dependents) inside a transaction.
- **Tables without a primary key.** `Table.GetRowIdentityColumns()` falls back to a unique constraint, then a unique,
  unfiltered, enabled index on NOT NULL columns. When there is none, the table gets a warning and data comparison
  will ask the user to pick key columns rather than guess.
- **Collation and version differences.** `SchemaComparisonResult.Warnings` reports differing database collations,
  a Source newer than Target, differing compatibility levels, Azure vs on-premises, and a missing VIEW DEFINITION
  permission. `TreatDatabaseDefaultCollationAsEqual` lets columns that just inherit each side's default compare equal.
- **Encrypted, CLR and unreadable modules** compare as `Error` with an explanation, never as a silent `Equal`.
- **Saved connection profiles.** `JsonConnectionProfileStore` writes profiles to
  `%LOCALAPPDATA%\DbCompare\profiles.json`. Passwords are encrypted with DPAPI for the current Windows user
  (`DpapiSecretProtector`, with app-specific entropy); the clear-text password never reaches disk or logs.
  Windows-authentication profiles store no secret at all. Profiles do not roam to other users or machines.
- **Logging never includes passwords.** `ConnectionSettings.ToString()` and `Describe()` show server, database and user only.

## Database permissions

| Task | Needed on | Permission |
|---|---|---|
| Compare schemas (phase 1) | Source and Target | `CONNECT` and `VIEW DEFINITION` on the database (`db_datareader` is not needed) |
| Compare data (later) | Source and Target | `SELECT` on the compared tables |
| Synchronize schema (later) | Target only | `ALTER` on the affected schemas, `CREATE TABLE/VIEW/PROCEDURE/FUNCTION`, or `db_ddladmin` |
| Synchronize data (later) | Target only | `INSERT`, `UPDATE`, `DELETE` on the affected tables |

Without `VIEW DEFINITION`, SQL Server silently hides objects and definitions. The comparer detects this and warns
rather than reporting those objects as missing without explanation.

Supported servers: SQL Server 2016 and later, Azure SQL Database, Azure SQL Managed Instance.

## Extending with new object types

1. Add a model and a list on `DatabaseSchema` (for example `Sequences`).
2. Add a result set to `SqlServerMetadataQueries`, a row record, and mapping in `SchemaAssembler`.
3. Add a `SchemaObjectType` value and an `ISchemaObjectComparer` implementation.
4. Register it in `AddDbCompareApplication`.

The schema comparer runs every registered `ISchemaObjectComparer`; nothing else changes.

## Roadmap

1. **Phase 1 (this):** solution structure, domain model, metadata reader, schema comparison engine, tests.
2. **Phase 2:** WPF UI: connection screen with profiles and Test Connection, object tree, difference grid,
   side-by-side SQL diff, filtering, progress and cancellation.
3. **Phase 3:** SQL script generator and synchronization (views, procedures, functions and triggers done; tables next): dependency ordering, transactions, preview, confirmation,
   destructive-change warnings, execution log.
4. **Phase 4:** data comparison: key-based, batched and hash-based for large tables, row and column differences,
   INSERT/UPDATE/DELETE sync with confirmation.
