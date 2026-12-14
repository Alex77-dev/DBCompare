namespace DbCompare.Domain.Sql;

/// <summary>
/// The "CREATE [OR ALTER] PROCEDURE [schema].[name]" part at the start of a stored module definition.
/// Used to turn Source's stored CREATE text into a CREATE OR ALTER (or ALTER) statement without touching anything
/// else, and to detect definitions whose name is stale because the object was renamed with sp_rename.
/// </summary>
public sealed class ModuleHeader
{
    private ModuleHeader(int verbStart, int verbEnd, int nameStart, int nameEnd, string kind, IReadOnlyList<string> nameParts)
    {
        VerbStart = verbStart;
        VerbEnd = verbEnd;
        NameStart = nameStart;
        NameEnd = nameEnd;
        Kind = kind;
        NameParts = nameParts;
    }

    /// <summary>Character offset where CREATE starts (after any leading comments).</summary>
    public int VerbStart { get; }

    /// <summary>Character offset just after CREATE or CREATE OR ALTER.</summary>
    public int VerbEnd { get; }

    /// <summary>Character offset where the object name starts.</summary>
    public int NameStart { get; }

    /// <summary>Character offset just after the object name.</summary>
    public int NameEnd { get; }

    /// <summary>VIEW, PROCEDURE, FUNCTION or TRIGGER (PROC is reported as PROCEDURE).</summary>
    public string Kind { get; }

    /// <summary>The name as written, unquoted: [name] or [schema, name].</summary>
    public IReadOnlyList<string> NameParts { get; }

    public string Name => NameParts[^1];
    public string? Schema => NameParts.Count >= 2 ? NameParts[^2] : null;

    public static bool TryParse(string? definition, out ModuleHeader? header)
    {
        header = null;
        if (string.IsNullOrEmpty(definition))
            return false;

        var tokens = SqlTokenizer.Tokenize(definition);
        var offsets = new int[tokens.Count + 1];
        for (int i = 0; i < tokens.Count; i++)
            offsets[i + 1] = offsets[i] + tokens[i].Text.Length;

        int i0 = NextSignificant(tokens, 0);
        if (i0 < 0 || !tokens[i0].IsWord("CREATE"))
            return false;

        int verbLast = i0;
        int next = NextSignificant(tokens, i0 + 1);
        if (next >= 0 && tokens[next].IsWord("OR"))
        {
            int alter = NextSignificant(tokens, next + 1);
            if (alter < 0 || !tokens[alter].IsWord("ALTER"))
                return false;
            verbLast = alter;
            next = NextSignificant(tokens, alter + 1);
        }

        if (next < 0 || tokens[next].Kind != SqlTokenKind.Word)
            return false;
        var kind = tokens[next].Text.ToUpperInvariant() switch
        {
            "PROC" or "PROCEDURE" => "PROCEDURE",
            "VIEW" => "VIEW",
            "FUNCTION" => "FUNCTION",
            "TRIGGER" => "TRIGGER",
            _ => null,
        };
        if (kind is null)
            return false;

        var parts = new List<string>();
        int pos = NextSignificant(tokens, next + 1);
        int firstName = pos, lastName = pos;
        while (pos >= 0 && tokens[pos].Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier)
        {
            parts.Add(tokens[pos].Kind == SqlTokenKind.QuotedIdentifier ? SqlNormalizer.Unquote(tokens[pos].Text) : tokens[pos].Text);
            lastName = pos;
            int dot = NextSignificant(tokens, pos + 1);
            if (dot < 0 || !tokens[dot].IsSymbol(".")) break;
            pos = NextSignificant(tokens, dot + 1);
        }
        if (parts.Count == 0)
            return false;

        header = new ModuleHeader(offsets[i0], offsets[verbLast + 1], offsets[firstName], offsets[lastName + 1], kind, parts);
        return true;
    }

    /// <summary>Replaces "CREATE" or "CREATE OR ALTER" with <paramref name="verb"/>, keeping every other character.</summary>
    public string WithVerb(string definition, string verb) =>
        definition[..VerbStart] + verb + definition[VerbEnd..];

    /// <summary>Replaces the object name after the verb with <paramref name="name"/>, keeping every other character.</summary>
    public string WithName(string definition, string name) =>
        definition[..NameStart] + name + definition[NameEnd..];

    /// <summary>
    /// Rewrites "CREATE [OR ALTER] PROC|PROCEDURE name" as "CREATE {Kind} {name}", keeping the rest. For comparison
    /// only: the header says which object it is, which the comparison already knows, so how it is spelled must not count.
    /// </summary>
    public string WithCanonicalHeader(string definition, string name) =>
        definition[..VerbStart] + "CREATE " + Kind + " " + name + definition[NameEnd..];

    /// <summary>
    /// True when the name written in the header is the object's name (ignoring case and brackets; a missing schema
    /// counts as a match). False when the definition is stale, typically after sp_rename, which does not update it.
    /// </summary>
    public bool NameMatches(string schema, string name) =>
        string.Equals(Name, name, StringComparison.OrdinalIgnoreCase)
        && (Schema is null || string.IsNullOrEmpty(schema) || string.Equals(Schema, schema, StringComparison.OrdinalIgnoreCase));

    private static int NextSignificant(IReadOnlyList<SqlToken> tokens, int from)
    {
        for (int i = from; i < tokens.Count; i++)
            if (!tokens[i].IsTrivia) return i;
        return -1;
    }
}
