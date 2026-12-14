using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DbCompare.Application.Diff;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;

namespace DbCompare.Wpf.Controls;

/// <summary>
/// Two read-only AvalonEdit panes, Source left and Target right, aligned row by row with padding rows,
/// scrolled together, with changed lines highlighted and real line numbers in the margin.
/// </summary>
public partial class SideBySideDiffView : UserControl
{
    public static readonly DependencyProperty DiffProperty = DependencyProperty.Register(
        nameof(Diff), typeof(SideBySideDiff), typeof(SideBySideDiffView),
        new PropertyMetadata(SideBySideDiff.Empty, (d, _) => ((SideBySideDiffView)d).Render()));

    public static readonly DependencyProperty SourceHeaderProperty = DependencyProperty.Register(
        nameof(SourceHeader), typeof(string), typeof(SideBySideDiffView),
        new PropertyMetadata("Source", (d, e) => ((SideBySideDiffView)d).SourceHeaderText.Text = (string)e.NewValue));

    public static readonly DependencyProperty TargetHeaderProperty = DependencyProperty.Register(
        nameof(TargetHeader), typeof(string), typeof(SideBySideDiffView),
        new PropertyMetadata("Target", (d, e) => ((SideBySideDiffView)d).TargetHeaderText.Text = (string)e.NewValue));

    private const int ContextRowsAboveDifference = 3;

    private readonly DiffPane _source;
    private readonly DiffPane _target;
    private readonly ScrollSync _scrollSync;
    private int _currentRow = -1;
    private bool _navigating;

    public SideBySideDiffView()
    {
        InitializeComponent();
        SourceHeaderText.Text = SourceHeader;
        TargetHeaderText.Text = TargetHeader;
        _source = new DiffPane(SourceEditor);
        _target = new DiffPane(TargetEditor);
        _scrollSync = new ScrollSync(SourceEditor, TargetEditor);
        // A click in either pane makes that row the starting point for next/previous difference.
        SourceEditor.TextArea.Caret.PositionChanged += (_, _) => OnCaretMoved(SourceEditor);
        TargetEditor.TextArea.Caret.PositionChanged += (_, _) => OnCaretMoved(TargetEditor);
    }

    public SideBySideDiff Diff
    {
        get => (SideBySideDiff)GetValue(DiffProperty);
        set => SetValue(DiffProperty, value);
    }

    public string SourceHeader
    {
        get => (string)GetValue(SourceHeaderProperty);
        set => SetValue(SourceHeaderProperty, value);
    }

    public string TargetHeader
    {
        get => (string)GetValue(TargetHeaderProperty);
        set => SetValue(TargetHeaderProperty, value);
    }

    /// <summary>Scrolls both panes to the next block of changed lines below the current one.</summary>
    public void GoToNextDifference() => GoToDifference(forward: true);

    public void GoToPreviousDifference() => GoToDifference(forward: false);

