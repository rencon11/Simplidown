using System.Drawing;

namespace Simplidown.Editor;

public readonly record struct CalloutPalette(Color Bar, Color Background, Color Title);

public sealed class EditorTheme
{
    public string Name { get; init; } = "Dark";
    public Color WindowBackground { get; init; }
    public Color EditorBackground { get; init; }
    public Color ToolbarBackground { get; init; }
    public Color ToolbarBorder { get; init; }
    public Color TextPrimary { get; init; }
    public Color TextMuted { get; init; }
    public Color SyntaxHidden { get; init; }
    public Color Accent { get; init; }
    public Color AccentSoft { get; init; }
    public Color SelectionBackground { get; init; }
    public Color ActiveLineBackground { get; init; }
    public Color CaretColor { get; init; }
    public Color HeadingColor { get; init; }
    public Color HeadingRuleColor { get; init; }
    public Color BulletColor { get; init; }
    public Color CheckboxBorder { get; init; }
    public Color CheckboxCheckedFill { get; init; }
    public Color CheckboxCheckmark { get; init; }
    public Color CodeBackground { get; init; }
    public Color CodeForeground { get; init; }
    public Color CodeBlockBackground { get; init; }
    public Color CodeBlockBorder { get; init; }
    public Color MathForeground { get; init; }
    public Color MathSourceForeground { get; init; }
    public Color MathBlockBackground { get; init; }
    public Color BlockquoteBar { get; init; }
    public Color BlockquoteBackground { get; init; }
    public Color HorizontalRule { get; init; }
    public Color LinkColor { get; init; }
    public Color HighlightBackground { get; init; }
    public Color HighlightForeground { get; init; }
    public Color TableBorder { get; init; }
    public Color TableHeaderBackground { get; init; }
    public Color TableRowAltBackground { get; init; }
    public Color ScrollbarThumb { get; init; }
    public Color ScrollbarThumbHover { get; init; }

    public CalloutPalette CalloutNote { get; init; }
    public CalloutPalette CalloutTip { get; init; }
    public CalloutPalette CalloutImportant { get; init; }
    public CalloutPalette CalloutWarning { get; init; }
    public CalloutPalette CalloutCaution { get; init; }
    public CalloutPalette CalloutDanger { get; init; }

    public CalloutPalette GetCalloutPalette(CalloutKind kind) => kind switch
    {
        CalloutKind.Note => CalloutNote,
        CalloutKind.Tip => CalloutTip,
        CalloutKind.Important => CalloutImportant,
        CalloutKind.Warning => CalloutWarning,
        CalloutKind.Caution => CalloutCaution,
        CalloutKind.Danger => CalloutDanger,
        _ => new CalloutPalette(BlockquoteBar, BlockquoteBackground, TextPrimary)
    };

    public static EditorTheme Dark { get; } = new()
    {
        Name = "Dark",
        WindowBackground = Color.FromArgb(30, 30, 34),
        EditorBackground = Color.FromArgb(30, 30, 34),
        ToolbarBackground = Color.FromArgb(37, 37, 42),
        ToolbarBorder = Color.FromArgb(54, 54, 62),
        TextPrimary = Color.FromArgb(224, 224, 232),
        TextMuted = Color.FromArgb(142, 144, 158),
        SyntaxHidden = Color.FromArgb(115, 118, 138),
        Accent = Color.FromArgb(167, 139, 250),
        AccentSoft = Color.FromArgb(65, 167, 139, 250),
        SelectionBackground = Color.FromArgb(95, 139, 92, 246),
        ActiveLineBackground = Color.FromArgb(38, 38, 45),
        CaretColor = Color.FromArgb(196, 181, 253),
        HeadingColor = Color.FromArgb(244, 244, 250),
        HeadingRuleColor = Color.FromArgb(56, 56, 66),
        BulletColor = Color.FromArgb(167, 139, 250),
        CheckboxBorder = Color.FromArgb(132, 134, 152),
        CheckboxCheckedFill = Color.FromArgb(139, 92, 246),
        CheckboxCheckmark = Color.FromArgb(255, 255, 255),
        CodeBackground = Color.FromArgb(46, 46, 56),
        CodeForeground = Color.FromArgb(244, 162, 184),
        CodeBlockBackground = Color.FromArgb(24, 24, 28),
        CodeBlockBorder = Color.FromArgb(68, 68, 82),
        MathForeground = Color.FromArgb(236, 236, 244),
        MathSourceForeground = Color.FromArgb(165, 214, 255),
        MathBlockBackground = Color.FromArgb(34, 34, 42),
        BlockquoteBar = Color.FromArgb(139, 92, 246),
        BlockquoteBackground = Color.FromArgb(36, 35, 44),
        HorizontalRule = Color.FromArgb(68, 68, 80),
        LinkColor = Color.FromArgb(125, 211, 252),
        HighlightBackground = Color.FromArgb(110, 234, 179, 8),
        HighlightForeground = Color.FromArgb(254, 249, 195),
        TableBorder = Color.FromArgb(62, 62, 74),
        TableHeaderBackground = Color.FromArgb(40, 40, 48),
        TableRowAltBackground = Color.FromArgb(34, 34, 40),
        ScrollbarThumb = Color.FromArgb(72, 72, 84),
        ScrollbarThumbHover = Color.FromArgb(104, 104, 120),
        CalloutNote = new CalloutPalette(
            Bar: Color.FromArgb(56, 189, 248),
            Background: Color.FromArgb(30, 44, 58),
            Title: Color.FromArgb(125, 211, 252)),
        CalloutTip = new CalloutPalette(
            Bar: Color.FromArgb(52, 211, 153),
            Background: Color.FromArgb(26, 46, 42),
            Title: Color.FromArgb(110, 231, 183)),
        CalloutImportant = new CalloutPalette(
            Bar: Color.FromArgb(167, 139, 250),
            Background: Color.FromArgb(40, 34, 56),
            Title: Color.FromArgb(196, 181, 253)),
        CalloutWarning = new CalloutPalette(
            Bar: Color.FromArgb(250, 204, 21),
            Background: Color.FromArgb(54, 48, 26),
            Title: Color.FromArgb(253, 224, 71)),
        CalloutCaution = new CalloutPalette(
            Bar: Color.FromArgb(245, 180, 20),
            Background: Color.FromArgb(56, 45, 24),
            Title: Color.FromArgb(252, 211, 77)),
        CalloutDanger = new CalloutPalette(
            Bar: Color.FromArgb(248, 113, 113),
            Background: Color.FromArgb(56, 30, 34),
            Title: Color.FromArgb(252, 165, 165)),
    };

