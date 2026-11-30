using System.Text;
using DbCompare.Domain.Comparison;

namespace DbCompare.Domain.Sql;

/// <summary>
/// Turns SQL text into a canonical form so that two definitions compare equal exactly when they differ only
/// in formatting. The output is for comparison only; show users the original text.
/// </summary>
/// <remarks>
/// Rules (each controlled by <see cref="SqlNormalizationOptions"/>): line endings and whitespace collapse,
/// keyword case folds, [regular_identifier] loses its brackets, CREATE OR ALTER becomes CREATE, trailing
/// semicolons go, and in expressions redundant parentheses go. String literals, quoted identifiers that
/// need their quotes, and (by default) comments are kept byte for byte, because changing them changes meaning.
/// </remarks>
public static class SqlNormalizer
{
    /// <summary>Normalizes a module definition (view, procedure, function, trigger).</summary>
    public static string NormalizeModule(string? sql, SqlNormalizationOptions options) =>
        Normalize(sql, options, isExpression: false);

    /// <summary>Normalizes an expression: a default, check constraint, computed column or index filter.</summary>
    public static string NormalizeExpression(string? sql, SqlNormalizationOptions options) =>
        Normalize(sql, options, isExpression: true);

    public static bool ModulesEqual(string? a, string? b, SqlNormalizationOptions options) =>
        string.Equals(NormalizeModule(a, options), NormalizeModule(b, options), StringComparison.Ordinal);

    public static bool ExpressionsEqual(string? a, string? b, SqlNormalizationOptions options) =>
        string.Equals(NormalizeExpression(a, options), NormalizeExpression(b, options), StringComparison.Ordinal);

    private static string Normalize(string? sql, SqlNormalizationOptions options, bool isExpression)
    {
        if (string.IsNullOrEmpty(sql))
            return string.Empty;

        var all = SqlTokenizer.Tokenize(sql);
        var tokens = (options.IgnoreLeadingComments ? all.SkipWhile(t => t.IsTrivia) : all)
            .Where(t => !(options.IgnoreComments && t.Kind is SqlTokenKind.LineComment or SqlTokenKind.BlockComment))
            .Select(t => NormalizeToken(t, options))
            .ToList();

        if (options.IgnoreCreateOrAlter)
            RemoveOrAlter(tokens);
        if (options.IgnoreTrailingSemicolons)
            RemoveTrailingSemicolons(tokens);
        if (isExpression && options.IgnoreRedundantParenthesesInExpressions)
            tokens = RemoveRedundantParentheses(tokens.Where(t => t.Kind != SqlTokenKind.Whitespace).ToList());

        return options.IgnoreWhitespace ? JoinCompact(tokens) : JoinPreservingLayout(tokens);
    }

    private static SqlToken NormalizeToken(SqlToken token, SqlNormalizationOptions options)
    {
        switch (token.Kind)
        {
            case SqlTokenKind.Word:
                return token with { Text = FoldCase(token.Text, options) };

            case SqlTokenKind.QuotedIdentifier when options.IgnoreIdentifierBrackets:
                var inner = Unquote(token.Text);
                return IsRegularIdentifier(inner)
                    ? new SqlToken(SqlTokenKind.Word, FoldCase(inner, options))
                    : token;

            case SqlTokenKind.LineComment:
                return token with { Text = token.Text.TrimEnd() };

            case SqlTokenKind.BlockComment:
                return token with { Text = NormalizeLineEndings(token.Text) };

            case SqlTokenKind.Number:
                return token with { Text = token.Text.ToUpperInvariant() }; // 0xAB == 0xab, 1e5 == 1E5

            default:
                return token;
        }
    }

    private static string FoldCase(string word, SqlNormalizationOptions options)
    {
        if (options.IgnoreIdentifierCase)
            return word.ToUpperInvariant();
        if (options.IgnoreKeywordCase && SqlKeywords.CaseInsensitive.Contains(word))
            return word.ToUpperInvariant();
        return word;
    }

