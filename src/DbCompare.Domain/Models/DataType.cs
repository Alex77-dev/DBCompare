namespace DbCompare.Domain.Models;

/// <summary>
/// A column or parameter type. <see cref="MaxLength"/> is in bytes as SQL Server reports it
/// (sys.columns.max_length), so nvarchar(50) has MaxLength 100 and -1 means (max).
/// </summary>
public sealed record DataType
{
    public required string Name { get; init; }

    /// <summary>Schema of a user-defined type (alias, table or CLR type). Null for system types.</summary>
    public string? UserTypeSchema { get; init; }

    public short MaxLength { get; init; }
    public byte Precision { get; init; }
    public byte Scale { get; init; }

    public bool IsUserDefined => UserTypeSchema is not null;

    public bool IsMax => MaxLength == -1;

    private static readonly HashSet<string> UnicodeCharTypes = new(StringComparer.OrdinalIgnoreCase) { "nchar", "nvarchar" };
    private static readonly HashSet<string> LengthTypes = new(StringComparer.OrdinalIgnoreCase)
        { "char", "varchar", "nchar", "nvarchar", "binary", "varbinary" };
    private static readonly HashSet<string> PrecisionScaleTypes = new(StringComparer.OrdinalIgnoreCase) { "decimal", "numeric" };
    private static readonly HashSet<string> FractionalSecondTypes = new(StringComparer.OrdinalIgnoreCase)
        { "time", "datetime2", "datetimeoffset" };

    /// <summary>Character or byte length as written in DDL, e.g. 50 for nvarchar(50). Null when the type takes no length.</summary>
    public int? DeclaredLength =>
        !LengthTypes.Contains(Name) || IsUserDefined ? null
        : IsMax ? -1
        : UnicodeCharTypes.Contains(Name) ? MaxLength / 2
        : MaxLength;

    /// <summary>The type as it would appear in a CREATE TABLE statement, e.g. nvarchar(50), decimal(18,2), [dbo].[Phone].</summary>
    public string ToSql()
    {
        if (IsUserDefined)
            return $"{SqlIdentifier.Quote(UserTypeSchema!)}.{SqlIdentifier.Quote(Name)}";

        var name = Name.ToLowerInvariant();
        if (LengthTypes.Contains(name))
            return IsMax ? $"{name}(max)" : $"{name}({DeclaredLength})";
        if (PrecisionScaleTypes.Contains(name))
            return $"{name}({Precision},{Scale})";
        if (FractionalSecondTypes.Contains(name))
            return $"{name}({Scale})";
        if (name == "float" && Precision != 53 && Precision != 0)
            return $"float({Precision})";
        return name;
    }

    public override string ToString() => ToSql();
}
