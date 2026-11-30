using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;

namespace DbCompare.Application.Diff;

/// <summary><see cref="ITextDiffService"/> built on DiffPlex (Apache 2.0).</summary>
public sealed class TextDiffService : ITextDiffService
{
    public SideBySideDiff Compute(string? sourceText, string? targetText, bool ignoreWhitespace)
    {
        var source = Normalize(sourceText);
        var target = Normalize(targetText);
        if (source.Length == 0 && target.Length == 0)
            return SideBySideDiff.Empty;

        var model = SideBySideDiffBuilder.Diff(source, target, ignoreWhiteSpace: ignoreWhitespace, ignoreCase: false);
        return new SideBySideDiff(
            model.OldText.Lines.Select(l => Map(l, DiffLineKind.SourceOnly)).ToList(),
            model.NewText.Lines.Select(l => Map(l, DiffLineKind.TargetOnly)).ToList());
    }

    // An absent object is an empty pane, not a pane with one blank line.
    private static string Normalize(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Replace("\r\n", "\n").Replace('\r', '\n');

    private static DiffLine Map(DiffPiece piece, DiffLineKind changedKind) => piece.Type switch
    {
        ChangeType.Unchanged => new DiffLine(piece.Position, piece.Text ?? string.Empty, DiffLineKind.Unchanged),
        ChangeType.Deleted or ChangeType.Inserted => new DiffLine(piece.Position, piece.Text ?? string.Empty, changedKind),
        ChangeType.Modified => new DiffLine(piece.Position, piece.Text ?? string.Empty, DiffLineKind.Modified),
        _ => new DiffLine(null, string.Empty, DiffLineKind.Padding),
    };
}