    internal static string Unquote(string quoted)
    {
        if (quoted.Length < 2) return quoted;
        char close = quoted[0] == '[' ? ']' : '"';
        var body = quoted[^1] == close ? quoted[1..^1] : quoted[1..];
        return body.Replace(new string(close, 2), close.ToString());
    }

    /// <summary>True if the name could be written without brackets: a regular identifier that is not reserved.</summary>
    internal static bool IsRegularIdentifier(string name) =>
        name.Length > 0
        && SqlTokenizer.IsWordStart(name[0])
        && name[0] != '$'
        && name.Skip(1).All(SqlTokenizer.IsWordPart)
        && !SqlKeywords.Reserved.Contains(name);

    /// <summary>CREATE OR ALTER VIEW ... becomes CREATE VIEW ... (only the statement header).</summary>
    private static void RemoveOrAlter(List<SqlToken> tokens)
    {
        var significant = Enumerable.Range(0, tokens.Count).Where(i => !tokens[i].IsTrivia).Take(3).ToList();
        if (significant.Count == 3
            && tokens[significant[0]].IsWord("CREATE")
            && tokens[significant[1]].IsWord("OR")
            && tokens[significant[2]].IsWord("ALTER"))
        {
            tokens.RemoveRange(significant[0] + 1, significant[2] - significant[0]);
        }
    }

    private static void RemoveTrailingSemicolons(List<SqlToken> tokens)
    {
        for (int i = tokens.Count - 1; i >= 0; i--)
        {
            if (tokens[i].Kind == SqlTokenKind.Whitespace) continue;
            if (tokens[i].IsSymbol(";")) { tokens.RemoveAt(i); continue; }
            break;
        }
    }

    /// <summary>
    /// ((a)) becomes (a); a parenthesized single literal or name becomes bare, unless the parentheses are a
    /// function call's argument list; outer parentheses around the whole expression go.
    /// </summary>
    private static List<SqlToken> RemoveRedundantParentheses(List<SqlToken> tokens)
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            var match = MatchParentheses(tokens);
            for (int open = 0; open < tokens.Count; open++)
            {
                if (!tokens[open].IsSymbol("(") || match[open] < 0) continue;
                int close = match[open];
                bool isCall = open > 0 && tokens[open - 1].Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier
                              && !SqlKeywords.Reserved.Contains(tokens[open - 1].Text);
                bool wrapsWhole = open == 0 && close == tokens.Count - 1;
                bool wrapsSingleToken = close == open + 2 && tokens[open + 1].Kind is
                    SqlTokenKind.Number or SqlTokenKind.String or SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier;
                bool wrapsOnlyGroup = tokens[open + 1].IsSymbol("(") && match[open + 1] == close - 1;

                if (wrapsOnlyGroup || (!isCall && (wrapsWhole || wrapsSingleToken)))
                {
                    tokens.RemoveAt(close);
                    tokens.RemoveAt(open);
                    changed = true;
                    break;
                }
            }
        }
        return tokens;
    }

    private static int[] MatchParentheses(List<SqlToken> tokens)
    {
        var match = Enumerable.Repeat(-1, tokens.Count).ToArray();
        var stack = new Stack<int>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].IsSymbol("(")) stack.Push(i);
            else if (tokens[i].IsSymbol(")") && stack.Count > 0)
            {
                int open = stack.Pop();
                match[open] = i;
                match[i] = open;
            }
        }
        return match;
    }

    private static string JoinCompact(List<SqlToken> tokens)
    {
        var sb = new StringBuilder();
        foreach (var t in tokens)
        {
            if (t.Kind == SqlTokenKind.Whitespace) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(t.Text);
        }
        return sb.ToString();
    }

    private static string JoinPreservingLayout(List<SqlToken> tokens)
    {
        var text = NormalizeLineEndings(string.Concat(tokens.Select(t => t.Text)));
        var lines = text.Split('\n').Select(l => l.TrimEnd());
        return string.Join("\n", lines).Trim('\n');
    }

    private static string NormalizeLineEndings(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n');
}
