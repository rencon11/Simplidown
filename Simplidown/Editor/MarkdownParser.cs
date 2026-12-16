using System.Text.RegularExpressions;

namespace Simplidown.Editor;

public enum BlockKind
{
    Normal,
    Heading,
    BulletList,
    OrderedList,
    TaskList,
    Blockquote,
    HorizontalRule,
    CodeFence,
    CodeBlockLine,
    MathFence,
    MathBlockLine,
    TableHeader,
    TableDelimiter,
    TableRow
}

public enum TableAlignment
{
    Left,
    Center,
    Right
}

public readonly record struct TableCellSpan(string Text, int SourceStart, int SourceEnd);

public enum CalloutKind
{
    None,
    Note,
    Tip,
    Important,
    Warning,
    Caution,
    Danger
}

public sealed class BlockInfo
{
    public BlockKind Kind { get; init; } = BlockKind.Normal;
    public int HeadingLevel { get; init; }
    public int IndentSpaces { get; init; }
    public int PrefixStart { get; init; }
    public int PrefixLength { get; init; }
    public int ContentStart => PrefixStart + PrefixLength;
    public char BulletChar { get; init; }
    public string OrderedMarker { get; init; } = string.Empty;
    public int OrderedNumber { get; init; }
    public bool IsTaskChecked { get; init; }
    public int TaskCheckboxCharIndex { get; init; } = -1;
    public int QuoteDepth { get; init; }
    public CalloutKind CalloutKind { get; init; } = CalloutKind.None;
    public bool IsCalloutHeader { get; init; }
    public string CalloutDefaultLabel { get; init; } = string.Empty;
    public string CodeLanguage { get; init; } = string.Empty;
    public bool IsCodeFenceOpen { get; init; }
    public bool IsMathFenceOpen { get; init; }
    public int MathBlockStartLine { get; set; } = -1;
    public int MathBlockEndLine { get; set; } = -1;
    public int TableStartLine { get; set; } = -1;
    public int TableEndLine { get; set; } = -1;
    public TableAlignment[]? TableAlignments { get; init; }
}

[Flags]
public enum InlineStyleFlags
{
    None = 0,
    Bold = 1 << 0,
    Italic = 1 << 1,
    Strikethrough = 1 << 2,
    Code = 1 << 3,
    Link = 1 << 4,
    Highlight = 1 << 5,
    Syntax = 1 << 6,
    Muted = 1 << 7,
    Bullet = 1 << 8,
    OrderedNumber = 1 << 9,
    Checkbox = 1 << 10,
    CalloutTitle = 1 << 11,
    Math = 1 << 12
}

public sealed class InlineSpan
{
    public int Start { get; init; }
    public int Length { get; init; }
    public int End => Start + Length;
    public int OpenMarkerLength { get; init; }
    public int CloseMarkerLength { get; init; }
    public InlineStyleFlags Style { get; init; }
    public string? LinkUrl { get; init; }
    public bool IsDisplayMath { get; init; }
}

public sealed class RenderSegment
{
    public int SourceStart { get; init; }
    public int SourceLength { get; init; }
    public int SourceEnd => SourceStart + SourceLength;
    public string DisplayText { get; init; } = string.Empty;
    public InlineStyleFlags Style { get; init; }
    public bool IsAtomic { get; init; }
    public bool IsCheckbox { get; init; }
    public bool IsChecked { get; init; }
    public string? LinkUrl { get; init; }
    public bool IsMath { get; init; }
    public bool IsDisplayMath { get; init; }
    public string? MathLatex { get; init; }
    public bool IsImeComposition { get; init; }
    public byte ImeAttr { get; init; }
    public int ImeStart { get; init; }
}

