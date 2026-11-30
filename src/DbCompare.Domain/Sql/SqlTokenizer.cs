namespace DbCompare.Domain.Sql;

public enum SqlTokenKind
{
    Whitespace,
    LineComment,
    BlockComment,

    /// <summary>'text' or N'text', including quotes and prefix.</summary>
    String,

    /// <summary>[name] or "name", including the delimiters.</summary>
    QuotedIdentifier,

    /// <summary>Keyword, identifier, @variable, #temp or $action.</summary>
    Word,

    Number,

    /// <summary>Operators and punctuation: ( ) , ; . = &lt;= ...</summary>
    Symbol,
}

public readonly record struct SqlToken(SqlTokenKind Kind, string Text)
{
    public bool IsTrivia => Kind is SqlTokenKind.Whitespace or SqlTokenKind.LineComment or SqlTokenKind.BlockComment;
    public bool IsSymbol(string s) => Kind == SqlTokenKind.Symbol && Text == s;
    public bool IsWord(string w) => Kind == SqlTokenKind.Word && string.Equals(Text, w, StringComparison.OrdinalIgnoreCase);
    public override string ToString() => $"{Kind}:{Text}";
}

/// <summary>
/// A lexer for T-SQL that is just precise enough for comparing definitions: it knows where strings,
/// quoted identifiers and comments (including nested block comments) start and end, so normalization
/// never changes the contents of a literal. It does not parse statements.
/// </summary>
public static class SqlTokenizer
{
    private static readonly string[] MultiCharSymbols =
        ["<=", ">=", "<>", "!=", "!<", "!>", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "::"];

    public static IReadOnlyList<SqlToken> Tokenize(string sql)
    {
        var tokens = new List<SqlToken>();
        int i = 0;
        while (i < sql.Length)
        {
            int start = i;
            char c = sql[i];
            char next = i + 1 < sql.Length ? sql[i + 1] : '\0';

            if (char.IsWhiteSpace(c))
            {
                while (i < sql.Length && char.IsWhiteSpace(sql[i])) i++;
                tokens.Add(new(SqlTokenKind.Whitespace, sql[start..i]));
            }
            else if (c == '-' && next == '-')
            {
                while (i < sql.Length && sql[i] != '\n' && sql[i] != '\r') i++;
                tokens.Add(new(SqlTokenKind.LineComment, sql[start..i]));
            }
            else if (c == '/' && next == '*')
            {
                i = SkipBlockComment(sql, i);
                tokens.Add(new(SqlTokenKind.BlockComment, sql[start..i]));
            }
            else if (c == '\'' || ((c == 'N' || c == 'n') && next == '\''))
            {
                i = SkipDelimited(sql, c == '\'' ? i : i + 1, '\'');
                tokens.Add(new(SqlTokenKind.String, sql[start..i]));
            }
            else if (c == '[')
            {
                i = SkipDelimited(sql, i, ']');
                tokens.Add(new(SqlTokenKind.QuotedIdentifier, sql[start..i]));
            }
            else if (c == '"')
            {
                i = SkipDelimited(sql, i, '"');
                tokens.Add(new(SqlTokenKind.QuotedIdentifier, sql[start..i]));
            }
            else if (char.IsDigit(c) || (c == '.' && char.IsDigit(next)))
            {
                i = SkipNumber(sql, i);
                tokens.Add(new(SqlTokenKind.Number, sql[start..i]));
            }
            else if (IsWordStart(c))
            {
                i++;
                while (i < sql.Length && IsWordPart(sql[i])) i++;
                tokens.Add(new(SqlTokenKind.Word, sql[start..i]));
            }
            else
            {
                var symbol = MultiCharSymbols.FirstOrDefault(s => string.CompareOrdinal(sql, i, s, 0, s.Length) == 0);
                i += symbol?.Length ?? 1;
                tokens.Add(new(SqlTokenKind.Symbol, sql[start..i]));
            }
        }
        return tokens;
    }

    internal static bool IsWordStart(char c) => char.IsLetter(c) || c is '_' or '@' or '#' or '$';

    internal static bool IsWordPart(char c) => char.IsLetterOrDigit(c) || c is '_' or '@' or '#' or '$';

    /// <summary>Block comments nest in T-SQL: /* a /* b */ still a comment */.</summary>
    private static int SkipBlockComment(string sql, int i)
    {
        int depth = 0;
        while (i < sql.Length)
        {
            if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*') { depth++; i += 2; }
            else if (sql[i] == '*' && i + 1 < sql.Length && sql[i + 1] == '/')
            {
                depth--; i += 2;
                if (depth == 0) return i;
            }
            else i++;
        }
        return i; // Unterminated: the comment runs to the end.
    }

    /// <summary>Skips from an opening delimiter to the matching close, where a doubled close is an escape.</summary>
    private static int SkipDelimited(string sql, int i, char close)
    {
        i++; // opening delimiter
        while (i < sql.Length)
        {
            if (sql[i] == close)
            {
                if (i + 1 < sql.Length && sql[i + 1] == close) { i += 2; continue; }
                return i + 1;
            }
            i++;
        }
        return i;
    }

    private static int SkipNumber(string sql, int i)
    {
        if (sql[i] == '0' && i + 1 < sql.Length && (sql[i + 1] == 'x' || sql[i + 1] == 'X'))
        {
            i += 2;
            while (i < sql.Length && Uri.IsHexDigit(sql[i])) i++;
            return i;
        }
        while (i < sql.Length && (char.IsDigit(sql[i]) || sql[i] == '.')) i++;
        if (i < sql.Length && (sql[i] == 'e' || sql[i] == 'E'))
        {
            int j = i + 1;
            if (j < sql.Length && (sql[j] == '+' || sql[j] == '-')) j++;
            if (j < sql.Length && char.IsDigit(sql[j]))
            {
                i = j;
                while (i < sql.Length && char.IsDigit(sql[i])) i++;
            }
        }
        return i;
    }
}
