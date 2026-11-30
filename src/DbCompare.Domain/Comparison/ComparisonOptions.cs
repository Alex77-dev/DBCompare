namespace DbCompare.Domain.Comparison;

/// <summary>Knobs that decide which differences are meaningful. Defaults aim for "no false positives, no hidden changes".</summary>
public sealed record ComparisonOptions
{
    public static ComparisonOptions Default { get; } = new();

    /// <summary>
    /// How object, column and constraint names are matched between Source and Target.
    /// Case-insensitive by default, matching the usual case-insensitive catalog collation.
    /// </summary>
    public StringComparer IdentifierComparer { get; init; } = StringComparer.OrdinalIgnoreCase;

    public SqlNormalizationOptions Normalization { get; init; } = new();

    /// <summary>Compare the relative order of columns that exist on both sides. A mismatch needs a table rebuild.</summary>
    public bool CompareColumnOrder { get; init; } = true;

    public bool CompareCollation { get; init; } = true;

    /// <summary>
    /// Treat a column that uses its database's default collation as equal to a column that uses the other
    /// database's default collation, even if the two defaults differ. Useful when Source and Target servers
    /// were installed with different collations on purpose.
    /// </summary>
    public bool TreatDatabaseDefaultCollationAsEqual { get; init; }

    /// <summary>
    /// Match system-named constraints (DF__Users__Creat__3B75D760) by what they do instead of by name,
    /// and do not report name differences when both sides are system-named.
    /// </summary>
    public bool IgnoreSystemGeneratedNames { get; init; } = true;

    /// <summary>Ignore fill factor and padding. Other index options are still compared.</summary>
    public bool IgnoreFillFactor { get; init; } = true;

    /// <summary>Ignore WITH NOCHECK (untrusted) state of foreign keys and check constraints.</summary>
    public bool IgnoreNotTrusted { get; init; }

    public bool CompareTriggers { get; init; } = true;

    /// <summary>Compare the identity seed. Increment is always compared.</summary>
    public bool CompareIdentitySeed { get; init; } = true;
}

public sealed record SqlNormalizationOptions
{
    /// <summary>Collapse all whitespace and line endings. Whitespace inside string literals is always kept.</summary>
    public bool IgnoreWhitespace { get; init; } = true;

    /// <summary>Drop -- and /* */ comments. Off by default because comments are part of the code people review.</summary>
    public bool IgnoreComments { get; init; }

    /// <summary>
    /// Ignore comments before the CREATE keyword. SQL Server stores the whole batch, so a comment written above
    /// CREATE VIEW in a deployment script becomes part of the definition without being part of the code.
    /// </summary>
    public bool IgnoreLeadingComments { get; init; } = true;

    /// <summary>Compare T-SQL keywords case-insensitively (select = SELECT).</summary>
    public bool IgnoreKeywordCase { get; init; } = true;

    /// <summary>
    /// Compare all unquoted identifiers case-insensitively too. Off by default because
    /// identifiers are case-sensitive in databases with a case-sensitive collation.
    /// </summary>
    public bool IgnoreIdentifierCase { get; init; }

    /// <summary>Treat [Name] and Name as the same when Name is a valid regular identifier.</summary>
    public bool IgnoreIdentifierBrackets { get; init; } = true;

    /// <summary>Treat CREATE OR ALTER and CREATE as the same header.</summary>
    public bool IgnoreCreateOrAlter { get; init; } = true;

    /// <summary>Ignore semicolons at the very end of a definition.</summary>
    public bool IgnoreTrailingSemicolons { get; init; } = true;

    /// <summary>
    /// Treat "(x)" and "((x))" as the same. SQL Server adds extra parentheses to default and check
    /// definitions it stores, which differ by version and by how the constraint was created.
    /// Only applied to expressions (defaults, checks, computed columns, index filters), not to module bodies.
    /// </summary>
    public bool IgnoreRedundantParenthesesInExpressions { get; init; } = true;
}