public static partial class MarkdownParser
{
    [GeneratedRegex(@"^(#{1,6})\s+")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^([ \t]*)([-*+])\s+\[([ xX])\]\s+")]
    private static partial Regex TaskListRegex();

    [GeneratedRegex(@"^([ \t]*)([-*+])\s+")]
    private static partial Regex BulletListRegex();

    [GeneratedRegex(@"^([ \t]*)(\d+)\.\s+")]
    private static partial Regex OrderedListRegex();

    [GeneratedRegex(@"^((?:>\s*)+)")]
    private static partial Regex BlockquoteRegex();

    [GeneratedRegex(@"^>\s*\[!([a-zA-Z]+)\](?:[ \t]+|$)")]
    private static partial Regex CalloutHeaderRegex();

    [GeneratedRegex(@"^\s*(?:(-{3,})|(\*{3,})|(_{3,}))\s*$")]
    private static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"^\s*```(.*)$")]
    private static partial Regex CodeFenceRegex();

    [GeneratedRegex(@"^\s*\$\$\s*$")]
    private static partial Regex MathFenceRegex();

    [GeneratedRegex(@"^:?-{1,}:?$")]
    private static partial Regex TableDelimiterCellRegex();

    public static BlockInfo[] ParseBlocks(IReadOnlyList<string> lines)
    {
        var result = new BlockInfo[lines.Count];
        bool inCodeBlock = false;
        bool inMathBlock = false;
        int mathStartLine = -1;
        string currentLang = string.Empty;
        CalloutKind activeCallout = CalloutKind.None;

        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];

            if (!inMathBlock)
            {
                var fenceMatch = CodeFenceRegex().Match(line);
                if (fenceMatch.Success)
                {
                    activeCallout = CalloutKind.None;
                    if (!inCodeBlock)
                    {
                        inCodeBlock = true;
                        currentLang = fenceMatch.Groups[1].Value.Trim();
                        result[i] = new BlockInfo
                        {
                            Kind = BlockKind.CodeFence,
                            CodeLanguage = currentLang,
                            IsCodeFenceOpen = true
                        };
                    }
                    else
                    {
                        inCodeBlock = false;
                        result[i] = new BlockInfo
                        {
                            Kind = BlockKind.CodeFence,
                            CodeLanguage = currentLang,
                            IsCodeFenceOpen = false
                        };
                        currentLang = string.Empty;
                    }
                    continue;
                }
            }

            if (inCodeBlock)
            {
                result[i] = new BlockInfo
                {
                    Kind = BlockKind.CodeBlockLine,
                    CodeLanguage = currentLang
                };
                continue;
            }

            if (MathFenceRegex().IsMatch(line))
            {
                activeCallout = CalloutKind.None;
                if (!inMathBlock)
                {
                    inMathBlock = true;
                    mathStartLine = i;
                    result[i] = new BlockInfo
                    {
                        Kind = BlockKind.MathFence,
                        IsMathFenceOpen = true,
                        MathBlockStartLine = i,
                        MathBlockEndLine = i
                    };
                }
                else
                {
                    inMathBlock = false;
                    result[i] = new BlockInfo
                    {
                        Kind = BlockKind.MathFence,
                        IsMathFenceOpen = false,
                        MathBlockStartLine = mathStartLine,
                        MathBlockEndLine = i
                    };
                    for (int m = mathStartLine; m <= i; m++)
                    {
                        result[m].MathBlockEndLine = i;
                    }
                    mathStartLine = -1;
                }
                continue;
            }

            if (inMathBlock)
            {
                result[i] = new BlockInfo
                {
                    Kind = BlockKind.MathBlockLine,
                    MathBlockStartLine = mathStartLine,
                    MathBlockEndLine = lines.Count - 1
                };
                continue;
            }

            // Detect GFM pipe table: header line + delimiter line + 0 or more body rows
            if (i + 1 < lines.Count &&
                TryParseTableHeaderAndDelimiter(line, lines[i + 1], out var alignments))
            {
                activeCallout = CalloutKind.None;
                int tableStart = i;
                int tableEnd = i + 1;
                while (tableEnd + 1 < lines.Count && CanBeTableBodyRow(lines[tableEnd + 1]))
                {
                    tableEnd++;
                }

                result[tableStart] = new BlockInfo
                {
                    Kind = BlockKind.TableHeader,
                    TableStartLine = tableStart,
                    TableEndLine = tableEnd,
                    TableAlignments = alignments
                };
                result[tableStart + 1] = new BlockInfo
                {
                    Kind = BlockKind.TableDelimiter,
                    TableStartLine = tableStart,
                    TableEndLine = tableEnd,
                    TableAlignments = alignments
                };
                for (int r = tableStart + 2; r <= tableEnd; r++)
                {
                    result[r] = new BlockInfo
                    {
                        Kind = BlockKind.TableRow,
                        TableStartLine = tableStart,
                        TableEndLine = tableEnd,
                        TableAlignments = alignments
                    };
                }

                i = tableEnd;
                continue;
            }

            var block = ParseSingleBlock(line, activeCallout);
            if (block.Kind == BlockKind.Blockquote)
            {
                activeCallout = block.CalloutKind;
            }
            else
            {
                activeCallout = CalloutKind.None;
            }

            result[i] = block;
        }

        return result;
    }

    public static BlockInfo ParseSingleBlock(string line, CalloutKind inheritedCallout = CalloutKind.None)
    {
        if (string.IsNullOrEmpty(line))
            return new BlockInfo();

        if (HorizontalRuleRegex().IsMatch(line))
        {
            return new BlockInfo { Kind = BlockKind.HorizontalRule };
        }

        var headingMatch = HeadingRegex().Match(line);
        if (headingMatch.Success)
        {
            return new BlockInfo
            {
                Kind = BlockKind.Heading,
                HeadingLevel = headingMatch.Groups[1].Length,
                PrefixStart = 0,
                PrefixLength = headingMatch.Length
            };
        }

        var taskMatch = TaskListRegex().Match(line);
        if (taskMatch.Success)
        {
            string indent = taskMatch.Groups[1].Value;
            int indentSpaces = CountIndentSpaces(indent);
            char checkChar = taskMatch.Groups[3].Value[0];
            return new BlockInfo
            {
                Kind = BlockKind.TaskList,
                IndentSpaces = indentSpaces,
                PrefixStart = indent.Length,
                PrefixLength = taskMatch.Length - indent.Length,
                BulletChar = taskMatch.Groups[2].Value[0],
                IsTaskChecked = checkChar is 'x' or 'X',
                TaskCheckboxCharIndex = taskMatch.Groups[3].Index
            };
        }

        var bulletMatch = BulletListRegex().Match(line);
        if (bulletMatch.Success)
        {
            string indent = bulletMatch.Groups[1].Value;
            return new BlockInfo
            {
                Kind = BlockKind.BulletList,
                IndentSpaces = CountIndentSpaces(indent),
                PrefixStart = indent.Length,
                PrefixLength = bulletMatch.Length - indent.Length,
                BulletChar = bulletMatch.Groups[2].Value[0]
            };
        }

        var orderedMatch = OrderedListRegex().Match(line);
        if (orderedMatch.Success)
        {
            string indent = orderedMatch.Groups[1].Value;
            int.TryParse(orderedMatch.Groups[2].Value, out int num);
            return new BlockInfo
            {
                Kind = BlockKind.OrderedList,
                IndentSpaces = CountIndentSpaces(indent),
                PrefixStart = indent.Length,
                PrefixLength = orderedMatch.Length - indent.Length,
                OrderedMarker = orderedMatch.Groups[2].Value + ".",
                OrderedNumber = num
            };
        }

        var calloutMatch = CalloutHeaderRegex().Match(line);
        if (calloutMatch.Success)
        {
            string rawType = calloutMatch.Groups[1].Value;
            var (kind, label) = ResolveCalloutType(rawType);
            if (kind != CalloutKind.None)
            {
                return new BlockInfo
                {
                    Kind = BlockKind.Blockquote,
                    PrefixStart = 0,
                    PrefixLength = calloutMatch.Length,
                    QuoteDepth = 1,
                    CalloutKind = kind,
                    IsCalloutHeader = true,
                    CalloutDefaultLabel = label
                };
            }
        }

        var quoteMatch = BlockquoteRegex().Match(line);
        if (quoteMatch.Success)
        {
            string prefix = quoteMatch.Groups[1].Value;
            int depth = 0;
            foreach (char c in prefix)
            {
                if (c == '>') depth++;
            }
            return new BlockInfo
            {
                Kind = BlockKind.Blockquote,
                PrefixStart = 0,
                PrefixLength = prefix.Length,
                QuoteDepth = depth,
                CalloutKind = inheritedCallout
            };
        }

        return new BlockInfo();
    }

    private static (CalloutKind Kind, string Label) ResolveCalloutType(string rawType)
    {
        return rawType.ToUpperInvariant() switch
        {
            "NOTE" or "INFO" or "ABSTRACT" or "SUMMARY" => (CalloutKind.Note, "ℹ " + Capitalize(rawType)),
            "TIP" or "HINT" or "SUCCESS" or "CHECK" or "DONE" => (CalloutKind.Tip, "✦ " + Capitalize(rawType)),
            "IMPORTANT" => (CalloutKind.Important, "★ Important"),
            "WARNING" or "ATTENTION" => (CalloutKind.Warning, "⚠ " + Capitalize(rawType)),
            "CAUTION" => (CalloutKind.Caution, "⚠ Caution"),
            "DANGER" or "ERROR" or "FAILURE" or "BUG" => (CalloutKind.Danger, "✕ " + Capitalize(rawType)),
            _ => (CalloutKind.None, string.Empty)
        };
    }

    private static string Capitalize(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        return char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();
    }

    private static int CountIndentSpaces(string indent)
    {
        int spaces = 0;
        foreach (char c in indent)
        {
            spaces += c == '\t' ? 4 : 1;
        }
        return spaces;
    }

    public static List<InlineSpan> ParseInlines(string line, int startIndex)
    {
        var spans = new List<InlineSpan>();
        int i = startIndex;
        int len = line.Length;

        while (i < len)
        {
            // Inline code: `code`
            if (line[i] == '`')
            {
                int close = line.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    spans.Add(new InlineSpan
                    {
                        Start = i,
                        Length = close - i + 1,
                        OpenMarkerLength = 1,
                        CloseMarkerLength = 1,
                        Style = InlineStyleFlags.Code
                    });
                    i = close + 1;
                    continue;
                }
            }

            // Inline / single-line display LaTeX math: $$...$$ or $...$
            if (line[i] == '$' && !IsEscaped(line, i))
            {
                if (i + 1 < len && line[i + 1] == '$')
                {
                    int close = FindClosingDoubleDollar(line, i + 2);
                    if (close > i + 2)
                    {
                        spans.Add(new InlineSpan
                        {
                            Start = i,
                            Length = close - i + 2,
                            OpenMarkerLength = 2,
                            CloseMarkerLength = 2,
                            Style = InlineStyleFlags.Math,
                            IsDisplayMath = true
                        });
                        i = close + 2;
                        continue;
                    }
                }
                else if (i + 1 < len && !char.IsWhiteSpace(line[i + 1]))
                {
                    int close = FindClosingSingleDollar(line, i + 1);
                    if (close > i + 1)
                    {
                        spans.Add(new InlineSpan
                        {
                            Start = i,
                            Length = close - i + 1,
                            OpenMarkerLength = 1,
                            CloseMarkerLength = 1,
                            Style = InlineStyleFlags.Math,
                            IsDisplayMath = false
                        });
                        i = close + 1;
                        continue;
                    }
                }
            }

            // Link: [text](url)
            if (line[i] == '[')
            {
                int closeBracket = line.IndexOf(']', i + 1);
                if (closeBracket > i + 1 && closeBracket + 1 < len && line[closeBracket + 1] == '(')
                {
                    int closeParen = line.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 2)
                    {
                        string url = line.Substring(closeBracket + 2, closeParen - closeBracket - 2);
                        spans.Add(new InlineSpan
                        {
                            Start = i,
                            Length = closeParen - i + 1,
                            OpenMarkerLength = 1,
                            CloseMarkerLength = closeParen - closeBracket + 1,
                            Style = InlineStyleFlags.Link,
                            LinkUrl = url
                        });
                        i = closeParen + 1;
                        continue;
                    }
                }
            }

            // Bold + Italic: ***text***
            if (i + 2 < len && line[i] == '*' && line[i + 1] == '*' && line[i + 2] == '*')
            {
                int close = line.IndexOf("***", i + 3, StringComparison.Ordinal);
                if (close > i + 3)
                {
                    spans.Add(new InlineSpan
                    {
                        Start = i,
                        Length = close - i + 3,
                        OpenMarkerLength = 3,
                        CloseMarkerLength = 3,
                        Style = InlineStyleFlags.Bold | InlineStyleFlags.Italic
                    });
                    i = close + 3;
                    continue;
                }
            }

            // Bold: **text** or __text__
            if (i + 1 < len && ((line[i] == '*' && line[i + 1] == '*') || (line[i] == '_' && line[i + 1] == '_')))
            {
                string marker = line.Substring(i, 2);
                int close = line.IndexOf(marker, i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    spans.Add(new InlineSpan
                    {
                        Start = i,
                        Length = close - i + 2,
                        OpenMarkerLength = 2,
                        CloseMarkerLength = 2,
                        Style = InlineStyleFlags.Bold
                    });
                    i = close + 2;
                    continue;
                }
            }

            // Strikethrough: ~~text~~
            if (i + 1 < len && line[i] == '~' && line[i + 1] == '~')
            {
                int close = line.IndexOf("~~", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    spans.Add(new InlineSpan
                    {
                        Start = i,
                        Length = close - i + 2,
                        OpenMarkerLength = 2,
                        CloseMarkerLength = 2,
                        Style = InlineStyleFlags.Strikethrough
                    });
                    i = close + 2;
                    continue;
                }
            }

            // Highlight (Obsidian style): ==text==
            if (i + 1 < len && line[i] == '=' && line[i + 1] == '=')
            {
                int close = line.IndexOf("==", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    spans.Add(new InlineSpan
                    {
                        Start = i,
                        Length = close - i + 2,
                        OpenMarkerLength = 2,
                        CloseMarkerLength = 2,
                        Style = InlineStyleFlags.Highlight
                    });
                    i = close + 2;
                    continue;
                }
            }

            // Italic: *text* (avoid matching ** or space immediately after *)
            if (line[i] == '*' && (i + 1 < len && line[i + 1] != '*' && line[i + 1] != ' '))
            {
                int close = FindSingleClosingDelimiter(line, i + 1, '*');
                if (close > i + 1)
                {
                    spans.Add(new InlineSpan
                    {
                        Start = i,
                        Length = close - i + 1,
                        OpenMarkerLength = 1,
                        CloseMarkerLength = 1,
                        Style = InlineStyleFlags.Italic
                    });
                    i = close + 1;
                    continue;
                }
            }

            i++;
        }

        return spans;
    }

    private static bool IsEscaped(string line, int index)
    {
        int backslashes = 0;
        for (int k = index - 1; k >= 0 && line[k] == '\\'; k--)
            backslashes++;
        return (backslashes & 1) == 1;
    }

    private static int FindClosingDoubleDollar(string line, int start)
    {
        for (int i = start; i + 1 < line.Length; i++)
        {
            if (line[i] == '$' && line[i + 1] == '$' && !IsEscaped(line, i))
            {
                if (i > start)
                    return i;
            }
        }
        return -1;
    }

    private static int FindClosingSingleDollar(string line, int start)
    {
        for (int i = start; i < line.Length; i++)
        {
            if (line[i] == '$' && !IsEscaped(line, i))
            {
                bool nextIsDollar = i + 1 < line.Length && line[i + 1] == '$';
                if (nextIsDollar)
                {
                    i++; // skip $$
                    continue;
                }
                if (i > start && !char.IsWhiteSpace(line[i - 1]))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    private static int FindSingleClosingDelimiter(string line, int start, char delim)
    {
        for (int i = start; i < line.Length; i++)
        {
            if (line[i] == delim)
            {
                bool prevIsDelim = i > 0 && line[i - 1] == delim;
                bool nextIsDelim = i + 1 < line.Length && line[i + 1] == delim;
                if (!prevIsDelim && !nextIsDelim && line[i - 1] != ' ')
                {
                    return i;
                }
            }
        }
        return -1;
    }

    public static List<RenderSegment> BuildRenderSegments(
        string line,
        BlockInfo block,
        bool isActiveLine,
        int caretColumn,
        bool sourceMode)
    {
        var segments = new List<RenderSegment>();

        if (line.Length == 0)
            return segments;

        if (sourceMode || block.Kind is BlockKind.CodeBlockLine or BlockKind.MathBlockLine)
        {
            segments.Add(new RenderSegment
            {
                SourceStart = 0,
                SourceLength = line.Length,
                DisplayText = line,
                Style = block.Kind == BlockKind.CodeBlockLine
                    ? InlineStyleFlags.Code
                    : block.Kind == BlockKind.MathBlockLine
                        ? InlineStyleFlags.Math
                        : InlineStyleFlags.None
            });
            return segments;
        }

        if (block.Kind == BlockKind.MathFence)
        {
            segments.Add(new RenderSegment
            {
                SourceStart = 0,
                SourceLength = line.Length,
                DisplayText = line,
                Style = InlineStyleFlags.Syntax
            });
            return segments;
        }

        if (block.Kind == BlockKind.CodeFence)
        {
            if (isActiveLine)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = 0,
                    SourceLength = line.Length,
                    DisplayText = line,
                    Style = InlineStyleFlags.Syntax
                });
            }
            return segments;
        }

        if (block.Kind == BlockKind.HorizontalRule)
        {
            if (isActiveLine)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = 0,
                    SourceLength = line.Length,
                    DisplayText = line,
                    Style = InlineStyleFlags.Syntax
                });
            }
            return segments;
        }

        if (block.Kind == BlockKind.TableDelimiter)
        {
            segments.Add(new RenderSegment
            {
                SourceStart = 0,
                SourceLength = line.Length,
                DisplayText = line,
                Style = InlineStyleFlags.Syntax
            });
            return segments;
        }

        if (block.Kind is BlockKind.TableHeader or BlockKind.TableRow)
        {
            var pipeIndices = FindTablePipeIndices(line);
            InlineStyleFlags cellStyle = block.Kind == BlockKind.TableHeader
                ? InlineStyleFlags.Bold
                : InlineStyleFlags.None;
            int pos = 0;
            foreach (int pipeIdx in pipeIndices)
            {
                if (pipeIdx > pos)
                {
                    segments.Add(new RenderSegment
                    {
                        SourceStart = pos,
                        SourceLength = pipeIdx - pos,
                        DisplayText = line.Substring(pos, pipeIdx - pos),
                        Style = cellStyle
                    });
                }
                segments.Add(new RenderSegment
                {
                    SourceStart = pipeIdx,
                    SourceLength = 1,
                    DisplayText = "|",
                    Style = InlineStyleFlags.Syntax
                });
                pos = pipeIdx + 1;
            }
            if (pos < line.Length)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = pos,
                    SourceLength = line.Length - pos,
                    DisplayText = line[pos..],
                    Style = cellStyle
                });
            }
            return segments;
        }

        int contentStart = 0;
        InlineStyleFlags baseLineStyle = InlineStyleFlags.None;

        // Handle block prefix
        if (block.Kind == BlockKind.Heading)
        {
            bool revealPrefix = isActiveLine && caretColumn < block.ContentStart;
            if (revealPrefix)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = 0,
                    SourceLength = block.PrefixLength,
                    DisplayText = line[..block.PrefixLength],
                    Style = InlineStyleFlags.Syntax
                });
            }
            contentStart = block.ContentStart;
        }
        else if (block.Kind == BlockKind.BulletList)
        {
            bool revealPrefix = isActiveLine && caretColumn < block.ContentStart;
            if (revealPrefix)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = 0,
                    SourceLength = block.ContentStart,
                    DisplayText = line[..block.ContentStart],
                    Style = InlineStyleFlags.Syntax
                });
            }
            else
            {
                // Live Preview: show clean bullet symbol (・ / • / ◦) in place of "- "
                string bulletSymbol = GetBulletSymbol(block.IndentSpaces);
                segments.Add(new RenderSegment
                {
                    SourceStart = 0,
                    SourceLength = block.ContentStart,
                    DisplayText = bulletSymbol,
                    Style = InlineStyleFlags.Bullet,
                    IsAtomic = true
                });
            }
            contentStart = block.ContentStart;
        }
        else if (block.Kind == BlockKind.TaskList)
        {
            bool revealPrefix = isActiveLine && caretColumn < block.ContentStart;
            if (revealPrefix)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = 0,
                    SourceLength = block.ContentStart,
                    DisplayText = line[..block.ContentStart],
                    Style = InlineStyleFlags.Syntax
                });
            }
            else
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = 0,
                    SourceLength = block.ContentStart,
                    DisplayText = "   ",
                    Style = InlineStyleFlags.Checkbox,
                    IsAtomic = true,
                    IsCheckbox = true,
                    IsChecked = block.IsTaskChecked
                });
            }
            contentStart = block.ContentStart;
            if (block.IsTaskChecked)
            {
                baseLineStyle = InlineStyleFlags.Strikethrough | InlineStyleFlags.Muted;
            }
        }
        else if (block.Kind == BlockKind.OrderedList)
        {
            bool revealPrefix = isActiveLine && caretColumn < block.ContentStart;
            if (revealPrefix)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = 0,
                    SourceLength = block.ContentStart,
                    DisplayText = line[..block.ContentStart],
                    Style = InlineStyleFlags.Syntax
                });
            }
            else
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = 0,
                    SourceLength = block.ContentStart,
                    DisplayText = block.OrderedMarker + " ",
                    Style = InlineStyleFlags.OrderedNumber,
                    IsAtomic = true
                });
            }
            contentStart = block.ContentStart;
        }
        else if (block.Kind == BlockKind.Blockquote)
        {
            if (block.IsCalloutHeader)
            {
                bool hasCustomTitle = block.ContentStart < line.Length;
                bool revealRaw = isActiveLine && (!hasCustomTitle || caretColumn < block.ContentStart);
                if (revealRaw)
                {
                    segments.Add(new RenderSegment
                    {
                        SourceStart = 0,
                        SourceLength = block.ContentStart,
                        DisplayText = line[..block.ContentStart],
                        Style = InlineStyleFlags.Syntax
                    });
                }
                else
                {
                    string displayLabel = hasCustomTitle
                        ? block.CalloutDefaultLabel[..2]
                        : block.CalloutDefaultLabel;
                    segments.Add(new RenderSegment
                    {
                        SourceStart = 0,
                        SourceLength = block.ContentStart,
                        DisplayText = displayLabel,
                        Style = InlineStyleFlags.CalloutTitle | InlineStyleFlags.Bold,
                        IsAtomic = true
                    });
                }
                contentStart = block.ContentStart;
                baseLineStyle = InlineStyleFlags.CalloutTitle | InlineStyleFlags.Bold;
            }
            else
            {
                bool revealPrefix = isActiveLine && caretColumn < block.ContentStart;
                if (revealPrefix)
                {
                    segments.Add(new RenderSegment
                    {
                        SourceStart = 0,
                        SourceLength = block.ContentStart,
                        DisplayText = line[..block.ContentStart],
                        Style = InlineStyleFlags.Syntax
                    });
                }
                contentStart = block.ContentStart;
            }
        }

        // Parse inline spans in content area
        var spans = ParseInlines(line, contentStart);
        int cursor = contentStart;

        foreach (var span in spans)
        {
            if (span.Start > cursor)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = cursor,
                    SourceLength = span.Start - cursor,
                    DisplayText = line.Substring(cursor, span.Start - cursor),
                    Style = baseLineStyle
                });
            }

            bool caretInsideSpan = isActiveLine && caretColumn >= span.Start && caretColumn <= span.End;
            int innerStart = span.Start + span.OpenMarkerLength;
            int innerLength = span.Length - span.OpenMarkerLength - span.CloseMarkerLength;

            if ((span.Style & InlineStyleFlags.Math) != 0 && !caretInsideSpan)
            {
                string latex = line.Substring(innerStart, innerLength).Trim();
                segments.Add(new RenderSegment
                {
                    SourceStart = span.Start,
                    SourceLength = span.Length,
                    DisplayText = latex,
                    Style = span.Style | baseLineStyle,
                    IsAtomic = true,
                    IsMath = true,
                    IsDisplayMath = span.IsDisplayMath,
                    MathLatex = latex
                });
                cursor = span.End;
                continue;
            }

            if (caretInsideSpan)
            {
                // Show opening syntax marker
                segments.Add(new RenderSegment
                {
                    SourceStart = span.Start,
                    SourceLength = span.OpenMarkerLength,
                    DisplayText = line.Substring(span.Start, span.OpenMarkerLength),
                    Style = InlineStyleFlags.Syntax | baseLineStyle
                });
            }

            if (innerLength > 0)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = innerStart,
                    SourceLength = innerLength,
                    DisplayText = line.Substring(innerStart, innerLength),
                    Style = span.Style | baseLineStyle,
                    LinkUrl = span.LinkUrl
                });
            }

            if (caretInsideSpan)
            {
                int closeStart = span.End - span.CloseMarkerLength;
                segments.Add(new RenderSegment
                {
                    SourceStart = closeStart,
                    SourceLength = span.CloseMarkerLength,
                    DisplayText = line.Substring(closeStart, span.CloseMarkerLength),
                    Style = InlineStyleFlags.Syntax | baseLineStyle
                });
            }

            cursor = span.End;
        }

        if (cursor < line.Length)
        {
            segments.Add(new RenderSegment
            {
                SourceStart = cursor,
                SourceLength = line.Length - cursor,
                DisplayText = line[cursor..],
                Style = baseLineStyle
            });
        }

        return segments;
    }

    private static string GetBulletSymbol(int indentSpaces)
    {
        int level = indentSpaces / 2;
        return (level % 3) switch
        {
            0 => "• ",
            1 => "◦ ",
            _ => "▪ "
        };
    }

    public static bool TryParseTableHeaderAndDelimiter(string headerLine, string delimiterLine, out TableAlignment[] alignments)
    {
        alignments = [];
        if (string.IsNullOrWhiteSpace(headerLine) || string.IsNullOrWhiteSpace(delimiterLine))
            return false;
        if (CodeFenceRegex().IsMatch(headerLine) || MathFenceRegex().IsMatch(headerLine) ||
            HeadingRegex().IsMatch(headerLine) || HorizontalRuleRegex().IsMatch(headerLine) ||
            BlockquoteRegex().IsMatch(headerLine))
            return false;

        if (!TrySplitTableRow(headerLine, out var headerCells))
            return false;
        if (!TryParseTableDelimiter(delimiterLine, out alignments))
            return false;

        return headerCells.Count == alignments.Length && alignments.Length > 0;
    }

    public static bool TryParseTableDelimiter(string line, out TableAlignment[] alignments)
    {
        alignments = [];
        if (!TrySplitTableRow(line, out var cells) || cells.Count == 0)
            return false;

        var result = new TableAlignment[cells.Count];
        for (int i = 0; i < cells.Count; i++)
        {
            string s = cells[i].Text;
            if (!TableDelimiterCellRegex().IsMatch(s))
                return false;

            bool leftColon = s.StartsWith(':');
            bool rightColon = s.EndsWith(':');
            result[i] = (leftColon, rightColon) switch
            {
                (true, true) => TableAlignment.Center,
                (false, true) => TableAlignment.Right,
                _ => TableAlignment.Left
            };
        }

        alignments = result;
        return true;
    }

    private static bool CanBeTableBodyRow(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return false;
        if (CodeFenceRegex().IsMatch(line) || MathFenceRegex().IsMatch(line) ||
            HeadingRegex().IsMatch(line) || HorizontalRuleRegex().IsMatch(line) ||
            BlockquoteRegex().IsMatch(line))
            return false;
        return TrySplitTableRow(line, out _);
    }

    public static bool TrySplitTableRow(string line, out List<TableCellSpan> cells)
    {
        cells = [];
        if (string.IsNullOrWhiteSpace(line))
            return false;

        var pipes = FindTablePipeIndices(line);
        if (pipes.Count == 0)
            return false;

        int trimStart = 0;
        while (trimStart < line.Length && char.IsWhiteSpace(line[trimStart])) trimStart++;
        int trimEnd = line.Length;
        while (trimEnd > trimStart && char.IsWhiteSpace(line[trimEnd - 1])) trimEnd--;

        bool hasLeadingPipe = pipes[0] == trimStart;
        bool hasTrailingPipe = pipes[^1] == trimEnd - 1;

        if (hasLeadingPipe && hasTrailingPipe && pipes.Count == 1)
            return false;

        int startPipeIdx = hasLeadingPipe ? 1 : 0;
        int endPipeCount = hasTrailingPipe ? pipes.Count - 1 : pipes.Count;

        int segStart = hasLeadingPipe ? pipes[0] + 1 : trimStart;
        for (int p = startPipeIdx; p < endPipeCount; p++)
        {
            int pipeIdx = pipes[p];
            cells.Add(CreateTableCellSpan(line, segStart, pipeIdx));
            segStart = pipeIdx + 1;
        }

        int finalEnd = hasTrailingPipe ? pipes[^1] : trimEnd;
        cells.Add(CreateTableCellSpan(line, segStart, finalEnd));

        return cells.Count > 0;
    }

    private static TableCellSpan CreateTableCellSpan(string line, int rawStart, int rawEnd)
    {
        int s = rawStart;
        int e = rawEnd;
        while (s < e && char.IsWhiteSpace(line[s])) s++;
        while (e > s && char.IsWhiteSpace(line[e - 1])) e--;

        if (s >= e)
        {
            int anchor = Math.Clamp(rawStart < rawEnd ? rawStart + 1 : rawStart, rawStart, rawEnd);
            return new TableCellSpan(string.Empty, anchor, anchor);
        }

        string raw = line.Substring(s, e - s);
        string text = UnescapeTableCell(raw);
        return new TableCellSpan(text, s, e);
    }

    private static string UnescapeTableCell(string raw)
    {
        if (!raw.Contains("\\|", StringComparison.Ordinal))
            return raw;

        var chars = new List<char>(raw.Length);
        bool inCode = false;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '`')
            {
                inCode = !inCode;
                chars.Add(c);
                continue;
            }
            if (!inCode && c == '\\' && i + 1 < raw.Length && raw[i + 1] == '|')
            {
                chars.Add('|');
                i++;
                continue;
            }
            chars.Add(c);
        }
        return new string(chars.ToArray());
    }

    private static List<int> FindTablePipeIndices(string line)
    {
        var indices = new List<int>();
        bool inCode = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '`')
            {
                inCode = !inCode;
                continue;
            }
            if (!inCode && c == '|' && !IsEscaped(line, i))
            {
                indices.Add(i);
            }
        }
        return indices;
    }

    public static List<RenderSegment> BuildTableCellSegments(string cellText, bool isHeader)
    {
        var segments = new List<RenderSegment>();
        if (string.IsNullOrEmpty(cellText))
            return segments;

        InlineStyleFlags baseStyle = isHeader ? InlineStyleFlags.Bold : InlineStyleFlags.None;
        var spans = ParseInlines(cellText, 0);
        int cursor = 0;

        foreach (var span in spans)
        {
            if (span.Start > cursor)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = cursor,
                    SourceLength = span.Start - cursor,
                    DisplayText = cellText.Substring(cursor, span.Start - cursor),
                    Style = baseStyle
                });
            }

            int innerStart = span.Start + span.OpenMarkerLength;
            int innerLength = span.Length - span.OpenMarkerLength - span.CloseMarkerLength;

            if ((span.Style & InlineStyleFlags.Math) != 0)
            {
                string latex = cellText.Substring(innerStart, innerLength).Trim();
                segments.Add(new RenderSegment
                {
                    SourceStart = span.Start,
                    SourceLength = span.Length,
                    DisplayText = latex,
                    Style = span.Style | baseStyle,
                    IsAtomic = true,
                    IsMath = true,
                    IsDisplayMath = span.IsDisplayMath,
                    MathLatex = latex
                });
            }
            else if (innerLength > 0)
            {
                segments.Add(new RenderSegment
                {
                    SourceStart = innerStart,
                    SourceLength = innerLength,
                    DisplayText = cellText.Substring(innerStart, innerLength),
                    Style = span.Style | baseStyle,
                    LinkUrl = span.LinkUrl
                });
            }

            cursor = span.End;
        }

        if (cursor < cellText.Length)
        {
            segments.Add(new RenderSegment
            {
                SourceStart = cursor,
                SourceLength = cellText.Length - cursor,
                DisplayText = cellText[cursor..],
                Style = baseStyle
            });
        }

        return segments;
    }
}
