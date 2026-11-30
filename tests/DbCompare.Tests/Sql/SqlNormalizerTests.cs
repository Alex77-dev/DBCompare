using DbCompare.Domain.Comparison;
using DbCompare.Domain.Sql;

namespace DbCompare.Tests.Sql;

public class SqlTokenizerTests
{
    [Fact]
    public void Strings_comments_and_brackets_are_single_tokens()
    {
        var tokens = SqlTokenizer.Tokenize("SELECT N'it''s -- not a comment', [a]]b] /* x /* nested */ y */ -- tail")
            .Where(t => !t.IsTrivia || t.Kind != SqlTokenKind.Whitespace)
            .ToList();

        Assert.Equal(SqlTokenKind.Word, tokens[0].Kind);
        Assert.Equal(new SqlToken(SqlTokenKind.String, "N'it''s -- not a comment'"), tokens[1]);
        Assert.Equal(new SqlToken(SqlTokenKind.QuotedIdentifier, "[a]]b]"), tokens[3]);
        Assert.Equal(new SqlToken(SqlTokenKind.BlockComment, "/* x /* nested */ y */"), tokens[4]);
        Assert.Equal(new SqlToken(SqlTokenKind.LineComment, "-- tail"), tokens[5]);
    }

    [Fact]
    public void Multi_character_operators_and_numbers()
    {
        var texts = SqlTokenizer.Tokenize("a<=1.5e3 AND b<>0x1F").Where(t => t.Kind != SqlTokenKind.Whitespace).Select(t => t.Text);
        Assert.Equal(["a", "<=", "1.5e3", "AND", "b", "<>", "0x1F"], texts);
    }

    [Fact]
    public void Unterminated_literal_runs_to_end_without_throwing()
    {
        var tokens = SqlTokenizer.Tokenize("SELECT 'abc");
        Assert.Equal(SqlTokenKind.String, tokens[^1].Kind);
    }
}

public class SqlNormalizerTests
{
    private static readonly SqlNormalizationOptions Defaults = new();

    [Fact]
    public void Line_endings_indentation_and_blank_lines_are_ignored()
    {
        const string a = "CREATE VIEW dbo.V\r\nAS\r\n    SELECT Id,\r\n           Name\r\n    FROM dbo.Users\r\n";
        const string b = "CREATE VIEW dbo.V AS\n\tSELECT Id, Name FROM dbo.Users";
        Assert.True(SqlNormalizer.ModulesEqual(a, b, Defaults));
    }

    [Fact]
    public void Keyword_case_is_ignored_but_identifier_case_is_kept()
    {
        Assert.True(SqlNormalizer.ModulesEqual("create view v as select id from t", "CREATE VIEW v AS SELECT id FROM t", Defaults));
        Assert.False(SqlNormalizer.ModulesEqual("SELECT Id FROM t", "SELECT ID FROM t", Defaults));
        Assert.True(SqlNormalizer.ModulesEqual("SELECT Id FROM t", "SELECT ID FROM t", Defaults with { IgnoreIdentifierCase = true }));
    }

    [Fact]
    public void Whitespace_and_case_inside_string_literals_are_meaningful()
    {
        Assert.False(SqlNormalizer.ModulesEqual("SELECT 'a  b'", "SELECT 'a b'", Defaults));
        Assert.False(SqlNormalizer.ModulesEqual("SELECT 'abc'", "SELECT 'ABC'", Defaults));
    }

    [Fact]
    public void Brackets_around_regular_identifiers_are_ignored()
    {
        Assert.True(SqlNormalizer.ModulesEqual("CREATE VIEW [dbo].[V] AS SELECT [Id] FROM [dbo].[Users]",
                                               "CREATE VIEW dbo.V AS SELECT Id FROM dbo.Users", Defaults));
    }

    [Fact]
    public void Brackets_that_are_required_are_kept()
    {
        // [Order] is a reserved word and [First Name] has a space: removing the brackets would change the code.
        Assert.Equal("SELECT [Order] , [First Name] FROM t", SqlNormalizer.NormalizeModule("SELECT [Order], [First Name] FROM t", Defaults));
    }

