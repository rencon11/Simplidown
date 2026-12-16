using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Simplidown.Editor;

public sealed class MarkdownEditorControl : Control
{
    private const TextFormatFlags MeasureFlags =
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;

    private const int MaxContentWidth = 820;
    private const int HorizontalPadding = 36;
    private const int TopPadding = 28;
    private const int BottomPadding = 120;
    private const int ScrollbarWidth = 10;
    private const int ScrollbarMargin = 4;

    private readonly Dictionary<(int HeadingLevel, InlineStyleFlags Style), Font> _fontCache = new();
    private readonly System.Windows.Forms.Timer _caretTimer;

    private readonly List<VisualLine> _visualLines = [];
    private int _totalDocumentHeight;
    private int _scrollY;
    private bool _layoutDirty = true;

    private bool _caretVisible = true;
    private int _desiredCaretX = -1;
    private bool _isSelectingWithMouse;
    private bool _isDraggingScrollbar;
    private int _scrollbarDragOffsetY;
    private bool _isHoveringScrollbar;

    private int _clickCount;
    private DateTime _lastClickTime = DateTime.MinValue;
    private Point _lastClickPoint;

    private EditorTheme _theme = EditorTheme.Dark;
    private float _baseFontSize = 11.5f;
    private bool _sourceMode;
    private string _uiFontFamily;
    private string _monoFontFamily;

    private bool _isImeComposing;
    private string _imeCompositionText = string.Empty;
    private byte[] _imeCompositionAttrs = [];
    private int _imeCursorPos;

