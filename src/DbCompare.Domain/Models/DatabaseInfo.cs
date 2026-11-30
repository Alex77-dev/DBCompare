namespace DbCompare.Domain.Models;

/// <summary>Server and database level facts that affect how two databases can be compared and synchronized.</summary>
public sealed record DatabaseInfo
{
    public required string ServerName { get; init; }
    public required string DatabaseName { get; init; }

    /// <summary>SERVERPROPERTY('ProductVersion'), e.g. 16.0.4135.4.</summary>
    public required string ProductVersion { get; init; }

    public string Edition { get; init; } = string.Empty;

    /// <summary>SERVERPROPERTY('EngineEdition'): 5 = Azure SQL Database, 8 = Managed Instance.</summary>
    public int EngineEdition { get; init; }

    public int CompatibilityLevel { get; init; }

    /// <summary>The database default collation. Columns without an explicit collation inherit it.</summary>
    public required string Collation { get; init; }

    /// <summary>
    /// False when the login lacks VIEW DEFINITION on the database. SQL Server then hides objects and
    /// definitions silently, so a comparison could report objects as missing that only cannot be seen.
    /// </summary>
    public bool HasViewDefinitionPermission { get; init; } = true;

    public int MajorVersion => int.TryParse(ProductVersion.Split('.')[0], out var v) ? v : 0;

    public bool IsAzureSqlDatabase => EngineEdition == 5;
}