    private void Render()
    {
        var diff = Diff ?? SideBySideDiff.Empty;
        _navigating = true;
        try
        {
            _source.Show(diff.Source);
            _target.Show(diff.Target);
        }
        finally
        {
            _navigating = false;
        }
        _currentRow = -1;
        _scrollSync.Reset();
        // Bring the first change into view once both panes have laid out their new text.
        var first = BlockStarts(diff).FirstOrDefault(-1);
        if (first > 0)
            Dispatcher.BeginInvoke(() => ScrollToRow(first), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnCaretMoved(TextEditor editor)
    {
        if (!_navigating)
            _currentRow = editor.TextArea.Caret.Line - 1;
    }

    private void GoToDifference(bool forward)
    {
        var starts = BlockStarts(Diff ?? SideBySideDiff.Empty);
        if (starts.Count == 0)
            return;
        var current = CurrentRow();
        var next = forward
            ? starts.FirstOrDefault(s => s > current, starts[0])
            : starts.LastOrDefault(s => s < current, starts[^1]);
        ScrollToRow(next);
    }

    /// <summary>
    /// The row next/previous counts from: the last difference shown or clicked row, unless the user has since
    /// scrolled it out of view, in which case the top of the view (so "next" means next below what is on screen).
    /// </summary>
    private int CurrentRow()
    {
        var textView = SourceEditor.TextArea.TextView;
        if (!textView.VisualLinesValid || textView.VisualLines.Count == 0)
            return _currentRow;
        var firstVisible = textView.VisualLines[0].FirstDocumentLine.LineNumber - 1;
        var lastVisible = textView.VisualLines[^1].LastDocumentLine.LineNumber - 1;
        if (_currentRow >= firstVisible && _currentRow <= lastVisible)
            return _currentRow;
        return firstVisible - 1;
    }

    /// <summary>
    /// Puts <paramref name="row"/> a few rows below the top of both panes. Both panes hold the same rows (padding keeps
    /// them aligned) at the same line height, so one vertical offset, computed once, shows the same region on each side.
    /// </summary>
    private void ScrollToRow(int row)
    {
        var lineCount = SourceEditor.Document.LineCount;
        if (lineCount == 0)
            return;
        var line = Math.Clamp(row + 1, 1, lineCount);
        _currentRow = line - 1;

        _navigating = true;
        try
        {
            SetCaret(SourceEditor, line);
            SetCaret(TargetEditor, line);
        }
        finally
        {
            _navigating = false;
        }

        var textView = SourceEditor.TextArea.TextView;
        var top = textView.GetVisualTopByDocumentLine(line);
        var offset = Math.Max(0, top - ContextRowsAboveDifference * textView.DefaultLineHeight);
        _scrollSync.ScrollBothTo(offset, horizontalOffset: 0);
    }

    private static void SetCaret(TextEditor editor, int line)
    {
        if (editor.Document.LineCount == 0)
            return;
        editor.TextArea.Caret.Line = Math.Min(line, editor.Document.LineCount);
        editor.TextArea.Caret.Column = 1;
    }

    private static List<int> BlockStarts(SideBySideDiff diff)
    {
        var starts = new List<int>();
        var wasChanged = false;
        var rows = Math.Max(diff.Source.Count, diff.Target.Count);
        for (var i = 0; i < rows; i++)
        {
            var changed = (i < diff.Source.Count && IsChanged(diff.Source[i].Kind)) || (i < diff.Target.Count && IsChanged(diff.Target[i].Kind));
            if (changed && !wasChanged)
                starts.Add(i);
            wasChanged = changed;
        }
        return starts;
    }

    private static bool IsChanged(DiffLineKind kind) => kind is DiffLineKind.SourceOnly or DiffLineKind.TargetOnly or DiffLineKind.Modified;

    /// <summary>
    /// Keeps the two panes at the same vertical and horizontal offset.
    /// </summary>
    /// <remarks>
    /// A ScrollViewer applies a new offset only at its next layout pass and raises ScrollChanged then. The old code
    /// treated that late event from the follower as a user scroll and pushed the leader back to an older offset, and
    /// when the follower clamped (e.g. its longest line is shorter, so it cannot scroll as far right) it pulled the
    /// leader back to the clamp every time: the scroll bars "froze". Here every offset this class asks for is
    /// remembered per pane and axis, and the ScrollChanged that delivers it is not echoed back.
    /// </remarks>
    private sealed class ScrollSync
    {
        private readonly TextEditor _source;
        private readonly TextEditor _target;
        private readonly Dictionary<TextEditor, double?> _pendingVertical = new();
        private readonly Dictionary<TextEditor, double?> _pendingHorizontal = new();
        private bool _clearQueued;

        public ScrollSync(TextEditor source, TextEditor target)
        {
            _source = source;
            _target = target;
            Reset();
            source.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => OnScrollChanged(source, target, e)));
            target.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => OnScrollChanged(target, source, e)));
        }

        public void Reset()
        {
            foreach (var editor in new[] { _source, _target })
            {
                _pendingVertical[editor] = null;
                _pendingHorizontal[editor] = null;
            }
            Request(_source, vertical: 0, horizontal: 0, clamp: false);
            Request(_target, vertical: 0, horizontal: 0, clamp: false);
        }

        public void ScrollBothTo(double verticalOffset, double horizontalOffset)
        {
            // Not clamped: new text may not be laid out yet, so the extents can still be stale. ScrollViewer clamps.
            Request(_source, verticalOffset, horizontalOffset, clamp: false);
            Request(_target, verticalOffset, horizontalOffset, clamp: false);
            // Once layout has run, make sure both ended up at the same place (they can differ if one side clamped).
            _source.Dispatcher.BeginInvoke(() =>
            {
                if (Math.Abs(_target.VerticalOffset - _source.VerticalOffset) > 0.5)
                    Request(_target, _source.VerticalOffset, null, clamp: true);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void OnScrollChanged(TextEditor sender, TextEditor other, ScrollChangedEventArgs e)
        {
            // Only the editor's own ScrollViewer, not a nested one (e.g. a tooltip or completion list).
            if (e.OriginalSource is not ScrollViewer viewer || viewer.TemplatedParent != sender)
                return;

            if (e.VerticalChange != 0)
            {
                if (_pendingVertical[sender] is not null)
                    _pendingVertical[sender] = null; // Our own request arriving: don't echo it back.
                else
                    Request(other, e.VerticalOffset, null, clamp: true);
            }

            if (e.HorizontalChange != 0)
            {
                if (_pendingHorizontal[sender] is not null)
                    _pendingHorizontal[sender] = null;
                else
                    Request(other, null, e.HorizontalOffset, clamp: true);
            }

            // The extent changed without a scroll: a pane finished laying out new text. Source leads, so a pane whose
            // earlier scroll was clamped against its old, shorter text catches up instead of pulling Source back.
            if (e.VerticalChange == 0 && e.ExtentHeightChange != 0 && _pendingVertical[_target] is null
                && Math.Abs(_target.VerticalOffset - _source.VerticalOffset) > 0.5)
                Request(_target, _source.VerticalOffset, null, clamp: true);
        }

        private void Request(TextEditor editor, double? vertical, double? horizontal, bool clamp)
        {
            if (vertical is { } v)
            {
                if (clamp)
                    v = Math.Clamp(v, 0, Math.Max(0, editor.ExtentHeight - editor.ViewportHeight));
                if (Math.Abs(editor.VerticalOffset - v) > 0.5)
                {
                    _pendingVertical[editor] = v;
                    editor.ScrollToVerticalOffset(v);
                }
            }
            if (horizontal is { } h)
            {
                if (clamp)
                    h = Math.Clamp(h, 0, Math.Max(0, editor.ExtentWidth - editor.ViewportWidth));
                if (Math.Abs(editor.HorizontalOffset - h) > 0.5)
                {
                    _pendingHorizontal[editor] = h;
                    editor.ScrollToHorizontalOffset(h);
                }
            }
            QueueClear();
        }

        /// <summary>
        /// A request the ScrollViewer turns into no movement (it clamped to where it already was) raises no
        /// ScrollChanged, so pending marks are dropped once layout has run, or they would swallow the user's next scroll.
        /// </summary>
        private void QueueClear()
        {
            if (_clearQueued)
                return;
            _clearQueued = true;
            _source.Dispatcher.BeginInvoke(() =>
            {
                _clearQueued = false;
                foreach (var editor in new[] { _source, _target })
                {
                    _pendingVertical[editor] = null;
                    _pendingHorizontal[editor] = null;
                }
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>One editor with its diff background and line-number margin.</summary>
    private sealed class DiffPane
    {
        private readonly TextEditor _editor;
        private readonly DiffBackgroundRenderer _background = new();
        private readonly DiffLineNumberMargin _margin = new();

        public DiffPane(TextEditor editor)
        {
            _editor = editor;
            editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition("TSQL");
            editor.TextArea.TextView.BackgroundRenderers.Add(_background);
            editor.TextArea.LeftMargins.Insert(0, _margin);
            editor.TextArea.LeftMargins.Insert(1, DottedLineMargin.Create());
            editor.Options.EnableHyperlinks = false;
            editor.Options.EnableEmailHyperlinks = false;
            editor.Options.HighlightCurrentLine = false;
        }

        public void Show(IReadOnlyList<DiffLine> lines)
        {
            _background.Lines = lines;
            _margin.Lines = lines;
            _editor.Text = string.Join("\n", lines.Select(l => l.Text));
            _margin.InvalidateMeasure();
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }
    }

    private static class DiffBrushes
    {
        public static readonly Brush SourceOnly = Make(0xE3, 0xF4, 0xE1);
        public static readonly Brush TargetOnly = Make(0xFB, 0xE4, 0xE2);
        public static readonly Brush Modified = Make(0xFF, 0xF2, 0xC6);
        public static readonly Brush Padding = MakePadding();

        public static Brush? For(DiffLineKind kind) => kind switch
        {
            DiffLineKind.SourceOnly => SourceOnly,
            DiffLineKind.TargetOnly => TargetOnly,
            DiffLineKind.Modified => Modified,
            DiffLineKind.Padding => Padding,
            _ => null,
        };

        private static Brush Make(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        // Diagonal hatch for rows that only exist to keep the panes aligned.
        private static Brush MakePadding()
        {
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Make(0xF4, 0xF4, 0xF4), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
            group.Children.Add(new GeometryDrawing(null, new Pen(Make(0xE2, 0xE2, 0xE2), 1), new LineGeometry(new Point(0, 8), new Point(8, 0))));
            var brush = new DrawingBrush(group)
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 8, 8),
                ViewportUnits = BrushMappingMode.Absolute,
            };
            // Rasterize the tile once instead of on every frame while scrolling.
            RenderOptions.SetCachingHint(brush, CachingHint.Cache);
            brush.Freeze();
            return brush;
        }
    }

    private sealed class DiffBackgroundRenderer : IBackgroundRenderer
    {
        public IReadOnlyList<DiffLine> Lines { get; set; } = [];

        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            foreach (var visualLine in textView.VisualLines)
            {
                var index = visualLine.FirstDocumentLine.LineNumber - 1;
                if (index < 0 || index >= Lines.Count || DiffBrushes.For(Lines[index].Kind) is not { } brush)
                    continue;
                var top = visualLine.VisualTop - textView.ScrollOffset.Y;
                drawingContext.DrawRectangle(brush, null, new Rect(0, top, textView.ActualWidth, visualLine.Height));
            }
        }
    }

    /// <summary>Shows each row's line number in its own definition (blank for padding) and a +, − or ~ marker.</summary>
    private sealed class DiffLineNumberMargin : AbstractMargin
    {
        private static readonly Typeface Typeface = new("Consolas");

        public IReadOnlyList<DiffLine> Lines { get; set; } = [];

        protected override Size MeasureOverride(Size availableSize)
        {
            var digits = Math.Max(3, Lines.Count == 0 ? 1 : (Lines.Max(l => l.LineNumber ?? 0)).ToString(CultureInfo.InvariantCulture).Length);
            return new Size(Text(new string('9', digits) + "  ").WidthIncludingTrailingWhitespace + 8, 0);
        }

        protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
        {
            if (oldTextView is not null) oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
            base.OnTextViewChanged(oldTextView, newTextView);
            if (newTextView is not null) newTextView.VisualLinesChanged += OnVisualLinesChanged;
            InvalidateVisual();
        }

        private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

        protected override void OnRender(DrawingContext drawingContext)
        {
            var textView = TextView;
            drawingContext.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
            if (textView is null || !textView.VisualLinesValid)
                return;
            foreach (var visualLine in textView.VisualLines)
            {
                var index = visualLine.FirstDocumentLine.LineNumber - 1;
                if (index < 0 || index >= Lines.Count)
                    continue;
                var line = Lines[index];
                var top = visualLine.VisualTop - textView.ScrollOffset.Y;
                if (DiffBrushes.For(line.Kind) is { } brush)
                    drawingContext.DrawRectangle(brush, null, new Rect(0, top, RenderSize.Width, visualLine.Height));
                if (line.LineNumber is not { } number)
                    continue;
                var marker = line.Kind switch
                {
                    DiffLineKind.SourceOnly => "+",
                    DiffLineKind.TargetOnly => "−",
                    DiffLineKind.Modified => "~",
                    _ => " ",
                };
                var text = Text(number.ToString(CultureInfo.InvariantCulture));
                drawingContext.DrawText(text, new Point(RenderSize.Width - 18 - text.Width, top));
                drawingContext.DrawText(Text(marker), new Point(RenderSize.Width - 12, top));
            }
        }

        private FormattedText Text(string value) => new(
            value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface, 12, Brushes.Gray,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
}
