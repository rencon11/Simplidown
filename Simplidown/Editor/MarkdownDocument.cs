using System.Text;

namespace Simplidown.Editor;

public readonly record struct TextPosition(int Line, int Column) : IComparable<TextPosition>
{
    public int CompareTo(TextPosition other)
    {
        int lineCmp = Line.CompareTo(other.Line);
        return lineCmp != 0 ? lineCmp : Column.CompareTo(other.Column);
    }

    public static bool operator <(TextPosition a, TextPosition b) => a.CompareTo(b) < 0;
    public static bool operator >(TextPosition a, TextPosition b) => a.CompareTo(b) > 0;
    public static bool operator <=(TextPosition a, TextPosition b) => a.CompareTo(b) <= 0;
    public static bool operator >=(TextPosition a, TextPosition b) => a.CompareTo(b) >= 0;
}

public sealed class MarkdownDocument
{
    private readonly List<string> _lines = [""];
    private readonly Stack<DocumentSnapshot> _undoStack = new();
    private readonly Stack<DocumentSnapshot> _redoStack = new();
    private const int MaxUndoHistory = 150;

    private BlockInfo[] _blocks = [new BlockInfo()];
    private bool _blocksDirty = true;

    public IReadOnlyList<string> Lines => _lines;
    public TextPosition Caret { get; private set; } = new(0, 0);
    public TextPosition Anchor { get; private set; } = new(0, 0);
    public bool HasSelection => Caret != Anchor;
    public bool IsDirty { get; private set; }
    public string? FilePath { get; set; }

    public event EventHandler? DocumentChanged;
    public event EventHandler? SelectionChanged;

    private sealed record DocumentSnapshot(string[] Lines, TextPosition Caret, TextPosition Anchor);

    public BlockInfo[] GetBlocks()
    {
        if (_blocksDirty)
        {
            _blocks = MarkdownParser.ParseBlocks(_lines);
            _blocksDirty = false;
        }
        return _blocks;
    }

    public (TextPosition Start, TextPosition End) GetNormalizedSelection()
    {
        return Caret <= Anchor ? (Caret, Anchor) : (Anchor, Caret);
    }

    public void LoadText(string text, string? filePath = null)
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _lines.Clear();

        string normalized = text.Replace("\r\n", "\n").Replace("\r", "\n");
        string[] split = normalized.Split('\n');
        _lines.AddRange(split);
        if (_lines.Count == 0)
            _lines.Add(string.Empty);

        FilePath = filePath;
        Caret = new TextPosition(0, 0);
        Anchor = Caret;
        IsDirty = false;
        _blocksDirty = true;
        DocumentChanged?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public string GetAllText()
    {
        return string.Join(Environment.NewLine, _lines);
    }

