namespace DbCompare.Infrastructure.Metadata;

/// <summary>
/// Catalog queries, sent as one batch with one result set per category so a schema loads in a single round trip
/// whatever its size. Everything is set-based: no per-table queries. Requires SQL Server 2016 or later, or Azure SQL.
/// Every statement is a SELECT against sys.* views; the reader never writes.
/// </summary>
internal static class SqlServerMetadataQueries
{
    // Order matters: SqlServerMetadataReader reads the result sets in this order.
    public const string Batch = """
        SET NOCOUNT ON;

        -- 1. Database info
        SELECT
            server_name         = CAST(SERVERPROPERTY('ServerName') AS nvarchar(256)),
            database_name       = DB_NAME(),
            product_version     = CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)),
            edition             = CAST(SERVERPROPERTY('Edition') AS nvarchar(128)),
            engine_edition      = CAST(SERVERPROPERTY('EngineEdition') AS int),
            compatibility_level = CAST(d.compatibility_level AS int),
            collation_name      = CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS nvarchar(128)),
            has_view_definition = CAST(ISNULL(HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION'), 0) AS bit)
        FROM sys.databases AS d
        WHERE d.database_id = DB_ID();

        -- 2. Tables (excluding SSMS's sysdiagrams and other tool-owned tables)
        SELECT t.object_id, schema_name = s.name, t.name, t.is_memory_optimized
        FROM sys.tables AS t
        JOIN sys.schemas AS s ON s.schema_id = t.schema_id
        WHERE t.is_ms_shipped = 0
          AND NOT EXISTS (SELECT 1 FROM sys.extended_properties AS ep
                          WHERE ep.major_id = t.object_id AND ep.minor_id = 0 AND ep.class = 1
                            AND ep.name = N'microsoft_database_tools_support')
        ORDER BY s.name, t.name;

        -- 3. Columns with identity, computed and default information
        SELECT
            c.object_id, c.column_id, c.name,
            type_name   = ty.name,
            type_schema = CASE WHEN ty.is_user_defined = 1 THEN SCHEMA_NAME(ty.schema_id) END,
            c.max_length, c.precision, c.scale, c.is_nullable, c.is_identity,
            seed_value      = CAST(ic.seed_value AS decimal(38, 0)),
            increment_value = CAST(ic.increment_value AS decimal(38, 0)),
            c.is_computed,
            computed_definition = cc.definition,
            is_persisted        = CAST(ISNULL(cc.is_persisted, 0) AS bit),
            c.collation_name, c.is_rowguidcol, c.is_sparse,
            default_name        = dc.name,
            default_definition  = dc.definition,
            default_is_system_named = dc.is_system_named
        FROM sys.columns AS c
        JOIN sys.tables AS t ON t.object_id = c.object_id AND t.is_ms_shipped = 0
        JOIN sys.types AS ty ON ty.user_type_id = c.user_type_id
        LEFT JOIN sys.identity_columns AS ic ON ic.object_id = c.object_id AND ic.column_id = c.column_id
        LEFT JOIN sys.computed_columns AS cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
        LEFT JOIN sys.default_constraints AS dc ON dc.object_id = c.default_object_id
        ORDER BY c.object_id, c.column_id;

        -- 4. Primary key and unique constraints, with their enforcing index's options
        SELECT
            kc.parent_object_id, kc.name, kc.type, kc.is_system_named,
            i.index_id, index_type = i.type, i.fill_factor, i.is_padded, i.ignore_dup_key, i.allow_row_locks, i.allow_page_locks
        FROM sys.key_constraints AS kc
        JOIN sys.indexes AS i ON i.object_id = kc.parent_object_id AND i.index_id = kc.unique_index_id
        JOIN sys.tables AS t ON t.object_id = kc.parent_object_id AND t.is_ms_shipped = 0;

        -- 5. Other indexes on tables and views (not heaps, not constraint-backed, not hypothetical)
        SELECT
            i.object_id, i.index_id, i.name, i.type, i.is_unique, i.filter_definition, i.is_disabled,
            i.fill_factor, i.is_padded, i.ignore_dup_key, i.allow_row_locks, i.allow_page_locks
        FROM sys.indexes AS i
        JOIN sys.objects AS o ON o.object_id = i.object_id
        WHERE o.is_ms_shipped = 0 AND o.type IN ('U', 'V')
          AND i.type > 0 AND i.is_primary_key = 0 AND i.is_unique_constraint = 0 AND i.is_hypothetical = 0;

        -- 6. Index columns, for both constraint-backed and other indexes
        SELECT ic.object_id, ic.index_id, column_name = c.name, ic.key_ordinal, ic.is_descending_key, ic.is_included_column, ic.index_column_id
        FROM sys.index_columns AS ic
        JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        JOIN sys.objects AS o ON o.object_id = ic.object_id
        WHERE o.is_ms_shipped = 0 AND o.type IN ('U', 'V')
        ORDER BY ic.object_id, ic.index_id, ic.key_ordinal, ic.index_column_id;

        -- 7. Foreign keys
        SELECT
            fk.parent_object_id, fk.object_id, fk.name, fk.is_system_named,
            referenced_schema = SCHEMA_NAME(rt.schema_id), referenced_table = rt.name,
            fk.delete_referential_action, fk.update_referential_action,
            fk.is_disabled, fk.is_not_trusted, fk.is_not_for_replication
        FROM sys.foreign_keys AS fk
        JOIN sys.tables AS rt ON rt.object_id = fk.referenced_object_id
        JOIN sys.tables AS t ON t.object_id = fk.parent_object_id AND t.is_ms_shipped = 0;

        -- 8. Foreign key columns
        SELECT fkc.constraint_object_id, fkc.constraint_column_id, parent_column = pc.name, referenced_column = rc.name
        FROM sys.foreign_key_columns AS fkc
        JOIN sys.columns AS pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
        JOIN sys.columns AS rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id
        ORDER BY fkc.constraint_object_id, fkc.constraint_column_id;

        -- 9. Check constraints
        SELECT
            cc.parent_object_id, cc.name, cc.is_system_named, cc.definition,
            column_name = CASE WHEN cc.parent_column_id > 0 THEN COL_NAME(cc.parent_object_id, cc.parent_column_id) END,
            cc.is_disabled, cc.is_not_trusted, cc.is_not_for_replication
        FROM sys.check_constraints AS cc
        JOIN sys.tables AS t ON t.object_id = cc.parent_object_id AND t.is_ms_shipped = 0;

        -- 10. Views, procedures and functions (T-SQL and CLR)
        SELECT
            o.object_id, schema_name = SCHEMA_NAME(o.schema_id), o.name, type = RTRIM(o.type),
            m.definition,
            uses_ansi_nulls        = CAST(ISNULL(m.uses_ansi_nulls, 1) AS bit),
            uses_quoted_identifier = CAST(ISNULL(m.uses_quoted_identifier, 1) AS bit),
            is_schema_bound        = CAST(ISNULL(m.is_schema_bound, 0) AS bit),
            is_encrypted           = CAST(ISNULL(OBJECTPROPERTY(o.object_id, 'IsEncrypted'), 0) AS bit)
        FROM sys.objects AS o
        LEFT JOIN sys.sql_modules AS m ON m.object_id = o.object_id
        WHERE o.is_ms_shipped = 0 AND o.type IN ('V', 'P', 'PC', 'FN', 'IF', 'TF', 'FS', 'FT', 'AF')
        ORDER BY schema_name, o.name;

        -- 11. Triggers: DML (parent_class 1) and database DDL (parent_class 0)
        SELECT
            tr.object_id, tr.name, tr.parent_class, tr.parent_id, type = RTRIM(tr.type),
            tr.is_disabled, tr.is_instead_of_trigger, tr.is_not_for_replication,
            m.definition,
            uses_ansi_nulls        = CAST(ISNULL(m.uses_ansi_nulls, 1) AS bit),
            uses_quoted_identifier = CAST(ISNULL(m.uses_quoted_identifier, 1) AS bit),
            is_encrypted           = CAST(CASE WHEN m.object_id IS NOT NULL AND m.definition IS NULL THEN 1 ELSE 0 END AS bit)
        FROM sys.triggers AS tr
        LEFT JOIN sys.sql_modules AS m ON m.object_id = tr.object_id
        WHERE tr.is_ms_shipped = 0 AND tr.parent_class IN (0, 1);

        -- 12. Trigger events
        SELECT te.object_id, te.type_desc
        FROM sys.trigger_events AS te
        JOIN sys.triggers AS tr ON tr.object_id = te.object_id AND tr.is_ms_shipped = 0;

        -- 13. Parameters of procedures and functions; parameter_id 0 is a scalar function's return value
        SELECT
            p.object_id, p.parameter_id, p.name,
            type_name   = ty.name,
            type_schema = CASE WHEN ty.is_user_defined = 1 THEN SCHEMA_NAME(ty.schema_id) END,
            p.max_length, p.precision, p.scale, p.is_output, p.is_readonly
        FROM sys.parameters AS p
        JOIN sys.objects AS o ON o.object_id = p.object_id
        JOIN sys.types AS ty ON ty.user_type_id = p.user_type_id
        WHERE o.is_ms_shipped = 0 AND o.type IN ('P', 'PC', 'FN', 'IF', 'TF', 'FS', 'FT', 'AF')
        ORDER BY p.object_id, p.parameter_id;

        -- 14. Dependencies between objects in this database
        SELECT DISTINCT d.referencing_id, d.referenced_id
        FROM sys.sql_expression_dependencies AS d
        WHERE d.referenced_id IS NOT NULL
          AND d.referenced_server_name IS NULL
          AND d.referenced_database_name IS NULL
          AND d.referencing_id <> d.referenced_id;
        """;
}
