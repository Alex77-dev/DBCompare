using DbCompare.Application.Diff;

namespace DbCompare.Tests.Presentation;

public class TextDiffServiceTests
{
    private readonly TextDiffService _service = new();

    [Fact]
    public void Identical_text_has_no_changes_and_aligned_panes()
    {
        var diff = _service.Compute("SELECT 1\nFROM t", "SELECT 1\r\nFROM t", ignoreWhitespace: false);

        Assert.False(diff.HasChanges);
        Assert.Equal(diff.Source.Count, diff.Target.Count);
        Assert.All(diff.Source, l => Assert.Equal(DiffLineKind.Unchanged, l.Kind));
    }

    [Fact]
    public void Added_removed_and_changed_lines_are_classified_per_side()
    {
        const string source = "CREATE VIEW v AS\nSELECT a,\n  b\nFROM t\nWHERE x = 1";
        const string target = "CREATE VIEW v AS\nSELECT a,\n  c\nFROM t\nJOIN u ON 1 = 1";

        var diff = _service.Compute(source, target, ignoreWhitespace: false);

        Assert.Equal(diff.Source.Count, diff.Target.Count);
        Assert.Equal(DiffLineKind.Unchanged, diff.Source[0].Kind);
        Assert.Contains(diff.Source, l => l.Text == "  b" && l.Kind is DiffLineKind.Modified or DiffLineKind.SourceOnly);
        Assert.Contains(diff.Target, l => l.Text == "  c" && l.Kind is DiffLineKind.Modified or DiffLineKind.TargetOnly);
        Assert.True(diff.HasChanges);
    }

    [Fact]
    public void Lines_only_in_one_side_are_padded_on_the_other()
    {
        var diff = _service.Compute("a\nb\nc", "a\nc", ignoreWhitespace: false);

        var row = diff.Source.ToList().FindIndex(l => l.Text == "b");
        Assert.Equal(DiffLineKind.SourceOnly, diff.Source[row].Kind);
        Assert.Equal(DiffLineKind.Padding, diff.Target[row].Kind);
        Assert.Null(diff.Target[row].LineNumber);
        Assert.Equal(1, diff.ChangedLineCount);
    }

    [Fact]
    public void Missing_object_shows_every_line_as_only_on_the_other_side()
    {
        var diff = _service.Compute("line 1\nline 2", null, ignoreWhitespace: true);

        Assert.All(diff.Source, l => Assert.Equal(DiffLineKind.SourceOnly, l.Kind));
        Assert.All(diff.Target, l => Assert.Equal(DiffLineKind.Padding, l.Kind));
        Assert.Equal(2, diff.ChangedLineCount);
    }

    [Fact]
    public void Ignore_whitespace_hides_indentation_only_changes()
    {
        Assert.False(_service.Compute("SELECT a\nFROM t", "SELECT a\n    FROM t  ", ignoreWhitespace: true).HasChanges);
        Assert.True(_service.Compute("SELECT a\nFROM t", "SELECT a\n    FROM t  ", ignoreWhitespace: false).HasChanges);
    }

    [Fact]
    public void Both_sides_empty_is_empty()
    {
        Assert.Same(SideBySideDiff.Empty, _service.Compute(null, "", ignoreWhitespace: true));
    }
}
