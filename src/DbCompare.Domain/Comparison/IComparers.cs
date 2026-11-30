using DbCompare.Domain.Models;

namespace DbCompare.Domain.Comparison;

// The comparison engine is pure domain logic: no I/O, no UI, deterministic. It lives in Domain so the
// Application services, the UI and the tests can all use it without pulling in SQL Server.

/// <summary>Compares one pair of objects. Either side can be null (object missing on that side).</summary>
public interface IObjectComparer<in T> where T : class
{
    ObjectDifference Compare(T? source, T? target, ComparisonContext context);
}

public interface ITableComparer : IObjectComparer<Table>;

public interface IViewComparer : IObjectComparer<View>;

public interface IProcedureComparer : IObjectComparer<StoredProcedure>;

public interface IFunctionComparer : IObjectComparer<SqlFunction>;

public interface ITriggerComparer : IObjectComparer<Trigger>;

/// <summary>
/// Compares one category of objects (all tables, all views, ...) across two schemas. To support a new object
/// type (synonyms, sequences, user-defined types), add it to <see cref="DatabaseSchema"/>, read it in the
/// metadata reader, and register one more implementation of this interface.
/// </summary>
public interface ISchemaObjectComparer
{
    IEnumerable<ObjectDifference> Compare(DatabaseSchema source, DatabaseSchema target, ComparisonContext context);
}

/// <summary>Compares two whole database schemas.</summary>
public interface ISchemaComparer
{
    SchemaComparisonResult Compare(DatabaseSchema source, DatabaseSchema target, ComparisonOptions options);
}