    public static EditorTheme Light { get; } = new()
    {
        Name = "Light",
        WindowBackground = Color.FromArgb(252, 252, 253),
        EditorBackground = Color.FromArgb(252, 252, 253),
        ToolbarBackground = Color.FromArgb(244, 244, 247),
        ToolbarBorder = Color.FromArgb(224, 224, 232),
        TextPrimary = Color.FromArgb(32, 34, 42),
        TextMuted = Color.FromArgb(116, 120, 136),
        SyntaxHidden = Color.FromArgb(156, 160, 176),
        Accent = Color.FromArgb(124, 58, 237),
        AccentSoft = Color.FromArgb(45, 124, 58, 237),
        SelectionBackground = Color.FromArgb(75, 124, 58, 237),
        ActiveLineBackground = Color.FromArgb(245, 244, 250),
        CaretColor = Color.FromArgb(109, 40, 217),
        HeadingColor = Color.FromArgb(20, 22, 30),
        HeadingRuleColor = Color.FromArgb(228, 228, 236),
        BulletColor = Color.FromArgb(124, 58, 237),
        CheckboxBorder = Color.FromArgb(148, 152, 168),
        CheckboxCheckedFill = Color.FromArgb(124, 58, 237),
        CheckboxCheckmark = Color.FromArgb(255, 255, 255),
        CodeBackground = Color.FromArgb(238, 238, 245),
        CodeForeground = Color.FromArgb(190, 24, 93),
        CodeBlockBackground = Color.FromArgb(244, 244, 248),
        CodeBlockBorder = Color.FromArgb(212, 212, 224),
        MathForeground = Color.FromArgb(24, 26, 36),
        MathSourceForeground = Color.FromArgb(29, 78, 216),
        MathBlockBackground = Color.FromArgb(245, 246, 252),
        BlockquoteBar = Color.FromArgb(124, 58, 237),
        BlockquoteBackground = Color.FromArgb(246, 244, 252),
        HorizontalRule = Color.FromArgb(216, 216, 226),
        LinkColor = Color.FromArgb(2, 132, 199),
        HighlightBackground = Color.FromArgb(140, 253, 224, 71),
        HighlightForeground = Color.FromArgb(32, 34, 42),
        TableBorder = Color.FromArgb(216, 218, 228),
        TableHeaderBackground = Color.FromArgb(242, 243, 248),
        TableRowAltBackground = Color.FromArgb(248, 248, 251),
        ScrollbarThumb = Color.FromArgb(196, 196, 208),
        ScrollbarThumbHover = Color.FromArgb(156, 156, 172),
        CalloutNote = new CalloutPalette(
            Bar: Color.FromArgb(2, 132, 199),
            Background: Color.FromArgb(236, 246, 254),
            Title: Color.FromArgb(3, 105, 161)),
        CalloutTip = new CalloutPalette(
            Bar: Color.FromArgb(5, 150, 105),
            Background: Color.FromArgb(236, 252, 245),
            Title: Color.FromArgb(4, 120, 87)),
        CalloutImportant = new CalloutPalette(
            Bar: Color.FromArgb(124, 58, 237),
            Background: Color.FromArgb(245, 240, 255),
            Title: Color.FromArgb(109, 40, 217)),
        CalloutWarning = new CalloutPalette(
            Bar: Color.FromArgb(202, 138, 4),
            Background: Color.FromArgb(254, 250, 232),
            Title: Color.FromArgb(161, 98, 7)),
        CalloutCaution = new CalloutPalette(
            Bar: Color.FromArgb(217, 130, 6),
            Background: Color.FromArgb(254, 247, 224),
            Title: Color.FromArgb(180, 96, 6)),
        CalloutDanger = new CalloutPalette(
            Bar: Color.FromArgb(220, 38, 38),
            Background: Color.FromArgb(254, 242, 242),
            Title: Color.FromArgb(185, 28, 28)),
    };
}