    public void MarkSaved(string? filePath = null)
    {
        if (filePath != null)
            FilePath = filePath;
        IsDirty = false;
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    public string GetSelectedText()
    {
        if (!HasSelection) return string.Empty;
        var (start, end) = GetNormalizedSelection();
        if (start.Line == end.Line)
        {
            return _lines[start.Line].Substring(start.Column, end.Column - start.Column);
        }

        var sb = new StringBuilder();
        sb.AppendLine(_lines[start.Line][start.Column..]);
        for (int line = start.Line + 1; line < end.Line; line++)
        {
            sb.AppendLine(_lines[line]);
        }
        sb.Append(_lines[end.Line][..end.Column]);
        return sb.ToString();
    }

    public void SetCaret(TextPosition pos, bool extendSelection = false)
    {
        pos = ClampPosition(pos);
        Caret = pos;
        if (!extendSelection)
            Anchor = pos;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetSelection(TextPosition anchor, TextPosition caret)
    {
        Anchor = ClampPosition(anchor);
        Caret = ClampPosition(caret);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SelectAll()
    {
        Anchor = new TextPosition(0, 0);
        int lastLine = _lines.Count - 1;
        Caret = new TextPosition(lastLine, _lines[lastLine].Length);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SelectWordAt(TextPosition pos)
    {
        pos = ClampPosition(pos);
        string line = _lines[pos.Line];
        if (line.Length == 0)
        {
            SetCaret(pos);
            return;
        }

        int col = Math.Min(pos.Column, line.Length - 1);
        int start = col;
        int end = col;

        static int CharCategory(char c)
        {
            if (char.IsWhiteSpace(c)) return 0;
            if (char.IsLetterOrDigit(c) || c == '_') return 1;
            return 2;
        }

        int cat = CharCategory(line[col]);
        while (start > 0 && CharCategory(line[start - 1]) == cat) start--;
        while (end < line.Length && CharCategory(line[end]) == cat) end++;

        SetSelection(new TextPosition(pos.Line, start), new TextPosition(pos.Line, end));
    }

    public void SelectLineAt(int lineIndex)
    {
        lineIndex = Math.Clamp(lineIndex, 0, _lines.Count - 1);
        SetSelection(new TextPosition(lineIndex, 0), new TextPosition(lineIndex, _lines[lineIndex].Length));
    }

    public TextPosition ClampPosition(TextPosition pos)
    {
        int line = Math.Clamp(pos.Line, 0, _lines.Count - 1);
        int col = Math.Clamp(pos.Column, 0, _lines[line].Length);
        return new TextPosition(line, col);
    }

    private void PushUndo()
    {
        _undoStack.Push(new DocumentSnapshot([.. _lines], Caret, Anchor));
        if (_undoStack.Count > MaxUndoHistory)
        {
            var items = _undoStack.ToArray();
            _undoStack.Clear();
            for (int i = MaxUndoHistory - 1; i >= 0; i--)
                _undoStack.Push(items[i]);
        }
        _redoStack.Clear();
    }

    public bool Undo()
    {
        if (_undoStack.Count == 0) return false;
        _redoStack.Push(new DocumentSnapshot([.. _lines], Caret, Anchor));
        var snap = _undoStack.Pop();
        RestoreSnapshot(snap);
        return true;
    }

    public bool Redo()
    {
        if (_redoStack.Count == 0) return false;
        _undoStack.Push(new DocumentSnapshot([.. _lines], Caret, Anchor));
        var snap = _redoStack.Pop();
        RestoreSnapshot(snap);
        return true;
    }

    private void RestoreSnapshot(DocumentSnapshot snap)
    {
        _lines.Clear();
        _lines.AddRange(snap.Lines);
        Caret = ClampPosition(snap.Caret);
        Anchor = ClampPosition(snap.Anchor);
        IsDirty = true;
        _blocksDirty = true;
        DocumentChanged?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void InsertText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;

        PushUndo();
        if (HasSelection)
            DeleteSelectionCore();

        string normalized = text.Replace("\r\n", "\n").Replace("\r", "\n");
        string[] parts = normalized.Split('\n');

        string currentLine = _lines[Caret.Line];
        string before = currentLine[..Caret.Column];
        string after = currentLine[Caret.Column..];

        if (parts.Length == 1)
        {
            _lines[Caret.Line] = before + parts[0] + after;
            Caret = new TextPosition(Caret.Line, Caret.Column + parts[0].Length);
        }
        else
        {
            _lines[Caret.Line] = before + parts[0];
            for (int i = 1; i < parts.Length - 1; i++)
            {
                _lines.Insert(Caret.Line + i, parts[i]);
            }
            int lastLineIdx = Caret.Line + parts.Length - 1;
            _lines.Insert(lastLineIdx, parts[^1] + after);
            Caret = new TextPosition(lastLineIdx, parts[^1].Length);
        }

        Anchor = Caret;
        NotifyDocumentMutated();
    }

    public void InsertNewLine()
    {
        PushUndo();
        if (HasSelection)
            DeleteSelectionCore();

        var blocks = GetBlocks();
        var block = blocks[Caret.Line];
        string line = _lines[Caret.Line];

        // Smart list / quote continuation (Obsidian style)
        if (Caret.Column >= block.ContentStart &&
            block.Kind is BlockKind.BulletList or BlockKind.TaskList or BlockKind.OrderedList or BlockKind.Blockquote)
        {
            string restAfterPrefix = line[block.ContentStart..];
            if (!block.IsCalloutHeader && string.IsNullOrWhiteSpace(restAfterPrefix) && Caret.Column == line.Length)
            {
                // Empty list/quote item: exit list by clearing prefix
                _lines[Caret.Line] = string.Empty;
                Caret = new TextPosition(Caret.Line, 0);
                Anchor = Caret;
                NotifyDocumentMutated();
                return;
            }

            string before = line[..Caret.Column];
            string after = line[Caret.Column..];
            string nextPrefix = block.Kind switch
            {
                BlockKind.BulletList => line[..block.PrefixStart] + block.BulletChar + " ",
                BlockKind.TaskList => line[..block.PrefixStart] + block.BulletChar + " [ ] ",
                BlockKind.OrderedList => line[..block.PrefixStart] + (block.OrderedNumber + 1) + ". ",
                BlockKind.Blockquote => block.IsCalloutHeader ? "> " : line[..block.ContentStart],
                _ => string.Empty
            };

            _lines[Caret.Line] = before;
            _lines.Insert(Caret.Line + 1, nextPrefix + after);
            Caret = new TextPosition(Caret.Line + 1, nextPrefix.Length);
            Anchor = Caret;
            NotifyDocumentMutated();
            return;
        }

        string lineBefore = line[..Caret.Column];
        string lineAfter = line[Caret.Column..];
        _lines[Caret.Line] = lineBefore;
        _lines.Insert(Caret.Line + 1, lineAfter);
        Caret = new TextPosition(Caret.Line + 1, 0);
        Anchor = Caret;
        NotifyDocumentMutated();
    }

    public void Backspace()
    {
        if (HasSelection)
        {
            PushUndo();
            DeleteSelectionCore();
            NotifyDocumentMutated();
            return;
        }

        if (Caret.Line == 0 && Caret.Column == 0)
            return;

        PushUndo();

        // If at the exact start of list/task/quote content, remove the entire prefix cleanly or step back
        if (Caret.Column > 0)
        {
            string line = _lines[Caret.Line];
            var block = GetBlocks()[Caret.Line];
            if (block.Kind is BlockKind.BulletList or BlockKind.TaskList or BlockKind.OrderedList &&
                Caret.Column == block.ContentStart)
            {
                // Remove bullet/task marker cleanly (leaving indent) for intuitive Obsidian-like editing
                _lines[Caret.Line] = line[..block.PrefixStart] + line[block.ContentStart..];
                Caret = new TextPosition(Caret.Line, block.PrefixStart);
            }
            else
            {
                _lines[Caret.Line] = line.Remove(Caret.Column - 1, 1);
                Caret = new TextPosition(Caret.Line, Caret.Column - 1);
            }
        }
        else
        {
            int prevLineIdx = Caret.Line - 1;
            int prevLen = _lines[prevLineIdx].Length;
            _lines[prevLineIdx] += _lines[Caret.Line];
            _lines.RemoveAt(Caret.Line);
            Caret = new TextPosition(prevLineIdx, prevLen);
        }

        Anchor = Caret;
        NotifyDocumentMutated();
    }

    public void Delete()
    {
        if (HasSelection)
        {
            PushUndo();
            DeleteSelectionCore();
            NotifyDocumentMutated();
            return;
        }

        string line = _lines[Caret.Line];
        if (Caret.Column < line.Length)
        {
            PushUndo();
            _lines[Caret.Line] = line.Remove(Caret.Column, 1);
            Anchor = Caret;
            NotifyDocumentMutated();
        }
        else if (Caret.Line < _lines.Count - 1)
        {
            PushUndo();
            _lines[Caret.Line] += _lines[Caret.Line + 1];
            _lines.RemoveAt(Caret.Line + 1);
            Anchor = Caret;
            NotifyDocumentMutated();
        }
    }

    public void Indent(bool unindent)
    {
        PushUndo();
        var (start, end) = GetNormalizedSelection();

        if (!HasSelection && !unindent)
        {
            var block = GetBlocks()[Caret.Line];
            if (block.Kind is BlockKind.BulletList or BlockKind.TaskList or BlockKind.OrderedList)
            {
                _lines[Caret.Line] = "  " + _lines[Caret.Line];
                Caret = new TextPosition(Caret.Line, Caret.Column + 2);
                Anchor = Caret;
                NotifyDocumentMutated();
                return;
            }
            else
            {
                string line = _lines[Caret.Line];
                _lines[Caret.Line] = line.Insert(Caret.Column, "  ");
                Caret = new TextPosition(Caret.Line, Caret.Column + 2);
                Anchor = Caret;
                NotifyDocumentMutated();
                return;
            }
        }

        for (int i = start.Line; i <= end.Line; i++)
        {
            if (unindent)
            {
                if (_lines[i].StartsWith("  ", StringComparison.Ordinal))
                {
                    _lines[i] = _lines[i][2..];
                    if (i == Caret.Line) Caret = new TextPosition(i, Math.Max(0, Caret.Column - 2));
                    if (i == Anchor.Line) Anchor = new TextPosition(i, Math.Max(0, Anchor.Column - 2));
                }
                else if (_lines[i].StartsWith('\t') || _lines[i].StartsWith(' '))
                {
                    _lines[i] = _lines[i][1..];
                    if (i == Caret.Line) Caret = new TextPosition(i, Math.Max(0, Caret.Column - 1));
                    if (i == Anchor.Line) Anchor = new TextPosition(i, Math.Max(0, Anchor.Column - 1));
                }
            }
            else
            {
                _lines[i] = "  " + _lines[i];
                if (i == Caret.Line) Caret = new TextPosition(i, Caret.Column + 2);
                if (i == Anchor.Line) Anchor = new TextPosition(i, Anchor.Column + 2);
            }
        }

        NotifyDocumentMutated();
    }

    public void ToggleWrapSelection(string marker)
    {
        PushUndo();
        if (!HasSelection)
        {
            string line = _lines[Caret.Line];
            _lines[Caret.Line] = line.Insert(Caret.Column, marker + marker);
            Caret = new TextPosition(Caret.Line, Caret.Column + marker.Length);
            Anchor = Caret;
            NotifyDocumentMutated();
            return;
        }

        var (start, end) = GetNormalizedSelection();
        if (start.Line == end.Line)
        {
            string line = _lines[start.Line];
            string selected = line.Substring(start.Column, end.Column - start.Column);
            if (selected.StartsWith(marker, StringComparison.Ordinal) &&
                selected.EndsWith(marker, StringComparison.Ordinal) &&
                selected.Length >= marker.Length * 2)
            {
                string unwrapped = selected.Substring(marker.Length, selected.Length - marker.Length * 2);
                _lines[start.Line] = line[..start.Column] + unwrapped + line[end.Column..];
                Anchor = start;
                Caret = new TextPosition(start.Line, start.Column + unwrapped.Length);
            }
            else
            {
                _lines[start.Line] = line[..start.Column] + marker + selected + marker + line[end.Column..];
                Anchor = new TextPosition(start.Line, start.Column + marker.Length);
                Caret = new TextPosition(start.Line, end.Column + marker.Length);
            }
            NotifyDocumentMutated();
        }
    }

    public bool ToggleTaskAtLine(int lineIndex)
    {
        if (lineIndex < 0 || lineIndex >= _lines.Count) return false;
        var block = GetBlocks()[lineIndex];
        if (block.Kind != BlockKind.TaskList || block.TaskCheckboxCharIndex < 0) return false;

        PushUndo();
        string line = _lines[lineIndex];
        char nextChar = block.IsTaskChecked ? ' ' : 'x';
        _lines[lineIndex] = line[..block.TaskCheckboxCharIndex] + nextChar + line[(block.TaskCheckboxCharIndex + 1)..];
        NotifyDocumentMutated();
        return true;
    }

    public void MoveCaretHorizontal(int delta, bool extendSelection, bool byWord = false)
    {
        if (!extendSelection && HasSelection)
        {
            var (start, end) = GetNormalizedSelection();
            SetCaret(delta < 0 ? start : end, false);
            return;
        }

        int line = Caret.Line;
        int col = Caret.Column;

        if (delta < 0)
        {
            if (col > 0)
            {
                if (byWord)
                {
                    string text = _lines[line];
                    col--;
                    while (col > 0 && char.IsWhiteSpace(text[col])) col--;
                    while (col > 0 && !char.IsWhiteSpace(text[col - 1])) col--;
                }
                else
                {
                    col--;
                }
            }
            else if (line > 0)
            {
                line--;
                col = _lines[line].Length;
            }
        }
        else if (delta > 0)
        {
            string text = _lines[line];
            if (col < text.Length)
            {
                if (byWord)
                {
                    while (col < text.Length && !char.IsWhiteSpace(text[col])) col++;
                    while (col < text.Length && char.IsWhiteSpace(text[col])) col++;
                }
                else
                {
                    col++;
                }
            }
            else if (line < _lines.Count - 1)
            {
                line++;
                col = 0;
            }
        }

        SetCaret(new TextPosition(line, col), extendSelection);
    }

    public (int Characters, int Words, int Lines) GetStats()
    {
        int chars = 0;
        int words = 0;
        foreach (string line in _lines)
        {
            chars += line.Length;
            bool inWord = false;
            foreach (char c in line)
            {
                if (char.IsWhiteSpace(c))
                {
                    inWord = false;
                }
                else if (!inWord)
                {
                    inWord = true;
                    words++;
                }
            }
        }
        return (chars, words, _lines.Count);
    }

    private void DeleteSelectionCore()
    {
        var (start, end) = GetNormalizedSelection();
        if (start.Line == end.Line)
        {
            string line = _lines[start.Line];
            _lines[start.Line] = line.Remove(start.Column, end.Column - start.Column);
        }
        else
        {
            string firstPart = _lines[start.Line][..start.Column];
            string lastPart = _lines[end.Line][end.Column..];
            _lines[start.Line] = firstPart + lastPart;
            _lines.RemoveRange(start.Line + 1, end.Line - start.Line);
        }

        Caret = start;
        Anchor = start;
    }

    private void NotifyDocumentMutated()
    {
        IsDirty = true;
        _blocksDirty = true;
        DocumentChanged?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}
