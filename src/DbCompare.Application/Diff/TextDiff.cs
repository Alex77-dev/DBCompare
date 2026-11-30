namespace DbCompare.Application.Diff;

/// <summary>How one line of a side-by-side diff relates to the other side.</summary>
public enum DiffLineKind
{
    Unchanged,

    /// <summary>The line exists only in Source (left pane).</summary>
    SourceOnly,

    /// <summary>The line exists only in Target (right pane).</summary>
    TargetOnly,

    /// <summary>The line exists on both sides with different text.</summary>
    Modified,

    /// <summary>Padding that keeps the two panes aligned; there is no real line here.</summary>
    Padding,
}

/// <summary>One row of one pane. <see cref="LineNumber"/> is null for padding rows.</summary>
public sealed record DiffLine(int? LineNumber, string Text, DiffLineKind Kind);

/// <summary>
/// A side-by-side diff. <see cref="Source"/> and <see cref="Target"/> always have the same number of rows,
/// so row i of one pane is shown next to row i of the other.
/// </summary>
public sealed record SideBySideDiff(IReadOnlyList<DiffLine> Source, IReadOnlyList<DiffLine> Target)
{
    public static SideBySideDiff Empty { get; } = new([], []);

    public int ChangedLineCount => Source.Count(l => l.Kind is DiffLineKind.SourceOnly or DiffLineKind.Modified)
        + Target.Count(l => l.Kind == DiffLineKind.TargetOnly);

    public bool HasChanges => ChangedLineCount > 0;
}

/// <summary>Line-based text diff for the details pane. Pure and synchronous; callers run it off the UI thread for large texts.</summary>
public interface ITextDiffService
{
    SideBySideDiff Compute(string? sourceText, string? targetText, bool ignoreWhitespace);
}