    [Fact]
    public void Comments_are_kept_by_default_and_can_be_ignored()
    {
        const string a = "SELECT 1 -- old comment";
        const string b = "SELECT 1 -- new comment";
        Assert.False(SqlNormalizer.ModulesEqual(a, b, Defaults));
        Assert.True(SqlNormalizer.ModulesEqual(a, b, Defaults with { IgnoreComments = true }));
        Assert.True(SqlNormalizer.ModulesEqual("SELECT /* x */ 1", "SELECT 1", Defaults with { IgnoreComments = true }));
    }

    [Fact]
    public void Comments_above_the_create_statement_are_ignored_by_default()
    {
        const string a = "-- deployed by script v2\r\n/* header */\r\nCREATE VIEW v AS SELECT 1 AS x";
        const string b = "CREATE VIEW v AS SELECT 1 AS x";
        Assert.True(SqlNormalizer.ModulesEqual(a, b, Defaults));
        Assert.False(SqlNormalizer.ModulesEqual(a, b, Defaults with { IgnoreLeadingComments = false }));
    }

    [Fact]
    public void Comment_markers_inside_strings_are_not_comments()
    {
        var options = Defaults with { IgnoreComments = true };
        Assert.False(SqlNormalizer.ModulesEqual("SELECT '-- a'", "SELECT '-- b'", options));
    }

    [Fact]
    public void Create_or_alter_matches_create()
    {
        Assert.True(SqlNormalizer.ModulesEqual("CREATE OR ALTER PROCEDURE p AS SELECT 1", "CREATE PROCEDURE p AS SELECT 1", Defaults));
        Assert.False(SqlNormalizer.ModulesEqual("CREATE OR ALTER PROCEDURE p AS SELECT 1", "CREATE PROCEDURE p AS SELECT 1",
            Defaults with { IgnoreCreateOrAlter = false }));
    }

    [Fact]
    public void Trailing_semicolons_are_ignored()
    {
        Assert.True(SqlNormalizer.ModulesEqual("CREATE VIEW v AS SELECT 1;\n", "CREATE VIEW v AS SELECT 1", Defaults));
    }

    [Fact]
    public void Meaningful_changes_are_detected()
    {
        Assert.False(SqlNormalizer.ModulesEqual("SELECT a FROM t WHERE x = 1", "SELECT a FROM t WHERE x = 2", Defaults));
        Assert.False(SqlNormalizer.ModulesEqual("SELECT a FROM t", "SELECT a, b FROM t", Defaults));
        Assert.False(SqlNormalizer.ModulesEqual("SELECT a - -1", "SELECT a --1", Defaults));
    }

    [Fact]
    public void Layout_is_preserved_when_whitespace_is_significant()
    {
        var options = Defaults with { IgnoreWhitespace = false };
        Assert.True(SqlNormalizer.ModulesEqual("SELECT 1  \r\nFROM t\r\n", "SELECT 1\nFROM t", options));
        Assert.False(SqlNormalizer.ModulesEqual("SELECT 1 FROM t", "SELECT 1\nFROM t", options));
    }

    [Theory]
    [InlineData("((0))", "(0)")]
    [InlineData("(getdate())", "getdate()")]
    [InlineData("([Qty]>(0))", "(Qty > 0)")]
    [InlineData("(N'x')", "N'x'")]
    [InlineData("([a]>=(1) AND [b]<(10))", "a >= 1 AND b < 10")]
    public void Expression_parentheses_added_by_sql_server_are_ignored(string stored, string written)
    {
        Assert.True(SqlNormalizer.ExpressionsEqual(stored, written, Defaults));
    }

    [Fact]
    public void Expression_parentheses_that_change_meaning_are_kept()
    {
        Assert.False(SqlNormalizer.ExpressionsEqual("((a + b) * c)", "(a + (b * c))", Defaults));
        Assert.False(SqlNormalizer.ExpressionsEqual("((0))", "((1))", Defaults));
    }

    [Fact]
    public void Null_and_empty_definitions_compare_equal()
    {
        Assert.True(SqlNormalizer.ModulesEqual(null, "", Defaults));
        Assert.False(SqlNormalizer.ModulesEqual(null, "SELECT 1", Defaults));
    }
}
