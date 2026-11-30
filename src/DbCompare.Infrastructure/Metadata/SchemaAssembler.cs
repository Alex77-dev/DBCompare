using DbCompare.Domain.Models;

namespace DbCompare.Infrastructure.Metadata;

/// <summary>Builds the domain model from flat catalog rows.</summary>
internal static class SchemaAssembler
{
    public static DatabaseSchema Build(MetadataRowSet rows)
    {
        var info = new DatabaseInfo
        {
            ServerName = rows.Info.ServerName,
            DatabaseName = rows.Info.DatabaseName,
            ProductVersion = rows.Info.ProductVersion,
            Edition = rows.Info.Edition,
            EngineEdition = rows.Info.EngineEdition,
            CompatibilityLevel = rows.Info.CompatibilityLevel,
            Collation = rows.Info.Collation,
            HasViewDefinitionPermission = rows.Info.HasViewDefinition,
        };

        var indexColumns = rows.IndexColumns.ToLookup(c => (c.ObjectId, c.IndexId));
        var triggers = BuildTriggers(rows);
        var triggersByParent = triggers.Where(t => t.ParentId is not null).ToLookup(t => t.ParentId!.Value, t => t.Trigger);
        var indexesByObject = rows.Indexes.ToLookup(i => i.ObjectId, i => BuildIndex(i, indexColumns));

        var tableNames = rows.Tables.ToDictionary(t => t.ObjectId, t => new ObjectName(t.Schema, t.Name));
        var moduleNames = rows.Modules.ToDictionary(m => m.ObjectId, m => new ObjectName(m.Schema, m.Name));

        var columnsByTable = rows.Columns.ToLookup(c => c.ObjectId);
        var keysByTable = rows.KeyConstraints.ToLookup(k => k.ParentObjectId);
        var fkColumns = rows.ForeignKeyColumns.ToLookup(c => c.ConstraintObjectId);
        var fksByTable = rows.ForeignKeys.ToLookup(f => f.ParentObjectId);
        var checksByTable = rows.CheckConstraints.ToLookup(c => c.ParentObjectId);

        var tables = rows.Tables.Select(t =>
        {
            var name = tableNames[t.ObjectId];
            var keys = keysByTable[t.ObjectId].Select(k => BuildKey(k, indexColumns)).ToList();
            return new Table
            {
                Name = name,
                IsMemoryOptimized = t.IsMemoryOptimized,
                Columns = columnsByTable[t.ObjectId].OrderBy(c => c.ColumnId).Select(BuildColumn).ToList(),
                PrimaryKey = keys.FirstOrDefault(k => k.Kind == KeyConstraintKind.PrimaryKey),
                UniqueConstraints = keys.Where(k => k.Kind == KeyConstraintKind.Unique).OrderBy(k => k.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                ForeignKeys = fksByTable[t.ObjectId].Select(f => BuildForeignKey(f, fkColumns[f.ObjectId])).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                CheckConstraints = checksByTable[t.ObjectId].Select(BuildCheck).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                Indexes = indexesByObject[t.ObjectId].OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                Triggers = WithParent(triggersByParent[t.ObjectId], name),
            };
        }).ToList();

        var parameters = rows.Parameters.ToLookup(p => p.ObjectId);
        var views = new List<View>();
        var procedures = new List<StoredProcedure>();
        var functions = new List<SqlFunction>();
        foreach (var m in rows.Modules)
        {
            var name = moduleNames[m.ObjectId];
            var reason = UnavailableReason(m.Definition, m.IsEncrypted, isClr: m.Type is "PC" or "FS" or "FT" or "AF");
            switch (m.Type)
            {
                case "V":
                    views.Add(new View
                    {
                        Name = name,
                        Definition = m.Definition,
                        DefinitionUnavailableReason = reason,
                        UsesAnsiNulls = m.UsesAnsiNulls,
                        UsesQuotedIdentifier = m.UsesQuotedIdentifier,
                        IsSchemaBound = m.IsSchemaBound,
                        Indexes = indexesByObject[m.ObjectId].OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                        Triggers = WithParent(triggersByParent[m.ObjectId], name),
                    });
                    break;
                case "P" or "PC":
                    procedures.Add(new StoredProcedure
                    {
                        Name = name,
                        Definition = m.Definition,
                        DefinitionUnavailableReason = reason,
                        UsesAnsiNulls = m.UsesAnsiNulls,
                        UsesQuotedIdentifier = m.UsesQuotedIdentifier,
                        IsSchemaBound = m.IsSchemaBound,
                        Parameters = parameters[m.ObjectId].Where(p => p.ParameterId > 0).Select(BuildParameter).ToList(),
                    });
                    break;
                default:
                    var returnRow = parameters[m.ObjectId].FirstOrDefault(p => p.ParameterId == 0);
                    var kind = FunctionKindOf(m.Type);
                    functions.Add(new SqlFunction
                    {
                        Name = name,
                        Kind = kind,
                        Definition = m.Definition,
                        DefinitionUnavailableReason = reason,
                        UsesAnsiNulls = m.UsesAnsiNulls,
                        UsesQuotedIdentifier = m.UsesQuotedIdentifier,
                        IsSchemaBound = m.IsSchemaBound,
                        Parameters = parameters[m.ObjectId].Where(p => p.ParameterId > 0).Select(BuildParameter).ToList(),
                        ReturnType = returnRow is not null ? ToDataType(returnRow.TypeName, returnRow.TypeSchema, returnRow.MaxLength, returnRow.Precision, returnRow.Scale).ToSql() : "TABLE",
                    });
                    break;
            }
        }

        var allNames = new Dictionary<int, ObjectName>(tableNames);
        foreach (var (id, n) in moduleNames) allNames[id] = n;
        foreach (var t in triggers.Where(t => t.ParentId is not null && allNames.ContainsKey(t.ParentId.Value)))
            allNames[t.ObjectId] = new ObjectName(allNames[t.ParentId!.Value].Schema, t.Trigger.Name.Name);

        var dependencies = rows.Dependencies
            .Where(d => allNames.ContainsKey(d.ReferencingId) && allNames.ContainsKey(d.ReferencedId))
            .Select(d => new ObjectDependency(allNames[d.ReferencingId], allNames[d.ReferencedId]))
            .Concat(tables.SelectMany(t => t.ForeignKeys
                .Where(f => f.ReferencedTable != t.Name)
                .Select(f => new ObjectDependency(t.Name, f.ReferencedTable))))
            .Distinct()
            .ToList();

        return new DatabaseSchema
        {
            Info = info,
            Tables = tables,
            Views = views,
            Procedures = procedures,
            Functions = functions,
            DatabaseTriggers = triggers.Where(t => t.ParentId is null).Select(t => t.Trigger).ToList(),
            Dependencies = dependencies,
        };
    }

    private sealed record BuiltTrigger(int ObjectId, int? ParentId, Trigger Trigger);

    private static List<BuiltTrigger> BuildTriggers(MetadataRowSet rows)
    {
        var events = rows.TriggerEvents.ToLookup(e => e.ObjectId, e => e.EventType);
        return rows.Triggers.Select(t => new BuiltTrigger(
            t.ObjectId,
            t.ParentClass == 1 ? t.ParentId : null,
            new Trigger
            {
                Name = ObjectName.Unscoped(t.Name),
                Scope = t.ParentClass == 1 ? TriggerScope.Object : TriggerScope.Database,
                Definition = t.Definition,
                DefinitionUnavailableReason = UnavailableReason(t.Definition, t.IsEncrypted, isClr: t.Type == "TA"),
                UsesAnsiNulls = t.UsesAnsiNulls,
                UsesQuotedIdentifier = t.UsesQuotedIdentifier,
                IsDisabled = t.IsDisabled,
                IsInsteadOf = t.IsInsteadOf,
                IsNotForReplication = t.IsNotForReplication,
                Events = events[t.ObjectId].Order(StringComparer.OrdinalIgnoreCase).ToList(),
            })).ToList();
    }

    /// <summary>DML triggers take their parent's schema, as in SQL Server.</summary>
    private static List<Trigger> WithParent(IEnumerable<Trigger> triggers, ObjectName parent) =>
        triggers.Select(t => new Trigger
        {
            Name = new ObjectName(parent.Schema, t.Name.Name),
            Parent = parent,
            Scope = TriggerScope.Object,
            Definition = t.Definition,
            DefinitionUnavailableReason = t.DefinitionUnavailableReason,
            UsesAnsiNulls = t.UsesAnsiNulls,
            UsesQuotedIdentifier = t.UsesQuotedIdentifier,
            IsDisabled = t.IsDisabled,
            IsInsteadOf = t.IsInsteadOf,
            IsNotForReplication = t.IsNotForReplication,
            Events = t.Events,
        }).OrderBy(t => t.Name.Name, StringComparer.OrdinalIgnoreCase).ToList();

    private static DefinitionUnavailableReason? UnavailableReason(string? definition, bool isEncrypted, bool isClr) =>
        definition is not null ? null
        : isClr ? DefinitionUnavailableReason.Clr
        : isEncrypted ? DefinitionUnavailableReason.Encrypted
        : DefinitionUnavailableReason.NoPermission;

    private static Column BuildColumn(ColumnRow c) => new()
    {
        Name = c.Name,
        Ordinal = c.ColumnId,
        DataType = ToDataType(c.TypeName, c.TypeSchema, c.MaxLength, c.Precision, c.Scale),
        IsNullable = c.IsNullable,
        IsIdentity = c.IsIdentity,
        IdentitySeed = c.SeedValue,
        IdentityIncrement = c.IncrementValue,
        IsComputed = c.IsComputed,
        ComputedDefinition = c.ComputedDefinition,
        IsPersisted = c.IsPersisted,
        Collation = c.Collation,
        IsRowGuidCol = c.IsRowGuidCol,
        IsSparse = c.IsSparse,
        Default = c.DefaultName is null ? null : new DefaultConstraint
        {
            Name = c.DefaultName,
            ColumnName = c.Name,
            Definition = c.DefaultDefinition ?? string.Empty,
            IsSystemNamed = c.DefaultIsSystemNamed ?? false,
        },
    };

    internal static DataType ToDataType(string typeName, string? typeSchema, short maxLength, byte precision, byte scale) => new()
    {
        Name = typeName,
        UserTypeSchema = typeSchema,
        MaxLength = maxLength,
        Precision = precision,
        Scale = scale,
    };

    private static Parameter BuildParameter(ParameterRow p) => new()
    {
        Name = p.Name,
        Ordinal = p.ParameterId,
        DataType = ToDataType(p.TypeName, p.TypeSchema, p.MaxLength, p.Precision, p.Scale),
        IsOutput = p.IsOutput,
        IsReadOnly = p.IsReadOnly,
    };

    private static KeyConstraint BuildKey(KeyConstraintRow k, ILookup<(int, int), IndexColumnRow> indexColumns) => new()
    {
        Name = k.Name,
        Kind = k.Type == "PK" ? KeyConstraintKind.PrimaryKey : KeyConstraintKind.Unique,
        IsSystemNamed = k.IsSystemNamed,
        IsClustered = k.IndexType == 1,
        Columns = indexColumns[(k.ParentObjectId, k.IndexId)]
            .Where(c => c.KeyOrdinal > 0)
            .OrderBy(c => c.KeyOrdinal)
            .Select(c => new IndexColumn(c.ColumnName, c.IsDescending))
            .ToList(),
        Storage = new IndexStorageOptions
        {
            FillFactor = k.FillFactor,
            IsPadded = k.IsPadded,
            IgnoreDupKey = k.IgnoreDupKey,
            AllowRowLocks = k.AllowRowLocks,
            AllowPageLocks = k.AllowPageLocks,
        },
    };

    private static TableIndex BuildIndex(IndexRow i, ILookup<(int, int), IndexColumnRow> indexColumns)
    {
        var kind = IndexKindOf(i.Type);
        var columns = indexColumns[(i.ObjectId, i.IndexId)].ToList();
        bool isColumnstore = kind is IndexKind.ClusteredColumnstore or IndexKind.NonClusteredColumnstore;

        return new TableIndex
        {
            Name = i.Name,
            Kind = kind,
            IsUnique = i.IsUnique,
            // Columnstore indexes have no key order: every column they cover is listed as "included".
            KeyColumns = isColumnstore ? [] : columns.Where(c => c.KeyOrdinal > 0).OrderBy(c => c.KeyOrdinal)
                .Select(c => new IndexColumn(c.ColumnName, c.IsDescending)).ToList(),
            IncludedColumns = (isColumnstore ? columns : columns.Where(c => c.IsIncluded))
                .OrderBy(c => c.IndexColumnId).Select(c => c.ColumnName).ToList(),
            FilterDefinition = i.FilterDefinition,
            IsDisabled = i.IsDisabled,
            Storage = new IndexStorageOptions
            {
                FillFactor = i.FillFactor,
                IsPadded = i.IsPadded,
                IgnoreDupKey = i.IgnoreDupKey,
                AllowRowLocks = i.AllowRowLocks,
                AllowPageLocks = i.AllowPageLocks,
            },
        };
    }

    private static ForeignKey BuildForeignKey(ForeignKeyRow f, IEnumerable<ForeignKeyColumnRow> columns)
    {
        var ordered = columns.OrderBy(c => c.Ordinal).ToList();
        return new ForeignKey
        {
            Name = f.Name,
            IsSystemNamed = f.IsSystemNamed,
            Columns = ordered.Select(c => c.ParentColumn).ToList(),
            ReferencedTable = new ObjectName(f.ReferencedSchema, f.ReferencedTable),
            ReferencedColumns = ordered.Select(c => c.ReferencedColumn).ToList(),
            OnDelete = (ReferentialAction)f.DeleteAction,
            OnUpdate = (ReferentialAction)f.UpdateAction,
            IsDisabled = f.IsDisabled,
            IsNotTrusted = f.IsNotTrusted,
            IsNotForReplication = f.IsNotForReplication,
        };
    }

    private static CheckConstraint BuildCheck(CheckConstraintRow c) => new()
    {
        Name = c.Name,
        IsSystemNamed = c.IsSystemNamed,
        Definition = c.Definition,
        ColumnName = c.ColumnName,
        IsDisabled = c.IsDisabled,
        IsNotTrusted = c.IsNotTrusted,
        IsNotForReplication = c.IsNotForReplication,
    };

    internal static IndexKind IndexKindOf(byte type) => type switch
    {
        1 => IndexKind.Clustered,
        2 => IndexKind.NonClustered,
        3 => IndexKind.Xml,
        4 => IndexKind.Spatial,
        5 => IndexKind.ClusteredColumnstore,
        6 => IndexKind.NonClusteredColumnstore,
        7 => IndexKind.Hash,
        _ => IndexKind.Other,
    };

    internal static FunctionKind FunctionKindOf(string type) => type switch
    {
        "FN" => FunctionKind.Scalar,
        "IF" => FunctionKind.InlineTableValued,
        "TF" => FunctionKind.MultiStatementTableValued,
        "FS" => FunctionKind.ClrScalar,
        "FT" => FunctionKind.ClrTableValued,
        "AF" => FunctionKind.Aggregate,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a function type."),
    };
}
