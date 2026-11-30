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

    private readonly DiffPane _source;
    private readonly DiffPane _target;
    private bool _syncingScroll;

    public SideBySideDiffView()
    {
        InitializeComponent();
        SourceHeaderText.Text = SourceHeader;
        TargetHeaderText.Text = TargetHeader;
        _source = new DiffPane(SourceEditor);
        _target = new DiffPane(TargetEditor);
        // ScrollChanged bubbles from each editor's inner ScrollViewer and also fires when the extent changes
        // (new text), which TextView.ScrollOffsetChanged alone missed, leaving the panes out of step.
        SourceEditor.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => SyncScroll(e, TargetEditor)));
        TargetEditor.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => SyncScroll(e, SourceEditor)));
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
        _source.Show(diff.Source);
        _target.Show(diff.Target);
        SourceEditor.ScrollToHome();
        TargetEditor.ScrollToHome();
        // Bring the first change into view once both panes have laid out their new text.
        var first = BlockStarts(diff).FirstOrDefault(-1);
        if (first > 0)
            Dispatcher.BeginInvoke(() => ScrollToRow(first, moveCaret: true), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void GoToDifference(bool forward)
    {
        var starts = BlockStarts(Diff ?? SideBySideDiff.Empty);
        if (starts.Count == 0)
            return;
        var current = SourceEditor.TextArea.Caret.Line - 1;
        var next = forward
            ? starts.FirstOrDefault(s => s > current, starts[0])
            : starts.LastOrDefault(s => s < current, starts[^1]);
        ScrollToRow(next, moveCaret: true);
    }

    private void ScrollToRow(int row, bool moveCaret)
    {
        if (SourceEditor.Document.LineCount == 0)
            return;
        var line = Math.Clamp(row + 1, 1, SourceEditor.Document.LineCount);
        if (moveCaret)
        {
            SourceEditor.TextArea.Caret.Line = line;
            SourceEditor.TextArea.Caret.Column = 1;
        }
        // Both panes have the same rows, so put the same row at the same offset in each.
        _syncingScroll = true;
        try
        {
            SourceEditor.ScrollTo(line, 1);
            TargetEditor.ScrollTo(Math.Min(line, Math.Max(1, TargetEditor.Document.LineCount)), 1);
        }
        finally
        {
            _syncingScroll = false;
        }
        TargetEditor.ScrollToVerticalOffset(SourceEditor.VerticalOffset);
    }

    private static List<int> BlockStarts(SideBySideDiff diff)
    {
        var starts = new List<int>();
        var wasChanged = false;
        for (var i = 0; i < diff.Source.Count; i++)
        {
            var changed = IsChanged(diff.Source[i].Kind) || (i < diff.Target.Count && IsChanged(diff.Target[i].Kind));
            if (changed && !wasChanged)
                starts.Add(i);
            wasChanged = changed;
        }
        return starts;
    }

    private static bool IsChanged(DiffLineKind kind) => kind is DiffLineKind.SourceOnly or DiffLineKind.TargetOnly or DiffLineKind.Modified;

    private void SyncScroll(ScrollChangedEventArgs e, TextEditor other)
    {
        if (_syncingScroll || (e.VerticalChange == 0 && e.HorizontalChange == 0 && e.ExtentHeightChange == 0))
            return;
        _syncingScroll = true;
        try
        {
            if (e.VerticalChange == 0 && e.HorizontalChange == 0)
            {
                // Only the extent changed: a pane finished laying out new text. Source leads, so a pane whose
                // earlier scroll was clamped against its old, shorter text catches up instead of pulling Source back.
                if (Math.Abs(TargetEditor.VerticalOffset - SourceEditor.VerticalOffset) > 0.5)
                    TargetEditor.ScrollToVerticalOffset(SourceEditor.VerticalOffset);
                return;
            }
            if (Math.Abs(other.VerticalOffset - e.VerticalOffset) > 0.5)
                other.ScrollToVerticalOffset(e.VerticalOffset);
            if (Math.Abs(other.HorizontalOffset - e.HorizontalOffset) > 0.5)
                other.ScrollToHorizontalOffset(e.HorizontalOffset);
        }
        finally
        {
            _syncingScroll = false;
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