    public MarkdownDocument Document { get; } = new();

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public EditorTheme Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            BackColor = _theme.EditorBackground;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float BaseFontSize
    {
        get => _baseFontSize;
        set
        {
            float clamped = Math.Clamp(value, 8.5f, 24f);
            if (Math.Abs(_baseFontSize - clamped) < 0.01f) return;
            _baseFontSize = clamped;
            ClearFontCache();
            InvalidateLayout();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool SourceMode
    {
        get => _sourceMode;
        set
        {
            if (_sourceMode == value) return;
            _sourceMode = value;
            InvalidateLayout();
            ModeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? ModeChanged;

    private sealed class VisualLine
    {
        public int LineIndex { get; init; }
        public int Y { get; init; }
        public int Height { get; set; }
        public float BaselineY { get; set; }
        public int ContentLeft { get; init; }
        public int BlockLeft { get; init; }
        public bool IsFirstOfLogicalLine { get; init; }
        public bool IsRenderedMathBlock { get; init; }
        public int MathBlockEndLine { get; init; } = -1;
        public bool IsRenderedTable { get; init; }
        public int TableEndLine { get; init; } = -1;
        public TableLayout? Table { get; init; }
        public BlockInfo Block { get; init; } = new();
        public List<VisualRun> Runs { get; } = [];
        public Rectangle CheckboxRect { get; set; } = Rectangle.Empty;
        public int FirstSourceIndex { get; set; }
        public int LastSourceIndex { get; set; }
    }

    private sealed class TableLayout
    {
        public int TableX { get; init; }
        public int TableWidth { get; init; }
        public int TableHeight { get; init; }
        public int ColumnCount { get; init; }
        public int[] ColumnWidths { get; init; } = [];
        public int[] ColumnOffsets { get; init; } = [];
        public TableAlignment[] Alignments { get; init; } = [];
        public List<TableRowLayout> Rows { get; } = [];
    }

    private sealed class TableRowLayout
    {
        public int LineIndex { get; init; }
        public bool IsHeader { get; init; }
        public int YOffset { get; init; }
        public int Height { get; init; }
        public List<TableCellLayout> Cells { get; } = [];
    }

    private sealed class TableCellLayout
    {
        public int ColumnIndex { get; init; }
        public int SourceStart { get; init; }
        public int SourceEnd { get; init; }
        public List<TableCellLineLayout> Lines { get; } = [];
    }

    private sealed class TableCellLineLayout
    {
        public int YOffset { get; init; }
        public int Height { get; init; }
        public float BaselineY { get; init; }
        public int ContentWidth { get; init; }
        public List<VisualRun> Runs { get; } = [];
    }

    private sealed class VisualRun
    {
        public int X { get; set; }
        public int Width { get; init; }
        public int Height { get; init; }
        public float BaselineOffset { get; init; }
        public int SourceStart { get; init; }
        public int SourceLength { get; init; }
        public int SourceEnd => SourceStart + SourceLength;
        public string Text { get; init; } = string.Empty;
        public InlineStyleFlags Style { get; init; }
        public Font Font { get; init; } = SystemFonts.DefaultFont;
        public bool IsAtomic { get; init; }
        public bool IsCheckbox { get; init; }
        public bool IsChecked { get; init; }
        public bool IsMath { get; init; }
        public bool IsDisplayMath { get; init; }
        public LatexMathRenderer.MathBox? MathLayout { get; init; }
        public string? LinkUrl { get; init; }
        public bool IsImeComposition { get; init; }
        public byte ImeAttr { get; init; }
        public int ImeStart { get; init; }
    }

    public MarkdownEditorControl()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable,
            true);

        _uiFontFamily = PickAvailableFont("Yu Gothic UI", "Meiryo UI", "Segoe UI");
        _monoFontFamily = PickAvailableFont("Cascadia Mono", "Consolas", "Courier New");

        BackColor = _theme.EditorBackground;
        Cursor = Cursors.IBeam;
        TabStop = true;

        _caretTimer = new System.Windows.Forms.Timer { Interval = 530 };
        _caretTimer.Tick += (_, _) =>
        {
            if (Focused)
            {
                _caretVisible = !_caretVisible;
                Invalidate();
            }
        };
        _caretTimer.Start();

        Document.DocumentChanged += (_, _) =>
        {
            _desiredCaretX = -1;
            InvalidateLayout();
            EnsureCaretVisible();
            ResetCaretBlink();
        };

        Document.SelectionChanged += (_, _) =>
        {
            // Caret line change can reveal/hide markdown syntax tokens in Live Preview
            InvalidateLayout();
            EnsureCaretVisible();
            ResetCaretBlink();
            UpdateImePosition();
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _caretTimer.Stop();
            _caretTimer.Dispose();
            ClearFontCache();
        }
        base.Dispose(disposing);
    }

    private static string PickAvailableFont(params string[] candidates)
    {
        using var installed = new InstalledFontCollection();
        var names = new HashSet<string>(installed.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in candidates)
        {
            if (names.Contains(candidate))
                return candidate;
        }
        return SystemFonts.DefaultFont.FontFamily.Name;
    }

    private void ClearFontCache()
    {
        foreach (var font in _fontCache.Values)
            font.Dispose();
        _fontCache.Clear();
        LatexMathRenderer.ClearCache();
    }

    private Font GetFont(int headingLevel, InlineStyleFlags style)
    {
        InlineStyleFlags fontRelevant = style & (InlineStyleFlags.Bold | InlineStyleFlags.Italic | InlineStyleFlags.Strikethrough | InlineStyleFlags.Code | InlineStyleFlags.Link | InlineStyleFlags.Math);
        var key = (headingLevel, fontRelevant);
        if (_fontCache.TryGetValue(key, out var cached))
            return cached;

        bool isMono = _sourceMode || (fontRelevant & (InlineStyleFlags.Code | InlineStyleFlags.Math)) != 0;
        string family = isMono ? _monoFontFamily : _uiFontFamily;

        float size = _baseFontSize;
        FontStyle fs = FontStyle.Regular;

        if (!_sourceMode && headingLevel > 0)
        {
            size = headingLevel switch
            {
                1 => _baseFontSize * 1.95f,
                2 => _baseFontSize * 1.55f,
                3 => _baseFontSize * 1.28f,
                4 => _baseFontSize * 1.12f,
                5 => _baseFontSize * 1.04f,
                _ => _baseFontSize
            };
            fs |= FontStyle.Bold;
        }
        else if (isMono && !_sourceMode)
        {
            size = Math.Max(8.5f, _baseFontSize * 0.92f);
        }

        if ((fontRelevant & InlineStyleFlags.Bold) != 0) fs |= FontStyle.Bold;
        if ((fontRelevant & InlineStyleFlags.Italic) != 0) fs |= FontStyle.Italic;
        if ((fontRelevant & InlineStyleFlags.Strikethrough) != 0) fs |= FontStyle.Strikeout;
        if ((fontRelevant & InlineStyleFlags.Link) != 0) fs |= FontStyle.Underline;

        var font = new Font(family, size, fs, GraphicsUnit.Point);
        _fontCache[key] = font;
        return font;
    }

    private void InvalidateLayout()
    {
        _layoutDirty = true;
        Invalidate();
    }

    private void ResetCaretBlink()
    {
        _caretVisible = true;
        _caretTimer.Stop();
        _caretTimer.Start();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        InvalidateLayout();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        ResetCaretBlink();
        UpdateImePosition();
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        if (_isImeComposing)
        {
            ImeHelper.CompleteComposition(Handle);
            ClearImeComposition();
        }
        _caretVisible = false;
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        Keys keyCode = keyData & Keys.KeyCode;
        return keyCode is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Tab or Keys.Enter or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown
            || base.IsInputKey(keyData);
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case ImeHelper.WM_IME_SETCONTEXT:
                m.LParam = (IntPtr)(m.LParam.ToInt64() & ~ImeHelper.ISC_SHOWUICOMPOSITIONWINDOW);
                base.WndProc(ref m);
                return;

            case ImeHelper.WM_IME_STARTCOMPOSITION:
                if (Document.HasSelection)
                {
                    Document.Delete();
                }
                _isImeComposing = true;
                _imeCompositionText = string.Empty;
                _imeCompositionAttrs = [];
                _imeCursorPos = 0;
                UpdateImePosition();
                return;

            case ImeHelper.WM_IME_COMPOSITION:
                HandleImeComposition(m.LParam.ToInt64());
                return;

            case ImeHelper.WM_IME_ENDCOMPOSITION:
                ClearImeComposition();
                UpdateImePosition();
                return;
        }

        base.WndProc(ref m);
    }

    private void HandleImeComposition(long lParam)
    {
        if (lParam == 0)
        {
            _imeCompositionText = string.Empty;
            _imeCompositionAttrs = [];
            _imeCursorPos = 0;
            InvalidateLayout();
            UpdateImePosition();
            return;
        }

        if ((lParam & ImeHelper.GCS_RESULTSTR) != 0)
        {
            string result = ImeHelper.GetCompositionString(Handle, ImeHelper.GCS_RESULTSTR);
            _imeCompositionText = string.Empty;
            _imeCompositionAttrs = [];
            _imeCursorPos = 0;

            if (!string.IsNullOrEmpty(result))
            {
                Document.InsertText(result);
            }
            else
            {
                InvalidateLayout();
            }
        }

        if ((lParam & ImeHelper.GCS_COMPSTR) != 0)
        {
            _isImeComposing = true;
            _imeCompositionText = ImeHelper.GetCompositionString(Handle, ImeHelper.GCS_COMPSTR);
            _imeCompositionAttrs = (lParam & ImeHelper.GCS_COMPATTR) != 0
                ? ImeHelper.GetCompositionAttributes(Handle)
                : [];
            _imeCursorPos = (lParam & ImeHelper.GCS_CURSORPOS) != 0
                ? ImeHelper.GetCompositionCursorPos(Handle)
                : _imeCompositionText.Length;
            _imeCursorPos = Math.Clamp(_imeCursorPos, 0, _imeCompositionText.Length);

            InvalidateLayout();
            EnsureCaretVisible();
            ResetCaretBlink();
            UpdateImePosition();
        }
        else if ((lParam & ImeHelper.GCS_RESULTSTR) != 0)
        {
            UpdateImePosition();
        }
    }

    private void ClearImeComposition()
    {
        bool hadText = !string.IsNullOrEmpty(_imeCompositionText);
        _isImeComposing = false;
        _imeCompositionText = string.Empty;
        _imeCompositionAttrs = [];
        _imeCursorPos = 0;
        if (hadText)
        {
            InvalidateLayout();
        }
    }

    private void UpdateImePosition()
    {
        if (!IsHandleCreated || !Focused) return;
        EnsureLayout();
        var (anchorRect, anchorFont) = GetImeAnchorVisualInfo();
        Point clientPt = new(anchorRect.X, anchorRect.Y - _scrollY);
        ImeHelper.UpdateCompositionWindow(Handle, clientPt, anchorRect.Height, anchorFont);
    }

    private (int ContentLeft, int ContentWidth) GetContentColumnBounds()
    {
        int available = Math.Max(200, ClientSize.Width - HorizontalPadding * 2 - ScrollbarWidth - ScrollbarMargin * 2);
        int width = Math.Min(MaxContentWidth, available);
        int left = Math.Max(HorizontalPadding, (ClientSize.Width - ScrollbarWidth - width) / 2);
        return (left, width);
    }

    private void EnsureLayout()
    {
        if (!_layoutDirty) return;
        _layoutDirty = false;
        _visualLines.Clear();

        var (baseLeft, contentWidth) = GetContentColumnBounds();
        var blocks = Document.GetBlocks();
        var lines = Document.Lines;
        int y = TopPadding;

        using var measureGraphics = CreateGraphics();
        int baseLineHeight = MeasureTextSize(measureGraphics, "あAg", GetFont(0, InlineStyleFlags.None)).Height;
        var (selStart, selEnd) = Document.GetNormalizedSelection();
        bool hasSelection = Document.HasSelection;

        for (int lineIdx = 0; lineIdx < lines.Count; lineIdx++)
        {
            string lineText = lines[lineIdx];
            BlockInfo block = blocks[lineIdx];
            bool isActive = lineIdx == Document.Caret.Line;
            int caretCol = isActive ? Document.Caret.Column : -1;

            // Collapsed multi-line display math block ($$ ... $$) when caret/selection is outside
            if (!_sourceMode && block.Kind == BlockKind.MathFence && block.IsMathFenceOpen && block.MathBlockEndLine > lineIdx)
            {
                bool caretInMathBlock = Document.Caret.Line >= block.MathBlockStartLine && Document.Caret.Line <= block.MathBlockEndLine;
                bool selInMathBlock = hasSelection && selEnd.Line >= block.MathBlockStartLine && selStart.Line <= block.MathBlockEndLine;
                if (!caretInMathBlock && !selInMathBlock)
                {
                    int startContent = lineIdx + 1;
                    int endContent = block.MathBlockEndLine - 1;
                    var mathLines = new List<string>();
                    for (int m = startContent; m <= endContent; m++)
                        mathLines.Add(lines[m]);
                    string combinedLatex = string.Join(" ", mathLines).Trim();

                    var mathBox = LatexMathRenderer.Layout(measureGraphics, combinedLatex, _baseFontSize * 1.18f, isDisplay: true);
                    int padX = 8;
                    int padY = 10;
                    int runW = (int)MathF.Ceiling(mathBox.Width) + padX * 2;
                    int runH = (int)MathF.Ceiling(mathBox.Height) + padY * 2;
                    int blockHeight = Math.Max(baseLineHeight + 16, runH + 4);
                    int centeredX = baseLeft + Math.Max(0, (contentWidth - runW) / 2);

                    y += 6;
                    var mathVl = new VisualLine
                    {
                        LineIndex = lineIdx,
                        Y = y,
                        Height = blockHeight,
                        BaselineY = (blockHeight - mathBox.Height) * 0.5f + mathBox.Ascent,
                        ContentLeft = baseLeft,
                        BlockLeft = baseLeft,
                        IsFirstOfLogicalLine = true,
                        IsRenderedMathBlock = true,
                        MathBlockEndLine = block.MathBlockEndLine,
                        Block = block,
                        FirstSourceIndex = 0,
                        LastSourceIndex = lineText.Length
                    };
                    mathVl.Runs.Add(new VisualRun
                    {
                        X = centeredX,
                        Width = runW,
                        Height = runH,
                        BaselineOffset = mathBox.Ascent + padY,
                        SourceStart = 0,
                        SourceLength = lineText.Length,
                        Text = combinedLatex,
                        Style = InlineStyleFlags.Math,
                        Font = GetFont(0, InlineStyleFlags.None),
                        IsAtomic = true,
                        IsMath = true,
                        IsDisplayMath = true,
                        MathLayout = mathBox
                    });
                    _visualLines.Add(mathVl);
                    y += blockHeight + 8;
                    lineIdx = block.MathBlockEndLine;
                    continue;
                }
            }

            // Collapsed GFM table when caret/selection is outside the table
            if (!_sourceMode && block.Kind == BlockKind.TableHeader && block.TableEndLine > lineIdx)
            {
                bool caretInTable = Document.Caret.Line >= block.TableStartLine && Document.Caret.Line <= block.TableEndLine;
                bool selInTable = hasSelection && selEnd.Line >= block.TableStartLine && selStart.Line <= block.TableEndLine;
                if (!caretInTable && !selInTable)
                {
                    var tableLayout = BuildTableLayout(measureGraphics, lines, block, baseLeft, contentWidth, baseLineHeight);
                    y += 8;
                    var tableVl = new VisualLine
                    {
                        LineIndex = lineIdx,
                        Y = y,
                        Height = tableLayout.TableHeight,
                        BaselineY = baseLineHeight,
                        ContentLeft = baseLeft,
                        BlockLeft = baseLeft,
                        IsFirstOfLogicalLine = true,
                        IsRenderedTable = true,
                        TableEndLine = block.TableEndLine,
                        Table = tableLayout,
                        Block = block,
                        FirstSourceIndex = 0,
                        LastSourceIndex = lineText.Length
                    };
                    _visualLines.Add(tableVl);
                    y += tableLayout.TableHeight + 10;
                    lineIdx = block.TableEndLine;
                    continue;
                }
            }

            int headingLevel = (!_sourceMode && block.Kind == BlockKind.Heading) ? block.HeadingLevel : 0;
            Font lineBaseFont = GetFont(headingLevel, block.Kind == BlockKind.CodeBlockLine ? InlineStyleFlags.Code : InlineStyleFlags.None);
            int lineTextHeight = MeasureTextSize(measureGraphics, "あAg", lineBaseFont).Height;
            float lineBaseAscent = GetFontBaselineOffset(lineBaseFont, lineTextHeight);

            int extraTop = 0;
            int extraBottom = 4;
            if (!_sourceMode)
            {
                if (block.Kind == BlockKind.Heading)
                {
                    extraTop = block.HeadingLevel <= 2 ? 12 : 8;
                    extraBottom = block.HeadingLevel <= 2 ? 10 : 6;
                }
                else if (block.Kind == BlockKind.HorizontalRule)
                {
                    extraTop = 8;
                    extraBottom = 8;
                }
                else if (block.Kind is BlockKind.CodeBlockLine or BlockKind.MathBlockLine)
                {
                    extraBottom = 2;
                }
            }

            y += extraTop;

            int blockIndentPx = 0;
            if (!_sourceMode)
            {
                if (block.Kind is BlockKind.BulletList or BlockKind.TaskList or BlockKind.OrderedList)
                {
                    blockIndentPx = (block.IndentSpaces / 2) * 22 + 6;
                }
                else if (block.Kind == BlockKind.Blockquote)
                {
                    blockIndentPx = block.QuoteDepth * 16 + 8;
                }
                else if (block.Kind is BlockKind.CodeBlockLine or BlockKind.CodeFence or BlockKind.MathBlockLine or BlockKind.MathFence)
                {
                    blockIndentPx = 14;
                }
            }

            int blockLeft = baseLeft + blockIndentPx;
            int maxLineX = baseLeft + contentWidth;

            var segments = MarkdownParser.BuildRenderSegments(lineText, block, isActive, caretCol, _sourceMode);
            if (isActive && !string.IsNullOrEmpty(_imeCompositionText))
            {
                segments = InsertImeSegments(segments, block, caretCol);
            }

            if (segments.Count == 0)
            {
                int emptyHeight = block.Kind == BlockKind.CodeFence && !isActive && !_sourceMode
                    ? Math.Max(14, baseLineHeight / 2)
                    : lineTextHeight + 6;

                _visualLines.Add(new VisualLine
                {
                    LineIndex = lineIdx,
                    Y = y,
                    Height = emptyHeight,
                    BaselineY = 3 + lineBaseAscent,
                    ContentLeft = blockLeft,
                    BlockLeft = blockLeft,
                    IsFirstOfLogicalLine = true,
                    Block = block,
                    FirstSourceIndex = block.Kind == BlockKind.Heading && !_sourceMode ? block.ContentStart : 0,
                    LastSourceIndex = lineText.Length
                });
                y += emptyHeight + extraBottom;
                continue;
            }

            // Build wrapped visual lines from segments
            int currentX = blockLeft;
            int hangingIndent = blockLeft;
            bool isFirstVisual = true;

            var currentVLine = new VisualLine
            {
                LineIndex = lineIdx,
                Y = y,
                Height = lineTextHeight + 6,
                BaselineY = 3 + lineBaseAscent,
                ContentLeft = blockLeft,
                BlockLeft = blockLeft,
                IsFirstOfLogicalLine = true,
                Block = block,
                FirstSourceIndex = segments[0].SourceStart,
                LastSourceIndex = segments[0].SourceStart
            };

            foreach (var seg in segments)
            {
                Font segFont = GetFont(headingLevel, seg.Style);
                int segFontHeight = MeasureTextSize(measureGraphics, "あAg", segFont).Height;
                float segBaselineOffset = GetFontBaselineOffset(segFont, segFontHeight);
                bool isInlineCodePill = !_sourceMode && !seg.IsImeComposition && (seg.Style & InlineStyleFlags.Code) != 0 && block.Kind != BlockKind.CodeBlockLine;
                int extraPad = isInlineCodePill ? 8 : 0;

                if (seg.IsAtomic)
                {
                    if (seg.IsMath)
                    {
                        float mathSizePt = lineBaseFont.SizeInPoints * (seg.IsDisplayMath ? 1.12f : 1.04f);
                        var mathBox = LatexMathRenderer.Layout(measureGraphics, seg.MathLatex ?? seg.DisplayText, mathSizePt, seg.IsDisplayMath);
                        int padX = 4;
                        int padY = 3;
                        int w = (int)MathF.Ceiling(mathBox.Width) + padX * 2;
                        int h = (int)MathF.Ceiling(mathBox.Height) + padY * 2;

                        // Wrap to next visual line if inline math doesn't fit on current line
                        if (currentVLine.Runs.Count > 0 && currentX + w > maxLineX)
                        {
                            FinalizeVisualLine(currentVLine, lineTextHeight, lineBaseAscent, baseLeft, contentWidth, baseLineHeight);
                            _visualLines.Add(currentVLine);
                            y += currentVLine.Height;
                            isFirstVisual = false;
                            currentX = hangingIndent;
                            currentVLine = new VisualLine
                            {
                                LineIndex = lineIdx,
                                Y = y,
                                Height = lineTextHeight + 6,
                                BaselineY = 3 + lineBaseAscent,
                                ContentLeft = hangingIndent,
                                BlockLeft = blockLeft,
                                IsFirstOfLogicalLine = false,
                                Block = block,
                                FirstSourceIndex = seg.SourceStart,
                                LastSourceIndex = seg.SourceStart
                            };
                        }

                        var mathRun = new VisualRun
                        {
                            X = currentX,
                            Width = w,
                            Height = h,
                            BaselineOffset = mathBox.Ascent + padY,
                            SourceStart = seg.SourceStart,
                            SourceLength = seg.SourceLength,
                            Text = seg.DisplayText,
                            Style = seg.Style,
                            Font = lineBaseFont,
                            IsAtomic = true,
                            IsMath = true,
                            IsDisplayMath = seg.IsDisplayMath,
                            MathLayout = mathBox
                        };
                        currentVLine.Runs.Add(mathRun);
                        currentVLine.LastSourceIndex = seg.SourceEnd;
                        currentX += w;
                        continue;
                    }

                    int wAtomic = seg.IsCheckbox
                        ? Math.Max(24, baseLineHeight + 6)
                        : MeasureTextSize(measureGraphics, seg.DisplayText, segFont).Width + extraPad;

                    var run = new VisualRun
                    {
                        X = currentX,
                        Width = wAtomic,
                        Height = segFontHeight,
                        BaselineOffset = segBaselineOffset,
                        SourceStart = seg.SourceStart,
                        SourceLength = seg.SourceLength,
                        Text = seg.DisplayText,
                        Style = seg.Style,
                        Font = segFont,
                        IsAtomic = true,
                        IsCheckbox = seg.IsCheckbox,
                        IsChecked = seg.IsChecked,
                        LinkUrl = seg.LinkUrl
                    };
                    currentVLine.Runs.Add(run);
                    currentVLine.LastSourceIndex = seg.SourceEnd;

                    if (seg.IsCheckbox)
                    {
                        int boxSize = Math.Clamp((int)(baseLineHeight * 0.78f), 14, 20);
                        int boxY = y + (currentVLine.Height - boxSize) / 2;
                        currentVLine.CheckboxRect = new Rectangle(currentX + 2, boxY, boxSize, boxSize);
                    }

                    currentX += wAtomic;
                    if (isFirstVisual && block.Kind is BlockKind.BulletList or BlockKind.TaskList or BlockKind.OrderedList)
                    {
                        hangingIndent = currentX;
                    }
                    continue;
                }

                // Wrap non-atomic segment text across visual lines
                int offset = 0;
                while (offset < seg.DisplayText.Length)
                {
                    int remainingWidth = Math.Max(40, maxLineX - currentX);
                    int fitLen = FindFittingLength(measureGraphics, seg.DisplayText, offset, segFont, remainingWidth - extraPad);

                    if (fitLen == 0)
                    {
                        if (currentVLine.Runs.Count > 0)
                        {
                            // Wrap to next visual line
                            FinalizeVisualLine(currentVLine, lineTextHeight, lineBaseAscent, baseLeft, contentWidth, baseLineHeight);
                            _visualLines.Add(currentVLine);
                            y += currentVLine.Height;
                            isFirstVisual = false;
                            currentX = hangingIndent;
                            int nextSourceIdx = seg.IsImeComposition ? seg.SourceStart : seg.SourceStart + offset;
                            currentVLine = new VisualLine
                            {
                                LineIndex = lineIdx,
                                Y = y,
                                Height = lineTextHeight + 6,
                                BaselineY = 3 + lineBaseAscent,
                                ContentLeft = hangingIndent,
                                BlockLeft = blockLeft,
                                IsFirstOfLogicalLine = false,
                                Block = block,
                                FirstSourceIndex = nextSourceIdx,
                                LastSourceIndex = nextSourceIdx
                            };
                            continue;
                        }
                        else
                        {
                            fitLen = 1;
                        }
                    }

                    string chunk = seg.DisplayText.Substring(offset, fitLen);
                    int chunkWidth = MeasureTextSize(measureGraphics, chunk, segFont).Width + extraPad;

                    currentVLine.Runs.Add(new VisualRun
                    {
                        X = currentX,
                        Width = chunkWidth,
                        Height = segFontHeight,
                        BaselineOffset = segBaselineOffset,
                        SourceStart = seg.IsImeComposition ? seg.SourceStart : seg.SourceStart + offset,
                        SourceLength = seg.IsImeComposition ? 0 : fitLen,
                        Text = chunk,
                        Style = seg.Style,
                        Font = segFont,
                        LinkUrl = seg.LinkUrl,
                        IsImeComposition = seg.IsImeComposition,
                        ImeAttr = seg.ImeAttr,
                        ImeStart = seg.IsImeComposition ? seg.ImeStart + offset : 0
                    });

                    if (!seg.IsImeComposition)
                    {
                        currentVLine.LastSourceIndex = seg.SourceStart + offset + fitLen;
                    }
                    else
                    {
                        currentVLine.LastSourceIndex = Math.Max(currentVLine.LastSourceIndex, seg.SourceStart);
                    }
                    currentX += chunkWidth;
                    offset += fitLen;

                    if (offset < seg.DisplayText.Length)
                    {
                        FinalizeVisualLine(currentVLine, lineTextHeight, lineBaseAscent, baseLeft, contentWidth, baseLineHeight);
                        _visualLines.Add(currentVLine);
                        y += currentVLine.Height;
                        isFirstVisual = false;
                        currentX = hangingIndent;
                        int nextSourceIdx = seg.IsImeComposition ? seg.SourceStart : seg.SourceStart + offset;
                        currentVLine = new VisualLine
                        {
                            LineIndex = lineIdx,
                            Y = y,
                            Height = lineTextHeight + 6,
                            BaselineY = 3 + lineBaseAscent,
                            ContentLeft = hangingIndent,
                            BlockLeft = blockLeft,
                            IsFirstOfLogicalLine = false,
                            Block = block,
                            FirstSourceIndex = nextSourceIdx,
                            LastSourceIndex = nextSourceIdx
                        };
                    }
                }
            }

            FinalizeVisualLine(currentVLine, lineTextHeight, lineBaseAscent, baseLeft, contentWidth, baseLineHeight);
            _visualLines.Add(currentVLine);
            y += currentVLine.Height + extraBottom;
        }

        _totalDocumentHeight = y + BottomPadding;
        ClampScroll();
    }

    private List<RenderSegment> InsertImeSegments(List<RenderSegment> segments, BlockInfo block, int caretCol)
    {
        const InlineStyleFlags inheritableStyles =
            InlineStyleFlags.Bold |
            InlineStyleFlags.Italic |
            InlineStyleFlags.Strikethrough |
            InlineStyleFlags.Code |
            InlineStyleFlags.Highlight |
            InlineStyleFlags.Muted |
            InlineStyleFlags.CalloutTitle |
            InlineStyleFlags.Math;

        InlineStyleFlags fallbackStyle = block.Kind switch
        {
            BlockKind.CodeBlockLine => InlineStyleFlags.Code,
            BlockKind.MathBlockLine => InlineStyleFlags.Math,
            _ => InlineStyleFlags.None
        };

        var result = new List<RenderSegment>(segments.Count + 4);
        bool inserted = false;
        InlineStyleFlags lastStyle = fallbackStyle;

        foreach (var seg in segments)
        {
            if (!inserted)
            {
                if (!seg.IsAtomic && caretCol > seg.SourceStart && caretCol < seg.SourceEnd)
                {
                    int splitOffset = Math.Clamp(caretCol - seg.SourceStart, 0, seg.DisplayText.Length);
                    if (splitOffset > 0)
                    {
                        result.Add(new RenderSegment
                        {
                            SourceStart = seg.SourceStart,
                            SourceLength = splitOffset,
                            DisplayText = seg.DisplayText[..splitOffset],
                            Style = seg.Style,
                            LinkUrl = seg.LinkUrl
                        });
                    }

                    InlineStyleFlags imeStyle = seg.Style & inheritableStyles;
                    result.AddRange(BuildImeCompositionSegments(caretCol, imeStyle));

                    if (splitOffset < seg.DisplayText.Length)
                    {
                        result.Add(new RenderSegment
                        {
                            SourceStart = caretCol,
                            SourceLength = seg.SourceEnd - caretCol,
                            DisplayText = seg.DisplayText[splitOffset..],
                            Style = seg.Style,
                            LinkUrl = seg.LinkUrl
                        });
                    }

                    inserted = true;
                    continue;
                }

                if (caretCol <= seg.SourceStart)
                {
                    InlineStyleFlags imeStyle = lastStyle != InlineStyleFlags.None
                        ? lastStyle
                        : (seg.IsAtomic ? fallbackStyle : (seg.Style & inheritableStyles));
                    result.AddRange(BuildImeCompositionSegments(caretCol, imeStyle));
                    inserted = true;
                }
            }

            result.Add(seg);
            if (!seg.IsAtomic)
            {
                lastStyle = seg.Style & inheritableStyles;
            }
        }

        if (!inserted)
        {
            result.AddRange(BuildImeCompositionSegments(caretCol, lastStyle));
        }

        return result;
    }

    private List<RenderSegment> BuildImeCompositionSegments(int caretCol, InlineStyleFlags inheritedStyle)
    {
        var imeSegments = new List<RenderSegment>();
        if (string.IsNullOrEmpty(_imeCompositionText))
            return imeSegments;

        int len = _imeCompositionText.Length;
        int start = 0;
        while (start < len)
        {
            byte attr = start < _imeCompositionAttrs.Length ? _imeCompositionAttrs[start] : ImeHelper.ATTR_INPUT;
            int end = start + 1;
            while (end < len)
            {
                byte nextAttr = end < _imeCompositionAttrs.Length ? _imeCompositionAttrs[end] : ImeHelper.ATTR_INPUT;
                if (nextAttr != attr) break;
                end++;
            }

            imeSegments.Add(new RenderSegment
            {
                SourceStart = caretCol,
                SourceLength = 0,
                DisplayText = _imeCompositionText.Substring(start, end - start),
                Style = inheritedStyle,
                IsImeComposition = true,
                ImeAttr = attr,
                ImeStart = start
            });

            start = end;
        }

        return imeSegments;
    }

    private static float GetFontBaselineOffset(Font font, int measuredHeight)
    {
        var family = font.FontFamily;
        var style = family.IsStyleAvailable(font.Style) ? font.Style : FontStyle.Regular;
        int lineSpacing = family.GetLineSpacing(style);
        int cellAscent = family.GetCellAscent(style);
        if (lineSpacing <= 0) return measuredHeight * 0.80f;
        return measuredHeight * ((float)cellAscent / lineSpacing);
    }

    private void FinalizeVisualLine(VisualLine vl, int lineTextHeight, float lineBaseAscent, int baseLeft, int contentWidth, int baseLineHeight)
    {
        float maxAscent = lineBaseAscent;
        float maxDescent = Math.Max(0f, lineTextHeight - lineBaseAscent);

        foreach (var run in vl.Runs)
        {
            if (run.IsMath && run.MathLayout != null)
            {
                maxAscent = Math.Max(maxAscent, run.MathLayout.Ascent + 3f);
                maxDescent = Math.Max(maxDescent, run.MathLayout.Descent + 3f);
            }
            else
            {
                maxAscent = Math.Max(maxAscent, run.BaselineOffset);
                maxDescent = Math.Max(maxDescent, Math.Max(0f, run.Height - run.BaselineOffset));
            }
        }

        vl.BaselineY = maxAscent + 3f;
        vl.Height = Math.Max(lineTextHeight + 6, (int)MathF.Ceiling(maxAscent + maxDescent) + 6);

        // Re-center checkbox vertically if line height grew due to inline math
        if (!vl.CheckboxRect.IsEmpty)
        {
            int boxSize = Math.Clamp((int)(baseLineHeight * 0.78f), 14, 20);
            int boxY = vl.Y + (int)MathF.Round(vl.BaselineY - lineBaseAscent + (lineTextHeight - boxSize) * 0.5f);
            vl.CheckboxRect = new Rectangle(vl.CheckboxRect.X, boxY, boxSize, boxSize);
        }

        // Center standalone single-line $$...$$ display math
        if (!_sourceMode &&
            vl.Block.Kind == BlockKind.Normal &&
            vl.IsFirstOfLogicalLine &&
            vl.Runs.Count == 1 &&
            vl.Runs[0].IsMath &&
            vl.Runs[0].IsDisplayMath &&
            vl.FirstSourceIndex == 0 &&
            vl.LastSourceIndex == Document.Lines[vl.LineIndex].Length)
        {
            vl.Runs[0].X = baseLeft + Math.Max(0, (contentWidth - vl.Runs[0].Width) / 2);
        }
    }

    private TableLayout BuildTableLayout(
        Graphics measureGraphics,
        IReadOnlyList<string> lines,
        BlockInfo headerBlock,
        int baseLeft,
        int contentWidth,
        int baseLineHeight)
    {
        const int cellPadX = 14;
        const int cellPadY = 7;
        const int minNaturalColWidth = 60;

        int tableStart = headerBlock.TableStartLine;
        int tableEnd = headerBlock.TableEndLine;
        TableAlignment[] alignments = headerBlock.TableAlignments ?? [TableAlignment.Left];
        int colCount = Math.Max(1, alignments.Length);

        // Collect logical rows: header + body rows (skip delimiter row at tableStart + 1)
        var rawRows = new List<(int LineIndex, bool IsHeader, TableCellSpan[] Cells, List<RenderSegment>[] Segments)>();
        for (int lineIdx = tableStart; lineIdx <= tableEnd; lineIdx++)
        {
            if (lineIdx == tableStart + 1) continue; // delimiter row
            bool isHeader = lineIdx == tableStart;
            string rawLine = lines[lineIdx];

            MarkdownParser.TrySplitTableRow(rawLine, out var parsed);
            var cells = new TableCellSpan[colCount];
            var segs = new List<RenderSegment>[colCount];
            for (int c = 0; c < colCount; c++)
            {
                cells[c] = c < parsed.Count
                    ? parsed[c]
                    : new TableCellSpan(string.Empty, rawLine.Length, rawLine.Length);
                segs[c] = MarkdownParser.BuildTableCellSegments(cells[c].Text, isHeader);
            }
            rawRows.Add((lineIdx, isHeader, cells, segs));
        }

        // Measure natural column widths
        int[] naturalWidths = new int[colCount];
        for (int c = 0; c < colCount; c++)
            naturalWidths[c] = minNaturalColWidth;

        Font baseFont = GetFont(0, InlineStyleFlags.None);
        foreach (var (_, _, _, segs) in rawRows)
        {
            for (int c = 0; c < colCount; c++)
            {
                int cellW = 0;
                foreach (var seg in segs[c])
                {
                    if (seg.IsAtomic && seg.IsMath)
                    {
                        float mathSizePt = baseFont.SizeInPoints * (seg.IsDisplayMath ? 1.12f : 1.04f);
                        var mathBox = LatexMathRenderer.Layout(measureGraphics, seg.MathLatex ?? seg.DisplayText, mathSizePt, seg.IsDisplayMath);
                        cellW += (int)MathF.Ceiling(mathBox.Width) + 8;
                    }
                    else
                    {
                        Font segFont = GetFont(0, seg.Style);
                        bool isCodePill = (seg.Style & InlineStyleFlags.Code) != 0;
                        cellW += MeasureTextSize(measureGraphics, seg.DisplayText, segFont).Width + (isCodePill ? 8 : 0);
                    }
                }
                naturalWidths[c] = Math.Max(naturalWidths[c], cellW + cellPadX * 2);
            }
        }

        // Fit columns into contentWidth
        int[] colWidths = new int[colCount];
        int totalNatural = 0;
        for (int c = 0; c < colCount; c++) totalNatural += naturalWidths[c];

        if (totalNatural <= contentWidth)
        {
            Array.Copy(naturalWidths, colWidths, colCount);
        }
        else
        {
            int minFitWidth = Math.Min(48, Math.Max(24, contentWidth / colCount));
            int assigned = 0;
            for (int c = 0; c < colCount; c++)
            {
                colWidths[c] = Math.Max(minFitWidth, (int)Math.Floor((double)naturalWidths[c] / totalNatural * contentWidth));
                assigned += colWidths[c];
            }

            // Adjust rounding / minimum-width overflow so total equals contentWidth
            int diff = contentWidth - assigned;
            if (diff > 0)
            {
                for (int c = 0; c < colCount && diff > 0; c++)
                {
                    colWidths[c]++;
                    diff--;
                }
            }
            else if (diff < 0)
            {
                int excess = -diff;
                while (excess > 0)
                {
                    int widest = -1;
                    for (int c = 0; c < colCount; c++)
                    {
                        if (colWidths[c] > minFitWidth && (widest < 0 || colWidths[c] > colWidths[widest]))
                            widest = c;
                    }
                    if (widest < 0) break;
                    colWidths[widest]--;
                    excess--;
                }
            }
        }

        int[] colOffsets = new int[colCount];
        int tableWidth = 0;
        for (int c = 0; c < colCount; c++)
        {
            colOffsets[c] = tableWidth;
            tableWidth += colWidths[c];
        }

        float baseAscent = GetFontBaselineOffset(baseFont, baseLineHeight);
        int currentY = 0;
        var tableRows = new List<TableRowLayout>(rawRows.Count);

        foreach (var (lineIdx, isHeader, cells, segs) in rawRows)
        {
            var cellLayouts = new List<TableCellLayout>(colCount);
            int maxCellContentHeight = baseLineHeight;

            for (int c = 0; c < colCount; c++)
            {
                int innerWidth = Math.Max(16, colWidths[c] - cellPadX * 2);
                var cellLines = LayoutTableCellLines(measureGraphics, segs[c], innerWidth, baseFont, baseLineHeight, baseAscent, cellPadY);

                int cellContentHeight = 0;
                foreach (var cl in cellLines)
                    cellContentHeight += cl.Height;
                if (cellContentHeight > maxCellContentHeight)
                    maxCellContentHeight = cellContentHeight;

                // Align each wrapped line horizontally within the cell
                int cellLeft = baseLeft + colOffsets[c];
                TableAlignment align = c < alignments.Length ? alignments[c] : TableAlignment.Left;
                foreach (var cl in cellLines)
                {
                    int alignOffset = align switch
                    {
                        TableAlignment.Center => cellLeft + cellPadX + Math.Max(0, (innerWidth - cl.ContentWidth) / 2),
                        TableAlignment.Right => cellLeft + cellPadX + Math.Max(0, innerWidth - cl.ContentWidth),
                        _ => cellLeft + cellPadX
                    };
                    foreach (var run in cl.Runs)
                    {
                        run.X += alignOffset;
                    }
                }

                var cellLayout = new TableCellLayout
                {
                    ColumnIndex = c,
                    SourceStart = cells[c].SourceStart,
                    SourceEnd = cells[c].SourceEnd
                };
                cellLayout.Lines.AddRange(cellLines);
                cellLayouts.Add(cellLayout);
            }

            int rowHeight = Math.Max(baseLineHeight + cellPadY * 2, maxCellContentHeight + cellPadY * 2);
            var rowLayout = new TableRowLayout
            {
                LineIndex = lineIdx,
                IsHeader = isHeader,
                YOffset = currentY,
                Height = rowHeight
            };
            rowLayout.Cells.AddRange(cellLayouts);
            tableRows.Add(rowLayout);
            currentY += rowHeight;
        }

        var layout = new TableLayout
        {
            TableX = baseLeft,
            TableWidth = tableWidth,
            TableHeight = currentY,
            ColumnCount = colCount,
            ColumnWidths = colWidths,
            ColumnOffsets = colOffsets,
            Alignments = alignments
        };
        layout.Rows.AddRange(tableRows);
        return layout;
    }

    private List<TableCellLineLayout> LayoutTableCellLines(
        Graphics measureGraphics,
        List<RenderSegment> segments,
        int maxWidth,
        Font baseFont,
        int baseLineHeight,
        float baseAscent,
        int startYOffset)
    {
        var result = new List<TableCellLineLayout>();
        if (segments.Count == 0)
            return result;

        var currentRuns = new List<VisualRun>();
        int currentX = 0;
        int currentY = startYOffset;

        void FlushLine()
        {
            var line = FinalizeTableCellLine(currentRuns, currentX, currentY, baseLineHeight, baseAscent);
            result.Add(line);
            currentY += line.Height;
            currentRuns = [];
            currentX = 0;
        }

        foreach (var seg in segments)
        {
            if (seg.IsAtomic && seg.IsMath)
            {
                float mathSizePt = baseFont.SizeInPoints * (seg.IsDisplayMath ? 1.12f : 1.04f);
                var mathBox = LatexMathRenderer.Layout(measureGraphics, seg.MathLatex ?? seg.DisplayText, mathSizePt, seg.IsDisplayMath);
                int padX = 4;
                int padY = 2;
                int w = (int)MathF.Ceiling(mathBox.Width) + padX * 2;
                int h = (int)MathF.Ceiling(mathBox.Height) + padY * 2;

                if (currentRuns.Count > 0 && currentX + w > maxWidth)
                {
                    FlushLine();
                }

                currentRuns.Add(new VisualRun
                {
                    X = currentX,
                    Width = w,
                    Height = h,
                    BaselineOffset = mathBox.Ascent + padY,
                    SourceStart = seg.SourceStart,
                    SourceLength = seg.SourceLength,
                    Text = seg.DisplayText,
                    Style = seg.Style,
                    Font = baseFont,
                    IsAtomic = true,
                    IsMath = true,
                    IsDisplayMath = seg.IsDisplayMath,
                    MathLayout = mathBox
                });
                currentX += w;
                continue;
            }

            Font segFont = GetFont(0, seg.Style);
            int segFontHeight = MeasureTextSize(measureGraphics, "あAg", segFont).Height;
            float segBaselineOffset = GetFontBaselineOffset(segFont, segFontHeight);
            bool isInlineCodePill = (seg.Style & InlineStyleFlags.Code) != 0;
            int extraPad = isInlineCodePill ? 8 : 0;

            int offset = 0;
            while (offset < seg.DisplayText.Length)
            {
                int remainingWidth = Math.Max(16, maxWidth - currentX);
                int fitLen = FindFittingLength(measureGraphics, seg.DisplayText, offset, segFont, remainingWidth - extraPad);
                if (fitLen == 0)
                {
                    if (currentRuns.Count > 0)
                    {
                        FlushLine();
                        continue;
                    }
                    fitLen = 1;
                }

                string chunk = seg.DisplayText.Substring(offset, fitLen);
                int chunkWidth = MeasureTextSize(measureGraphics, chunk, segFont).Width + extraPad;

                currentRuns.Add(new VisualRun
                {
                    X = currentX,
                    Width = chunkWidth,
                    Height = segFontHeight,
                    BaselineOffset = segBaselineOffset,
                    SourceStart = seg.SourceStart + offset,
                    SourceLength = fitLen,
                    Text = chunk,
                    Style = seg.Style,
                    Font = segFont,
                    LinkUrl = seg.LinkUrl
                });

                currentX += chunkWidth;
                offset += fitLen;

                if (offset < seg.DisplayText.Length)
                {
                    FlushLine();
                }
            }
        }

        if (currentRuns.Count > 0)
        {
            FlushLine();
        }

        return result;
    }

    private static TableCellLineLayout FinalizeTableCellLine(
        List<VisualRun> runs,
        int contentWidth,
        int yOffset,
        int baseLineHeight,
        float baseAscent)
    {
        float maxAscent = baseAscent;
        float maxDescent = Math.Max(0f, baseLineHeight - baseAscent);

        foreach (var run in runs)
        {
            if (run.IsMath && run.MathLayout != null)
            {
                maxAscent = Math.Max(maxAscent, run.MathLayout.Ascent + 2f);
                maxDescent = Math.Max(maxDescent, run.MathLayout.Descent + 2f);
            }
            else
            {
                maxAscent = Math.Max(maxAscent, run.BaselineOffset);
                maxDescent = Math.Max(maxDescent, Math.Max(0f, run.Height - run.BaselineOffset));
            }
        }

        int lineHeight = Math.Max(baseLineHeight + 2, (int)MathF.Ceiling(maxAscent + maxDescent) + 2);
        var line = new TableCellLineLayout
        {
            YOffset = yOffset,
            Height = lineHeight,
            BaselineY = maxAscent + 1f,
            ContentWidth = contentWidth
        };
        line.Runs.AddRange(runs);
        return line;
    }

    private void DrawRenderedTable(Graphics g, VisualLine vl, int drawY)
    {
        var table = vl.Table;
        if (table == null || table.Rows.Count == 0 || table.TableWidth <= 0 || table.TableHeight <= 0)
            return;

        var tableRect = new Rectangle(table.TableX, drawY, table.TableWidth, table.TableHeight);
        using var clipPath = CreateRoundedRect(tableRect, 6);
        var state = g.Save();
        g.SetClip(clipPath, CombineMode.Intersect);

        // Row backgrounds (header + subtle zebra striping)
        for (int r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            if (row.IsHeader)
            {
                using var headerBg = new SolidBrush(_theme.TableHeaderBackground);
                g.FillRectangle(headerBg, table.TableX, drawY + row.YOffset, table.TableWidth, row.Height);
            }
            else if (r % 2 == 0)
            {
                using var altBg = new SolidBrush(_theme.TableRowAltBackground);
                g.FillRectangle(altBg, table.TableX, drawY + row.YOffset, table.TableWidth, row.Height);
            }
        }

        // Crisp 1px inner grid lines
        var prevSmooth = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        using (var borderPen = new Pen(_theme.TableBorder, 1f))
        {
            for (int r = 1; r < table.Rows.Count; r++)
            {
                int lineY = drawY + table.Rows[r].YOffset;
                g.DrawLine(borderPen, table.TableX, lineY, table.TableX + table.TableWidth, lineY);
            }
            for (int c = 1; c < table.ColumnCount; c++)
            {
                int lineX = table.TableX + table.ColumnOffsets[c];
                g.DrawLine(borderPen, lineX, drawY, lineX, drawY + table.TableHeight);
            }
        }
        g.SmoothingMode = prevSmooth;

        // Cell text and inline runs
        foreach (var row in table.Rows)
        {
            foreach (var cell in row.Cells)
            {
                foreach (var cellLine in cell.Lines)
                {
                    int lineDrawY = drawY + row.YOffset + cellLine.YOffset;
                    foreach (var run in cellLine.Runs)
                    {
                        DrawRunAtBaseline(g, vl, run, lineDrawY, cellLine.BaselineY, cellLine.Height);
                    }
                }
            }
        }

        g.Restore(state);

        // Outer rounded border
        var borderRect = new Rectangle(tableRect.X, tableRect.Y, Math.Max(1, tableRect.Width - 1), Math.Max(1, tableRect.Height - 1));
        using var outerPath = CreateRoundedRect(borderRect, 6);
        using var outerPen = new Pen(_theme.TableBorder, 1f);
        g.DrawPath(outerPen, outerPath);
    }

    private static Size MeasureTextSize(Graphics g, string text, Font font)
    {
        if (string.IsNullOrEmpty(text))
            return new Size(0, TextRenderer.MeasureText(g, "A", font, Size.Empty, MeasureFlags).Height);
        return TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), MeasureFlags);
    }

    private static int FindFittingLength(Graphics g, string text, int start, Font font, int maxWidth)
    {
        int remaining = text.Length - start;
        if (remaining <= 0 || maxWidth <= 0) return 0;

        string full = text.Substring(start, remaining);
        if (MeasureTextSize(g, full, font).Width <= maxWidth)
            return remaining;

        int lo = 0;
        int hi = remaining;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            int w = MeasureTextSize(g, text.Substring(start, mid), font).Width;
            if (w <= maxWidth)
                lo = mid;
            else
                hi = mid - 1;
        }

        if (lo == 0) return 0;

        // Prefer breaking on whitespace for ASCII words
        if (lo < remaining && text[start + lo] != ' ' && IsAsciiWordChar(text[start + lo]))
        {
            int back = lo;
            while (back > 0 && IsAsciiWordChar(text[start + back - 1]))
                back--;
            if (back > 0)
                return back;
        }

        return lo;
    }

    private static bool IsAsciiWordChar(char c) =>
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';

    private void ClampScroll()
    {
        int maxScroll = Math.Max(0, _totalDocumentHeight - ClientSize.Height);
        _scrollY = Math.Clamp(_scrollY, 0, maxScroll);
    }

    private void EnsureCaretVisible()
    {
        EnsureLayout();
        var (caretRect, _) = GetCaretVisualInfo();
        int top = caretRect.Top - 24;
        int bottom = caretRect.Bottom + 32;

        if (top < _scrollY)
        {
            _scrollY = Math.Max(0, top);
        }
        else if (bottom > _scrollY + ClientSize.Height)
        {
            _scrollY = Math.Max(0, bottom - ClientSize.Height);
        }
        ClampScroll();
        Invalidate();
    }

    private (Rectangle CaretRect, Font CaretFont) GetCaretVisualInfo()
    {
        EnsureLayout();
        TextPosition caret = Document.Caret;

        if (_isImeComposing && !string.IsNullOrEmpty(_imeCompositionText))
        {
            var imeCaret = TryGetImeCaretVisualInfo(caret.Line);
            if (imeCaret.HasValue)
                return imeCaret.Value;
        }

        VisualLine? targetLine = null;
        for (int i = 0; i < _visualLines.Count; i++)
        {
            var vl = _visualLines[i];
            if (vl.LineIndex != caret.Line) continue;
            targetLine = vl;

            bool isLastVisualOfLogical = (i + 1 >= _visualLines.Count) || (_visualLines[i + 1].LineIndex != caret.Line);
            if (caret.Column <= vl.LastSourceIndex || isLastVisualOfLogical)
                break;
        }

        if (targetLine == null)
        {
            var defaultFont = GetFont(0, InlineStyleFlags.None);
            return (new Rectangle(HorizontalPadding, TopPadding, 2, 20), defaultFont);
        }

        int headingLevel = (!_sourceMode && targetLine.Block.Kind == BlockKind.Heading) ? targetLine.Block.HeadingLevel : 0;
        Font fallbackFont = GetFont(headingLevel, targetLine.Block.Kind == BlockKind.CodeBlockLine ? InlineStyleFlags.Code : InlineStyleFlags.None);

        int x = targetLine.ContentLeft;
        Font caretFont = fallbackFont;

        using var g = CreateGraphics();

        foreach (var run in targetLine.Runs)
        {
            if (caret.Column < run.SourceStart)
            {
                break;
            }
            if (caret.Column >= run.SourceEnd)
            {
                x = run.X + run.Width;
                caretFont = run.Font;
                continue;
            }

            caretFont = run.Font;
            if (run.IsAtomic)
            {
                x = run.X + run.Width;
            }
            else
            {
                int localOffset = Math.Clamp(caret.Column - run.SourceStart, 0, run.Text.Length);
                int padLeft = (!_sourceMode && (run.Style & InlineStyleFlags.Code) != 0 && targetLine.Block.Kind != BlockKind.CodeBlockLine) ? 4 : 0;
                int subW = localOffset > 0 ? MeasureTextSize(g, run.Text[..localOffset], run.Font).Width : 0;
                x = run.X + padLeft + subW;
            }
            break;
        }

        int caretLineHeight = MeasureTextSize(g, "あAg", caretFont).Height;
        int caretHeight = Math.Max(16, Math.Min(targetLine.Height - 4, caretLineHeight + 2));
        float caretBaselineOffset = GetFontBaselineOffset(caretFont, caretLineHeight);
        int caretTop = targetLine.Y + Math.Clamp((int)MathF.Round(targetLine.BaselineY - caretBaselineOffset) - 1, 2, Math.Max(2, targetLine.Height - caretHeight));
        return (new Rectangle(x, caretTop, 2, caretHeight), caretFont);
    }

    private (Rectangle CaretRect, Font CaretFont)? TryGetImeCaretVisualInfo(int lineIndex)
    {
        int clampedPos = Math.Clamp(_imeCursorPos, 0, _imeCompositionText.Length);
        using var g = CreateGraphics();

        VisualLine? fallbackLine = null;
        VisualRun? fallbackRun = null;

        foreach (var vl in _visualLines)
        {
            if (vl.LineIndex != lineIndex) continue;
            foreach (var run in vl.Runs)
            {
                if (!run.IsImeComposition) continue;

                fallbackLine = vl;
                fallbackRun = run;

                int runEnd = run.ImeStart + run.Text.Length;
                bool match = clampedPos == 0
                    ? run.ImeStart == 0
                    : (clampedPos > run.ImeStart && clampedPos <= runEnd);

                if (match)
                {
                    int localOffset = Math.Clamp(clampedPos - run.ImeStart, 0, run.Text.Length);
                    int subW = localOffset > 0 ? MeasureTextSize(g, run.Text[..localOffset], run.Font).Width : 0;
                    int x = run.X + subW;
                    return BuildCaretRectForRun(g, vl, run.Font, x);
                }
            }
        }

        if (fallbackLine != null && fallbackRun != null)
        {
            return BuildCaretRectForRun(g, fallbackLine, fallbackRun.Font, fallbackRun.X + fallbackRun.Width);
        }

        return null;
    }

    private (Rectangle CaretRect, Font CaretFont) GetImeAnchorVisualInfo()
    {
        EnsureLayout();
        if (_isImeComposing && !string.IsNullOrEmpty(_imeCompositionText))
        {
            int lineIndex = Document.Caret.Line;
            VisualLine? targetLine = null;
            VisualRun? targetRun = null;
            VisualLine? firstLine = null;
            VisualRun? firstRun = null;

            foreach (var vl in _visualLines)
            {
                if (vl.LineIndex != lineIndex) continue;
                foreach (var run in vl.Runs)
                {
                    if (!run.IsImeComposition) continue;

                    if (firstRun == null)
                    {
                        firstLine = vl;
                        firstRun = run;
                    }

                    if (run.ImeAttr is ImeHelper.ATTR_TARGET_CONVERTED or ImeHelper.ATTR_TARGET_NOTCONVERTED)
                    {
                        targetLine = vl;
                        targetRun = run;
                        break;
                    }
                }
                if (targetRun != null) break;
            }

            var chosenLine = targetLine ?? firstLine;
            var chosenRun = targetRun ?? firstRun;
            if (chosenLine != null && chosenRun != null)
            {
                using var g = CreateGraphics();
                return BuildCaretRectForRun(g, chosenLine, chosenRun.Font, chosenRun.X);
            }
        }

        return GetCaretVisualInfo();
    }

    private static (Rectangle CaretRect, Font CaretFont) BuildCaretRectForRun(Graphics g, VisualLine targetLine, Font caretFont, int x)
    {
        int caretLineHeight = MeasureTextSize(g, "あAg", caretFont).Height;
        int caretHeight = Math.Max(16, Math.Min(targetLine.Height - 4, caretLineHeight + 2));
        float caretBaselineOffset = GetFontBaselineOffset(caretFont, caretLineHeight);
        int caretTop = targetLine.Y + Math.Clamp((int)MathF.Round(targetLine.BaselineY - caretBaselineOffset) - 1, 2, Math.Max(2, targetLine.Height - caretHeight));
        return (new Rectangle(x, caretTop, 2, caretHeight), caretFont);
    }

    private TextPosition HitTest(Point clientPoint)
    {
        EnsureLayout();
        if (_visualLines.Count == 0) return new TextPosition(0, 0);

        int docY = clientPoint.Y + _scrollY;
        VisualLine? target = _visualLines[0];

        foreach (var vl in _visualLines)
        {
            if (docY >= vl.Y)
                target = vl;
            else
                break;
        }

        return HitTestVisualLine(target, clientPoint.X, docY);
    }

    private TextPosition HitTestVisualLine(VisualLine vl, int x, int? docY = null, int verticalDirection = 0)
    {
        if (vl.IsRenderedMathBlock)
        {
            int targetLine = Math.Min(vl.LineIndex + 1, Math.Max(vl.LineIndex, vl.MathBlockEndLine));
            return new TextPosition(targetLine, 0);
        }

        if (vl.IsRenderedTable && vl.Table != null && vl.Table.Rows.Count > 0)
        {
            var table = vl.Table;
            TableRowLayout targetRow;
            if (docY.HasValue)
            {
                int relY = docY.Value - vl.Y;
                targetRow = table.Rows[0];
                foreach (var row in table.Rows)
                {
                    if (relY >= row.YOffset)
                        targetRow = row;
                    else
                        break;
                }
            }
            else if (verticalDirection < 0)
            {
                targetRow = table.Rows[^1];
            }
            else
            {
                targetRow = table.Rows[0];
            }

            int colIdx = 0;
            for (int c = 0; c < table.ColumnCount; c++)
            {
                int colLeft = table.TableX + table.ColumnOffsets[c];
                if (x >= colLeft)
                    colIdx = c;
                else
                    break;
            }

            colIdx = Math.Clamp(colIdx, 0, targetRow.Cells.Count - 1);
            var cell = targetRow.Cells[colIdx];
            return new TextPosition(targetRow.LineIndex, cell.SourceStart);
        }

        if (vl.Runs.Count == 0)
            return new TextPosition(vl.LineIndex, vl.LastSourceIndex);

        using var g = CreateGraphics();

        foreach (var run in vl.Runs)
        {
            if (x < run.X)
                return new TextPosition(vl.LineIndex, run.SourceStart);

            if (x <= run.X + run.Width)
            {
                if (run.IsAtomic)
                {
                    if (run.IsMath)
                    {
                        int relXMath = x - run.X;
                        int markerLen = run.IsDisplayMath ? 2 : 1;
                        if (relXMath < Math.Max(4, run.Width * 0.12))
                            return new TextPosition(vl.LineIndex, run.SourceStart);
                        if (relXMath > run.Width - Math.Max(4, run.Width * 0.12))
                            return new TextPosition(vl.LineIndex, run.SourceEnd);
                        int innerPos = relXMath < run.Width / 2
                            ? run.SourceStart + markerLen
                            : Math.Max(run.SourceStart + markerLen, run.SourceEnd - markerLen);
                        return new TextPosition(vl.LineIndex, innerPos);
                    }
                    return new TextPosition(vl.LineIndex, run.SourceEnd);
                }

                int padLeft = (!_sourceMode && (run.Style & InlineStyleFlags.Code) != 0 && vl.Block.Kind != BlockKind.CodeBlockLine) ? 4 : 0;
                int relX = Math.Max(0, x - (run.X + padLeft));

                int bestIdx = 0;
                int prevW = 0;
                for (int i = 1; i <= run.Text.Length; i++)
                {
                    int w = MeasureTextSize(g, run.Text[..i], run.Font).Width;
                    if (relX < (prevW + w) / 2)
                    {
                        bestIdx = i - 1;
                        return new TextPosition(vl.LineIndex, run.SourceStart + bestIdx);
                    }
                    prevW = w;
                    bestIdx = i;
                }
                return new TextPosition(vl.LineIndex, run.SourceStart + bestIdx);
            }
        }

        return new TextPosition(vl.LineIndex, vl.LastSourceIndex);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        EnsureLayout();
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(_theme.EditorBackground);

        var (baseLeft, contentWidth) = GetContentColumnBounds();
        int viewTop = _scrollY;
        int viewBottom = _scrollY + ClientSize.Height;

        var (selStart, selEnd) = Document.GetNormalizedSelection();
        bool hasSelection = Document.HasSelection;

        foreach (var vl in _visualLines)
        {
            if (vl.Y + vl.Height < viewTop - 20) continue;
            if (vl.Y > viewBottom + 20) break;

            int drawY = vl.Y - _scrollY;
            bool isActiveLine = vl.LineIndex == Document.Caret.Line;

            // Active line subtle background
            if (isActiveLine && !_isSelectingWithMouse && !hasSelection)
            {
                using var activeBrush = new SolidBrush(_theme.ActiveLineBackground);
                g.FillRectangle(activeBrush, baseLeft - 12, drawY, contentWidth + 24, vl.Height);
            }

            // Block decorations
            if (!_sourceMode)
            {
                if (vl.IsRenderedTable && vl.Table != null)
                {
                    DrawRenderedTable(g, vl, drawY);
                    continue;
                }
                DrawBlockDecorations(g, vl, baseLeft, contentWidth, drawY, isActiveLine);
            }

            // Selection background for this visual line
            if (hasSelection && vl.LineIndex >= selStart.Line && vl.LineIndex <= selEnd.Line)
            {
                DrawLineSelection(g, vl, drawY, selStart, selEnd);
            }

            // Draw runs
            foreach (var run in vl.Runs)
            {
                DrawVisualRun(g, vl, run, drawY);
            }
        }

        // Draw Caret
        if (Focused && _caretVisible)
        {
            var (caretRect, _) = GetCaretVisualInfo();
            int caretDrawY = caretRect.Y - _scrollY;
            if (caretDrawY + caretRect.Height >= 0 && caretDrawY <= ClientSize.Height)
            {
                using var caretBrush = new SolidBrush(_theme.CaretColor);
                g.FillRectangle(caretBrush, caretRect.X, caretDrawY, 2, caretRect.Height);
            }
        }

        // Draw minimal scrollbar
        DrawScrollbar(g);
    }

    private void DrawBlockDecorations(Graphics g, VisualLine vl, int baseLeft, int contentWidth, int drawY, bool isActiveLine)
    {
        if (vl.Block.Kind == BlockKind.Blockquote)
        {
            if (vl.Block.CalloutKind != CalloutKind.None)
            {
                var palette = _theme.GetCalloutPalette(vl.Block.CalloutKind);
                using var bgBrush = new SolidBrush(palette.Background);
                g.FillRectangle(bgBrush, baseLeft, drawY, contentWidth, vl.Height + 4);

                using var barBrush = new SolidBrush(palette.Bar);
                g.FillRectangle(barBrush, baseLeft, drawY, 4, vl.Height + 4);
            }
            else
            {
                using var bgBrush = new SolidBrush(_theme.BlockquoteBackground);
                g.FillRectangle(bgBrush, baseLeft, drawY, contentWidth, vl.Height + 4);

                using var barBrush = new SolidBrush(_theme.BlockquoteBar);
                for (int d = 0; d < vl.Block.QuoteDepth; d++)
                {
                    g.FillRectangle(barBrush, baseLeft + d * 16, drawY, 3, vl.Height + 4);
                }
            }
        }
        else if (vl.Block.Kind is BlockKind.CodeBlockLine or BlockKind.CodeFence)
        {
            using var codeBg = new SolidBrush(_theme.CodeBlockBackground);
            g.FillRectangle(codeBg, baseLeft, drawY, contentWidth, vl.Height + 4);

            using var borderBrush = new SolidBrush(_theme.CodeBlockBorder);
            g.FillRectangle(borderBrush, baseLeft, drawY, 3, vl.Height + 4);

            if (vl.Block.Kind == BlockKind.CodeFence && vl.Block.IsCodeFenceOpen && !isActiveLine && !string.IsNullOrEmpty(vl.Block.CodeLanguage))
            {
                Font tagFont = GetFont(0, InlineStyleFlags.Code);
                Size tagSize = MeasureTextSize(g, vl.Block.CodeLanguage, tagFont);
                TextRenderer.DrawText(
                    g,
                    vl.Block.CodeLanguage,
                    tagFont,
                    new Point(baseLeft + contentWidth - tagSize.Width - 10, drawY + 2),
                    _theme.TextMuted,
                    MeasureFlags);
            }
        }
        else if (vl.Block.Kind is BlockKind.MathBlockLine or BlockKind.MathFence || vl.IsRenderedMathBlock)
        {
            using var mathBg = new SolidBrush(_theme.MathBlockBackground);
            g.FillRectangle(mathBg, baseLeft, drawY, contentWidth, vl.Height + (vl.IsRenderedMathBlock ? 0 : 4));

            if (!vl.IsRenderedMathBlock)
            {
                using var borderBrush = new SolidBrush(_theme.Accent);
                g.FillRectangle(borderBrush, baseLeft, drawY, 3, vl.Height + 4);
            }
        }
        else if (vl.Block.Kind == BlockKind.HorizontalRule && !isActiveLine)
        {
            int midY = drawY + vl.Height / 2;
            using var hrPen = new Pen(_theme.HorizontalRule, 1.5f);
            g.DrawLine(hrPen, baseLeft, midY, baseLeft + contentWidth, midY);
        }
        else if (vl.Block.Kind == BlockKind.Heading && vl.Block.HeadingLevel <= 2)
        {
            bool isLastOfLogical = true;
            int idx = _visualLines.IndexOf(vl);
            if (idx >= 0 && idx + 1 < _visualLines.Count && _visualLines[idx + 1].LineIndex == vl.LineIndex)
                isLastOfLogical = false;

            if (isLastOfLogical)
            {
                using var rulePen = new Pen(_theme.HeadingRuleColor, 1f);
                g.DrawLine(rulePen, baseLeft, drawY + vl.Height + 2, baseLeft + contentWidth, drawY + vl.Height + 2);
            }
        }
    }

    private void DrawLineSelection(Graphics g, VisualLine vl, int drawY, TextPosition selStart, TextPosition selEnd)
    {
        int lineSelStart = vl.LineIndex == selStart.Line ? selStart.Column : 0;
        int lineSelEnd = vl.LineIndex == selEnd.Line ? selEnd.Column : Document.Lines[vl.LineIndex].Length + 1;

        if (vl.Runs.Count == 0)
        {
            if (vl.LineIndex < selEnd.Line)
            {
                using var selBrush = new SolidBrush(_theme.SelectionBackground);
                g.FillRectangle(selBrush, vl.ContentLeft, drawY, 10, vl.Height);
            }
            return;
        }

        int? rxStart = null;
        int rxEnd = vl.ContentLeft;

        foreach (var run in vl.Runs)
        {
            int overlapStart = Math.Max(lineSelStart, run.SourceStart);
            int overlapEnd = Math.Min(lineSelEnd, run.SourceEnd);
            if (overlapStart >= overlapEnd) continue;

            int x1, x2;
            if (run.IsAtomic)
            {
                x1 = run.X;
                x2 = run.X + run.Width;
            }
            else
            {
                int padLeft = (!_sourceMode && (run.Style & InlineStyleFlags.Code) != 0 && vl.Block.Kind != BlockKind.CodeBlockLine) ? 4 : 0;
                int s1 = overlapStart - run.SourceStart;
                int s2 = overlapEnd - run.SourceStart;
                x1 = run.X + padLeft + (s1 > 0 ? MeasureTextSize(g, run.Text[..s1], run.Font).Width : 0);
                x2 = run.X + padLeft + (s2 > 0 ? MeasureTextSize(g, run.Text[..s2], run.Font).Width : 0);
            }

            rxStart ??= x1;
            rxEnd = Math.Max(rxEnd, x2);
        }

        if (rxStart.HasValue && rxEnd > rxStart.Value)
        {
            using var selBrush = new SolidBrush(_theme.SelectionBackground);
            g.FillRectangle(selBrush, rxStart.Value, drawY, rxEnd - rxStart.Value, vl.Height);
        }
    }

    private void DrawVisualRun(Graphics g, VisualLine vl, VisualRun run, int drawY)
    {
        DrawRunAtBaseline(g, vl, run, drawY, vl.BaselineY, vl.Height);
    }

    private void DrawRunAtBaseline(Graphics g, VisualLine vl, VisualRun run, int drawY, float baselineY, int lineHeight)
    {
        if (run.IsMath && run.MathLayout != null)
        {
            Color mathFg = ResolveRunColor(vl, run);
            int padX = vl.IsRenderedMathBlock ? 8 : 4;
            LatexMathRenderer.Draw(g, run.MathLayout, run.X + padX, drawY + baselineY, mathFg);
            return;
        }

        int textY = (int)MathF.Round(drawY + baselineY - run.BaselineOffset);

        if (run.IsCheckbox)
        {
            Rectangle box = new(vl.CheckboxRect.X, vl.CheckboxRect.Y - _scrollY, vl.CheckboxRect.Width, vl.CheckboxRect.Height);
            using var path = CreateRoundedRect(box, 4);
            if (run.IsChecked)
            {
                using var fill = new SolidBrush(_theme.CheckboxCheckedFill);
                g.FillPath(fill, path);

                using var checkPen = new Pen(_theme.CheckboxCheckmark, 2f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round
                };
                g.DrawLines(checkPen, [
                    new PointF(box.X + box.Width * 0.24f, box.Y + box.Height * 0.52f),
                    new PointF(box.X + box.Width * 0.44f, box.Y + box.Height * 0.72f),
                    new PointF(box.X + box.Width * 0.78f, box.Y + box.Height * 0.30f)
                ]);
            }
            else
            {
                using var border = new Pen(_theme.CheckboxBorder, 1.5f);
                g.DrawPath(border, path);
            }
            return;
        }

        bool isInlineCode = !_sourceMode && !run.IsImeComposition && (run.Style & InlineStyleFlags.Code) != 0 && vl.Block.Kind != BlockKind.CodeBlockLine;
        if (isInlineCode)
        {
            var pillRect = new Rectangle(run.X + 1, textY - 1, run.Width - 2, run.Height + 2);
            using var pillPath = CreateRoundedRect(pillRect, 4);
            using var pillBrush = new SolidBrush(_theme.CodeBackground);
            g.FillPath(pillBrush, pillPath);
        }

        if (!_sourceMode && (run.Style & InlineStyleFlags.Highlight) != 0)
        {
            var hlRect = new Rectangle(run.X, textY, run.Width, run.Height);
            using var hlPath = CreateRoundedRect(hlRect, 3);
            using var hlBrush = new SolidBrush(_theme.HighlightBackground);
            g.FillPath(hlBrush, hlPath);
        }

        if (run.IsImeComposition && run.ImeAttr is ImeHelper.ATTR_TARGET_CONVERTED or ImeHelper.ATTR_TARGET_NOTCONVERTED)
        {
            using var imeBgBrush = new SolidBrush(Color.FromArgb(42, _theme.Accent));
            g.FillRectangle(imeBgBrush, run.X, textY, run.Width, run.Height);
        }

        Color fg = ResolveRunColor(vl, run);
        int textX = isInlineCode ? run.X + 4 : run.X;

        TextRenderer.DrawText(g, run.Text, run.Font, new Point(textX, textY), fg, MeasureFlags);

        if (run.IsImeComposition && run.Width > 0)
        {
            int underlineY = Math.Min(drawY + lineHeight - 2, textY + run.Height - 1);
            switch (run.ImeAttr)
            {
                case ImeHelper.ATTR_TARGET_CONVERTED:
                case ImeHelper.ATTR_TARGET_NOTCONVERTED:
                {
                    using var pen = new Pen(_theme.Accent, 2f);
                    g.DrawLine(pen, run.X, underlineY, run.X + run.Width, underlineY);
                    break;
                }
                case ImeHelper.ATTR_CONVERTED:
                {
                    using var pen = new Pen(_theme.TextMuted, 1f);
                    g.DrawLine(pen, run.X, underlineY, run.X + run.Width, underlineY);
                    break;
                }
                default:
                {
                    using var pen = new Pen(fg, 1f) { DashStyle = DashStyle.Dot };
                    g.DrawLine(pen, run.X, underlineY, run.X + run.Width, underlineY);
                    break;
                }
            }
        }
    }

    private Color ResolveRunColor(VisualLine vl, VisualRun run)
    {
        if ((run.Style & InlineStyleFlags.Syntax) != 0)
            return _theme.SyntaxHidden;
        if ((run.Style & InlineStyleFlags.CalloutTitle) != 0 && vl.Block.CalloutKind != CalloutKind.None)
            return _theme.GetCalloutPalette(vl.Block.CalloutKind).Title;
        if ((run.Style & InlineStyleFlags.Bullet) != 0 || (run.Style & InlineStyleFlags.OrderedNumber) != 0)
            return _theme.BulletColor;
        if ((run.Style & InlineStyleFlags.Link) != 0)
            return _theme.LinkColor;
        if ((run.Style & InlineStyleFlags.Math) != 0)
            return run.IsMath ? _theme.MathForeground : _theme.MathSourceForeground;
        if ((run.Style & InlineStyleFlags.Code) != 0)
            return vl.Block.Kind == BlockKind.CodeBlockLine ? _theme.TextPrimary : _theme.CodeForeground;
        if ((run.Style & InlineStyleFlags.Highlight) != 0)
            return _theme.HighlightForeground;
        if ((run.Style & InlineStyleFlags.Muted) != 0)
            return _theme.TextMuted;
        if (!_sourceMode && vl.Block.Kind == BlockKind.Heading)
            return _theme.HeadingColor;
        if (!_sourceMode && vl.Block.Kind == BlockKind.Blockquote)
            return vl.Block.CalloutKind != CalloutKind.None ? _theme.TextPrimary : _theme.TextMuted;

        return _theme.TextPrimary;
    }

    private Rectangle GetScrollbarThumbRect()
    {
        if (_totalDocumentHeight <= ClientSize.Height || ClientSize.Height <= 40)
            return Rectangle.Empty;

        int trackHeight = ClientSize.Height - ScrollbarMargin * 2;
        int thumbHeight = Math.Max(32, (int)((double)ClientSize.Height / _totalDocumentHeight * trackHeight));
        int maxScroll = Math.Max(1, _totalDocumentHeight - ClientSize.Height);
        int thumbY = ScrollbarMargin + (int)((double)_scrollY / maxScroll * (trackHeight - thumbHeight));
        int thumbX = ClientSize.Width - ScrollbarWidth - ScrollbarMargin;
        return new Rectangle(thumbX, thumbY, ScrollbarWidth, thumbHeight);
    }

    private void DrawScrollbar(Graphics g)
    {
        Rectangle thumb = GetScrollbarThumbRect();
        if (thumb.IsEmpty) return;

        Color color = (_isHoveringScrollbar || _isDraggingScrollbar) ? _theme.ScrollbarThumbHover : _theme.ScrollbarThumb;
        using var path = CreateRoundedRect(thumb, ScrollbarWidth / 2);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Max(1, radius * 2);
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // --- Mouse Input ---

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((ModifierKeys & Keys.Control) != 0)
        {
            BaseFontSize += e.Delta > 0 ? 1f : -1f;
            return;
        }

        int step = (int)(_baseFontSize * 4.5f);
        _scrollY -= Math.Sign(e.Delta) * step;
        ClampScroll();
        if (_isImeComposing) UpdateImePosition();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        if (_isImeComposing)
        {
            ImeHelper.CompleteComposition(Handle);
        }

        if (e.Button != MouseButtons.Left) return;

        // Scrollbar drag check
        Rectangle thumb = GetScrollbarThumbRect();
        if (!thumb.IsEmpty && e.X >= ClientSize.Width - ScrollbarWidth - ScrollbarMargin * 2)
        {
            if (thumb.Contains(e.Location))
            {
                _isDraggingScrollbar = true;
                _scrollbarDragOffsetY = e.Y - thumb.Y;
            }
            else
            {
                int trackHeight = Math.Max(1, ClientSize.Height - ScrollbarMargin * 2 - thumb.Height);
                double ratio = Math.Clamp((double)(e.Y - ScrollbarMargin - thumb.Height / 2) / trackHeight, 0, 1);
                _scrollY = (int)(ratio * Math.Max(0, _totalDocumentHeight - ClientSize.Height));
                ClampScroll();
                Invalidate();
            }
            Capture = true;
            return;
        }

        // Checkbox click check
        if (!_sourceMode && TryToggleCheckboxAt(e.Location))
            return;

        // Ctrl+Click link check
        if (!_sourceMode && (ModifierKeys & Keys.Control) != 0 && TryOpenLinkAt(e.Location))
            return;

        // Multi-click detection (double = word, triple = line)
        var now = DateTime.UtcNow;
        if ((now - _lastClickTime).TotalMilliseconds <= SystemInformation.DoubleClickTime &&
            Math.Abs(e.X - _lastClickPoint.X) <= 6 &&
            Math.Abs(e.Y - _lastClickPoint.Y) <= 6)
        {
            _clickCount = (_clickCount % 3) + 1;
        }
        else
        {
            _clickCount = 1;
        }
        _lastClickTime = now;
        _lastClickPoint = e.Location;

        TextPosition pos = HitTest(e.Location);
        _desiredCaretX = -1;

        if (_clickCount == 2)
        {
            Document.SelectWordAt(pos);
            return;
        }
        if (_clickCount == 3)
        {
            Document.SelectLineAt(pos.Line);
            return;
        }

        bool extend = (ModifierKeys & Keys.Shift) != 0;
        Document.SetCaret(pos, extend);
        _isSelectingWithMouse = true;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_isDraggingScrollbar)
        {
            Rectangle thumb = GetScrollbarThumbRect();
            int trackHeight = Math.Max(1, ClientSize.Height - ScrollbarMargin * 2 - thumb.Height);
            double ratio = Math.Clamp((double)(e.Y - _scrollbarDragOffsetY - ScrollbarMargin) / trackHeight, 0, 1);
            _scrollY = (int)(ratio * Math.Max(0, _totalDocumentHeight - ClientSize.Height));
            ClampScroll();
            Invalidate();
            return;
        }

        if (_isSelectingWithMouse && e.Button == MouseButtons.Left)
        {
            TextPosition pos = HitTest(e.Location);
            Document.SetCaret(pos, extendSelection: true);
            return;
        }

        // Hover cursor updates
        Rectangle sbThumb = GetScrollbarThumbRect();
        bool hoverSb = !sbThumb.IsEmpty && e.X >= ClientSize.Width - ScrollbarWidth - ScrollbarMargin * 2;
        if (hoverSb != _isHoveringScrollbar)
        {
            _isHoveringScrollbar = hoverSb;
            Invalidate();
        }

        if (hoverSb)
        {
            Cursor = Cursors.Default;
            return;
        }

        if (!_sourceMode && (IsOverCheckbox(e.Location) || ((ModifierKeys & Keys.Control) != 0 && FindLinkAt(e.Location) != null)))
        {
            Cursor = Cursors.Hand;
        }
        else
        {
            Cursor = Cursors.IBeam;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _isSelectingWithMouse = false;
        _isDraggingScrollbar = false;
        Capture = false;
    }

    private bool IsOverCheckbox(Point clientPt)
    {
        int docY = clientPt.Y + _scrollY;
        foreach (var vl in _visualLines)
        {
            if (vl.CheckboxRect.IsEmpty) continue;
            var hitRect = Rectangle.Inflate(vl.CheckboxRect, 3, 3);
            if (hitRect.Contains(clientPt.X, docY))
                return true;
        }
        return false;
    }

    private bool TryToggleCheckboxAt(Point clientPt)
    {
        int docY = clientPt.Y + _scrollY;
        foreach (var vl in _visualLines)
        {
            if (vl.CheckboxRect.IsEmpty) continue;
            var hitRect = Rectangle.Inflate(vl.CheckboxRect, 3, 3);
            if (hitRect.Contains(clientPt.X, docY))
            {
                return Document.ToggleTaskAtLine(vl.LineIndex);
            }
        }
        return false;
    }

    private string? FindLinkAt(Point clientPt)
    {
        int docY = clientPt.Y + _scrollY;
        foreach (var vl in _visualLines)
        {
            if (docY < vl.Y || docY > vl.Y + vl.Height) continue;
            if (vl.IsRenderedTable && vl.Table != null)
            {
                int relY = docY - vl.Y;
                foreach (var row in vl.Table.Rows)
                {
                    if (relY < row.YOffset || relY > row.YOffset + row.Height) continue;
                    int rowRelY = relY - row.YOffset;
                    foreach (var cell in row.Cells)
                    {
                        foreach (var cellLine in cell.Lines)
                        {
                            if (rowRelY < cellLine.YOffset || rowRelY > cellLine.YOffset + cellLine.Height) continue;
                            foreach (var run in cellLine.Runs)
                            {
                                if (!string.IsNullOrEmpty(run.LinkUrl) && clientPt.X >= run.X && clientPt.X <= run.X + run.Width)
                                    return run.LinkUrl;
                            }
                        }
                    }
                }
                continue;
            }
            foreach (var run in vl.Runs)
            {
                if (!string.IsNullOrEmpty(run.LinkUrl) && clientPt.X >= run.X && clientPt.X <= run.X + run.Width)
                    return run.LinkUrl;
            }
        }
        return null;
    }

    private bool TryOpenLinkAt(Point clientPt)
    {
        string? url = FindLinkAt(clientPt);
        if (string.IsNullOrWhiteSpace(url)) return false;

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                return true;
            }
            catch
            {
                // Ignore shell launch errors
            }
        }
        return false;
    }

    // --- Keyboard Input ---

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.ProcessKey) return;

        bool ctrl = e.Control;
        bool shift = e.Shift;

        if (ctrl && !e.Alt)
        {
            switch (e.KeyCode)
            {
                case Keys.A:
                    Document.SelectAll();
                    e.Handled = true;
                    return;
                case Keys.C:
                    CopySelection();
                    e.Handled = true;
                    return;
                case Keys.X when shift:
                    Document.ToggleWrapSelection("~~");
                    e.Handled = true;
                    return;
                case Keys.X:
                    CutSelection();
                    e.Handled = true;
                    return;
                case Keys.V:
                    PasteFromClipboard();
                    e.Handled = true;
                    return;
                case Keys.Z:
                    if (shift) Document.Redo(); else Document.Undo();
                    e.Handled = true;
                    return;
                case Keys.Y:
                    Document.Redo();
                    e.Handled = true;
                    return;
                case Keys.B:
                    Document.ToggleWrapSelection("**");
                    e.Handled = true;
                    return;
                case Keys.I:
                    Document.ToggleWrapSelection("*");
                    e.Handled = true;
                    return;
                case Keys.E:
                    Document.ToggleWrapSelection("`");
                    e.Handled = true;
                    return;
                case Keys.H when shift:
                    Document.ToggleWrapSelection("==");
                    e.Handled = true;
                    return;
                case Keys.M when shift:
                    Document.ToggleWrapSelection("$");
                    e.Handled = true;
                    return;
                case Keys.Oemplus:
                case Keys.Add:
                    BaseFontSize += 1f;
                    e.Handled = true;
                    return;
                case Keys.OemMinus:
                case Keys.Subtract:
                    BaseFontSize -= 1f;
                    e.Handled = true;
                    return;
                case Keys.D0:
                case Keys.NumPad0:
                    BaseFontSize = 11.5f;
                    e.Handled = true;
                    return;
            }
        }

        switch (e.KeyCode)
        {
            case Keys.Left:
                _desiredCaretX = -1;
                Document.MoveCaretHorizontal(-1, shift, ctrl);
                e.Handled = true;
                break;

            case Keys.Right:
                _desiredCaretX = -1;
                Document.MoveCaretHorizontal(1, shift, ctrl);
                e.Handled = true;
                break;

            case Keys.Up:
                MoveCaretVertical(-1, shift);
                e.Handled = true;
                break;

            case Keys.Down:
                MoveCaretVertical(1, shift);
                e.Handled = true;
                break;

            case Keys.Home:
                _desiredCaretX = -1;
                if (ctrl)
                    Document.SetCaret(new TextPosition(0, 0), shift);
                else
                    MoveHomeSmart(shift);
                e.Handled = true;
                break;

            case Keys.End:
                _desiredCaretX = -1;
                if (ctrl)
                {
                    int last = Document.Lines.Count - 1;
                    Document.SetCaret(new TextPosition(last, Document.Lines[last].Length), shift);
                }
                else
                {
                    Document.SetCaret(new TextPosition(Document.Caret.Line, Document.Lines[Document.Caret.Line].Length), shift);
                }
                e.Handled = true;
                break;

            case Keys.PageUp:
                MoveCaretPage(-1, shift);
                e.Handled = true;
                break;

            case Keys.PageDown:
                MoveCaretPage(1, shift);
                e.Handled = true;
                break;

            case Keys.Back:
                Document.Backspace();
                e.Handled = true;
                break;

            case Keys.Delete:
                Document.Delete();
                e.Handled = true;
                break;

            case Keys.Enter:
                Document.InsertNewLine();
                e.Handled = true;
                break;

            case Keys.Tab:
                Document.Indent(unindent: shift);
                e.Handled = true;
                break;
        }
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (char.IsControl(e.KeyChar)) return;

        // Wrap selection when typing quote/bracket/markdown delimiter
        if (Document.HasSelection && e.KeyChar is '*' or '`' or '~' or '$' or '(' or '[' or '"')
        {
            string close = e.KeyChar switch
            {
                '(' => ")",
                '[' => "]",
                _ => e.KeyChar.ToString()
            };
            string selected = Document.GetSelectedText();
            if (!selected.Contains('\n'))
            {
                Document.InsertText(e.KeyChar + selected + close);
                e.Handled = true;
                return;
            }
        }

        Document.InsertText(e.KeyChar.ToString());
        e.Handled = true;
    }

    private void MoveHomeSmart(bool extendSelection)
    {
        int lineIdx = Document.Caret.Line;
        var block = Document.GetBlocks()[lineIdx];
        int contentStart = (!_sourceMode && block.ContentStart > 0) ? block.ContentStart : 0;

        int targetCol = Document.Caret.Column == contentStart ? 0 : contentStart;
        Document.SetCaret(new TextPosition(lineIdx, targetCol), extendSelection);
    }

    private void MoveCaretVertical(int direction, bool extendSelection)
    {
        EnsureLayout();
        if (_visualLines.Count == 0) return;

        var (caretRect, _) = GetCaretVisualInfo();
        if (_desiredCaretX < 0)
            _desiredCaretX = caretRect.X;

        int currentVisualIdx = FindVisualLineIndexForCaret();
        int targetIdx = Math.Clamp(currentVisualIdx + direction, 0, _visualLines.Count - 1);
        if (targetIdx == currentVisualIdx)
        {
            if (direction < 0)
                Document.SetCaret(new TextPosition(0, 0), extendSelection);
            else
            {
                int last = Document.Lines.Count - 1;
                Document.SetCaret(new TextPosition(last, Document.Lines[last].Length), extendSelection);
            }
            return;
        }

        TextPosition nextPos = HitTestVisualLine(_visualLines[targetIdx], _desiredCaretX, verticalDirection: direction);
        int savedX = _desiredCaretX;
        Document.SetCaret(nextPos, extendSelection);
        _desiredCaretX = savedX;
    }

    private void MoveCaretPage(int direction, bool extendSelection)
    {
        EnsureLayout();
        int pageLines = Math.Max(1, ClientSize.Height / Math.Max(18, (int)(_baseFontSize * 2)));
        MoveCaretVertical(direction * pageLines, extendSelection);
    }

    private int FindVisualLineIndexForCaret()
    {
        TextPosition caret = Document.Caret;
        int found = 0;
        for (int i = 0; i < _visualLines.Count; i++)
        {
            var vl = _visualLines[i];
            if (vl.LineIndex != caret.Line) continue;
            found = i;
            bool isLast = (i + 1 >= _visualLines.Count) || (_visualLines[i + 1].LineIndex != caret.Line);
            if (caret.Column <= vl.LastSourceIndex || isLast)
                return i;
        }
        return found;
    }

    public void CopySelection()
    {
        string text = Document.GetSelectedText();
        if (!string.IsNullOrEmpty(text))
        {
            Clipboard.SetText(text);
        }
    }

    public void CutSelection()
    {
        if (!Document.HasSelection) return;
        CopySelection();
        Document.Delete();
    }

    public void PasteFromClipboard()
    {
        if (Clipboard.ContainsText())
        {
            Document.InsertText(Clipboard.GetText());
        }
    }
}
