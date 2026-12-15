using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text;

namespace Simplidown.Editor;

/// <summary>
/// Lightweight, zero-dependency LaTeX math parser, box layout engine, and GDI+ renderer.
/// Supports fractions, scripts, roots, Greek letters, operators, functions, accents,
/// stretchable delimiters, font variants, binomials, and matrix/cases environments.
/// </summary>
public static class LatexMathRenderer
{
    private static readonly string MathSerifFont = PickMathFont("Cambria Math", "Times New Roman", "Georgia", "Yu Mincho");
    private static readonly string MathSansFont = PickMathFont("Segoe UI", "Yu Gothic UI", "Arial");
    private static readonly string MathMonoFont = PickMathFont("Cascadia Mono", "Consolas", "Courier New");

    private static readonly Dictionary<(string Family, int SizeTenths, FontStyle Style), Font> FontCache = new();
    private static readonly Dictionary<(string Latex, int SizeTenths, bool IsDisplay), MathBox> LayoutCache = new();
    private const int MaxLayoutCacheEntries = 256;

    private static readonly StringFormat TypographicFormat = CreateTypographicFormat();

    private static StringFormat CreateTypographicFormat()
    {
        var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
        sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        return sf;
    }

    private static string PickMathFont(params string[] candidates)
    {
        try
        {
            using var installed = new InstalledFontCollection();
            var names = new HashSet<string>(installed.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            foreach (string c in candidates)
            {
                if (names.Contains(c))
                    return c;
            }
        }
        catch
        {
            // Fallback below
        }
        return SystemFonts.DefaultFont.FontFamily.Name;
    }

    public static void ClearCache()
    {
        LayoutCache.Clear();
    }

    private static Font GetMathFont(string family, float sizePt, FontStyle style)
    {
        float clamped = Math.Clamp(sizePt, 6.5f, 48f);
        int tenths = (int)MathF.Round(clamped * 10f);
        var key = (family, tenths, style);
        if (FontCache.TryGetValue(key, out var cached))
            return cached;

        var font = new Font(family, tenths / 10f, style, GraphicsUnit.Point);
        FontCache[key] = font;
        return font;
    }

    private static (float Ascent, float Descent) GetFontMetricsPx(Graphics g, Font font)
    {
        var family = font.FontFamily;
        var style = font.Style;
        if (!family.IsStyleAvailable(style))
            style = FontStyle.Regular;

        float emHeight = Math.Max(1, family.GetEmHeight(style));
        float cellAscent = family.GetCellAscent(style);
        float cellDescent = family.GetCellDescent(style);
        float sizePx = font.SizeInPoints * g.DpiY / 72f;

        float ascent = sizePx * (cellAscent / emHeight);
        float descent = sizePx * (cellDescent / emHeight);
        return (ascent, descent);
    }

    private static float MeasureWidth(Graphics g, string text, Font font)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        SizeF size = g.MeasureString(text, font, PointF.Empty, TypographicFormat);
        return size.Width;
    }

    // --- Public API ---

    public sealed class MathBox
    {
        public float Width { get; set; }
        public float Ascent { get; set; }
        public float Descent { get; set; }
        public float Height => Ascent + Descent;
        internal Action<Graphics, float, float, Color>? Drawer { get; set; }
    }

    public static MathBox Layout(Graphics g, string latex, float baseFontSizePt, bool isDisplay)
    {
        int tenths = (int)MathF.Round(baseFontSizePt * 10f);
        var key = (latex, tenths, isDisplay);
        if (LayoutCache.TryGetValue(key, out var cached))
            return cached;

        if (LayoutCache.Count >= MaxLayoutCacheEntries)
            LayoutCache.Clear();

        MathNode ast;
        try
        {
            var parser = new LatexParser(latex);
            ast = parser.ParseAll();
        }
        catch
        {
            ast = new TextNode(latex, MathAtomKind.Text);
        }

        var ctx = new LayoutContext(g, g.DpiY, baseFontSizePt, isDisplay, MathFontVariant.Default);
        MathBox box = LayoutNode(ast, ctx);

        // Ensure sensible minimum height for empty math
        if (box.Height < 1f)
        {
            var f = GetMathFont(MathSerifFont, baseFontSizePt, FontStyle.Regular);
            var (asc, desc) = GetFontMetricsPx(g, f);
            box.Ascent = asc;
            box.Descent = desc;
            box.Width = Math.Max(box.Width, 6f);
        }

        LayoutCache[key] = box;
        return box;
    }

    public static void Draw(Graphics g, MathBox box, float x, float baselineY, Color color)
    {
        if (box.Drawer == null) return;

        var prevSmooth = g.SmoothingMode;
        var prevText = g.TextRenderingHint;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        try
        {
            box.Drawer(g, x, baselineY, color);
        }
        finally
        {
            g.SmoothingMode = prevSmooth;
            g.TextRenderingHint = prevText;
        }
    }

    // --- AST Nodes ---

    private enum MathAtomKind
    {
        Variable,
        Number,
        BinaryOp,
        RelOp,
        OpenDelim,
        CloseDelim,
        Punct,
        LargeOp,
        Function,
        Text,
        Space,
        Symbol
    }

    private enum MathFontVariant
    {
        Default,
        Roman,
        Bold,
        Italic,
        Blackboard,
        Calligraphic,
        Sans,
        Mono
    }

    private abstract record MathNode;
    private sealed record RowNode(List<MathNode> Items) : MathNode;
    private sealed record TextNode(string Text, MathAtomKind Kind, float SpaceEm = 0f) : MathNode;
    private sealed record FracNode(MathNode Numerator, MathNode Denominator, bool HasBar = true, bool? ForceDisplay = null) : MathNode;
    private sealed record SqrtNode(MathNode Radicand, MathNode? Degree = null) : MathNode;
    private sealed record ScriptNode(MathNode Base, MathNode? Sub, MathNode? Sup, bool LimitsMode) : MathNode;
    private sealed record DelimitedNode(string Left, MathNode Body, string Right) : MathNode;
    private sealed record AccentNode(MathNode Body, string Accent) : MathNode;
    private sealed record StyledNode(MathNode Body, MathFontVariant Variant) : MathNode;
    private sealed record MatrixNode(List<List<MathNode>> Rows, string EnvName) : MathNode;

    // --- Layout Engine ---

    private readonly record struct LayoutContext(Graphics Graphics, float DpiY, float FontSizePt, bool IsDisplay, MathFontVariant Variant)
    {
        public float SizePx => FontSizePt * DpiY / 72f;
        public float MathAxis => SizePx * 0.28f;
        public float RuleThickness => Math.Max(1.0f, SizePx * 0.06f);

        public LayoutContext ScriptContext() => this with
        {
            FontSizePt = Math.Max(6.5f, FontSizePt * 0.70f),
            IsDisplay = false
        };

        public LayoutContext FractionContext(bool? forceDisplay)
        {
            bool display = forceDisplay ?? IsDisplay;
            float scale = display ? 0.86f : 0.74f;
            return this with
            {
                FontSizePt = Math.Max(6.5f, FontSizePt * scale),
                IsDisplay = false
            };
        }
    }

    private static MathBox LayoutNode(MathNode node, LayoutContext ctx)
    {
        return node switch
        {
            RowNode row => LayoutRow(row, ctx),
            TextNode text => LayoutText(text, ctx),
            FracNode frac => LayoutFrac(frac, ctx),
            SqrtNode sqrt => LayoutSqrt(sqrt, ctx),
            ScriptNode script => LayoutScript(script, ctx),
            DelimitedNode delim => LayoutDelimited(delim, ctx),
            AccentNode accent => LayoutAccent(accent, ctx),
            StyledNode styled => LayoutNode(styled.Body, ctx with { Variant = styled.Variant }),
            MatrixNode matrix => LayoutMatrix(matrix, ctx),
            _ => new MathBox()
        };
    }

    private static MathBox LayoutRow(RowNode row, LayoutContext ctx)
    {
        if (row.Items.Count == 0)
            return new MathBox();

        var placements = new List<(float X, MathBox Box)>(row.Items.Count);
        float x = 0f;
        float maxAscent = 0f;
        float maxDescent = 0f;

        MathAtomKind? prevKind = null;
        float thinSpace = ctx.SizePx * 0.14f;
        float medSpace = ctx.SizePx * 0.22f;
        float thickSpace = ctx.SizePx * 0.28f;

        for (int i = 0; i < row.Items.Count; i++)
        {
            MathNode item = row.Items[i];
            MathAtomKind curKind = GetEffectiveKind(item);

            // Context-sensitive math spacing
            if (i > 0 && prevKind.HasValue)
            {
                float gap = ComputeSpacing(prevKind.Value, curKind, thinSpace, medSpace, thickSpace);
                x += gap;
            }

            // Treat leading +/- or +/- after operator/open-delim as unary (no trailing medSpace)
            bool isUnarySign = item is TextNode tn && tn.Kind == MathAtomKind.BinaryOp &&
                               (tn.Text == "+" || tn.Text == "−" || tn.Text == "-" || tn.Text == "±") &&
                               (i == 0 || prevKind is MathAtomKind.OpenDelim or MathAtomKind.BinaryOp or MathAtomKind.RelOp or MathAtomKind.Punct);

            MathBox child = LayoutNode(item, ctx);
            placements.Add((x, child));
            x += child.Width;

            maxAscent = Math.Max(maxAscent, child.Ascent);
            maxDescent = Math.Max(maxDescent, child.Descent);

            prevKind = isUnarySign ? MathAtomKind.OpenDelim : curKind;
        }

        return new MathBox
        {
            Width = x,
            Ascent = maxAscent,
            Descent = maxDescent,
            Drawer = (g, bx, by, color) =>
            {
                foreach (var (cx, child) in placements)
                {
                    child.Drawer?.Invoke(g, bx + cx, by, color);
                }
            }
        };
    }

    private static MathAtomKind GetEffectiveKind(MathNode node) => node switch
    {
        TextNode t => t.Kind,
        ScriptNode s => GetEffectiveKind(s.Base),
        StyledNode s => GetEffectiveKind(s.Body),
        DelimitedNode => MathAtomKind.Symbol,
        _ => MathAtomKind.Variable
    };

    private static float ComputeSpacing(MathAtomKind prev, MathAtomKind cur, float thin, float med, float thick)
    {
        if (prev == MathAtomKind.Space || cur == MathAtomKind.Space) return 0f;
        if (prev == MathAtomKind.OpenDelim || cur == MathAtomKind.CloseDelim) return 0f;
        if (prev == MathAtomKind.RelOp || cur == MathAtomKind.RelOp) return thick;
        if (prev == MathAtomKind.BinaryOp || cur == MathAtomKind.BinaryOp) return med;
        if (prev == MathAtomKind.Punct) return thin;
        if (prev == MathAtomKind.LargeOp && cur != MathAtomKind.CloseDelim) return thin;
        if (prev == MathAtomKind.Function && cur is MathAtomKind.Variable or MathAtomKind.Number or MathAtomKind.Symbol) return thin;
        return 0f;
    }

    private static MathBox LayoutText(TextNode node, LayoutContext ctx)
    {
        if (node.Kind == MathAtomKind.Space)
        {
            return new MathBox
            {
                Width = Math.Max(0f, node.SpaceEm * ctx.SizePx),
                Ascent = 0f,
                Descent = 0f
            };
        }

        string display = node.Text;
        if (ctx.Variant == MathFontVariant.Blackboard)
            display = MapBlackboard(display);
        else if (ctx.Variant == MathFontVariant.Calligraphic)
            display = MapCalligraphic(display);

        string family = ctx.Variant switch
        {
            MathFontVariant.Sans => MathSansFont,
            MathFontVariant.Mono => MathMonoFont,
            _ => MathSerifFont
        };

        FontStyle style = FontStyle.Regular;
        if (ctx.Variant == MathFontVariant.Bold)
        {
            style = FontStyle.Bold;
        }
        else if (ctx.Variant == MathFontVariant.Italic)
        {
            style = FontStyle.Italic;
        }
        else if (ctx.Variant == MathFontVariant.Default)
        {
            if (node.Kind == MathAtomKind.Variable && ShouldItalicize(display))
                style = FontStyle.Italic;
        }

        float sizePt = ctx.FontSizePt;
        if (node.Kind == MathAtomKind.LargeOp)
        {
            sizePt = ctx.IsDisplay ? ctx.FontSizePt * 1.55f : ctx.FontSizePt * 1.18f;
        }

        Font font = GetMathFont(family, sizePt, style);
        var (ascent, descent) = GetFontMetricsPx(ctx.Graphics, font);
        float width = MeasureWidth(ctx.Graphics, display, font);

        // Slight italic correction so italic letters don't collide with following symbols
        float italicPad = (style & FontStyle.Italic) != 0 ? ctx.SizePx * 0.06f : 0f;

        float verticalShift = 0f;
        if (node.Kind == MathAtomKind.LargeOp)
        {
            // Center large operator on the math axis
            float glyphCenterFromTop = (ascent + descent) * 0.5f;
            float targetCenterFromBaseline = ctx.MathAxis;
            float newAscent = glyphCenterFromTop + targetCenterFromBaseline;
            float newDescent = (ascent + descent) - newAscent;
            verticalShift = ascent - newAscent;
            ascent = newAscent;
            descent = Math.Max(descent, newDescent);
        }

        return new MathBox
        {
            Width = width + italicPad,
            Ascent = ascent,
            Descent = descent,
            Drawer = (g, bx, by, color) =>
            {
                using var brush = new SolidBrush(color);
                float drawTop = by - ascent + verticalShift;
                g.DrawString(display, font, brush, new PointF(bx, drawTop), TypographicFormat);
            }
        };
    }

    private static bool ShouldItalicize(string text)
    {
        if (text.Length != 1) return false;
        char c = text[0];
        // ASCII letters and lowercase Greek letters are italicized in standard TeX math
        if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) return true;
        if (c >= '\u03B1' && c <= '\u03C9') return true; // α-ω
        if (c is '\u03B5' or '\u03D1' or '\u03D5' or '\u03F0' or '\u03F1' or '\u03F5') return true;
        return false;
    }

    private static MathBox LayoutFrac(FracNode frac, LayoutContext ctx)
    {
        var childCtx = ctx.FractionContext(frac.ForceDisplay);
        MathBox num = LayoutNode(frac.Numerator, childCtx);
        MathBox den = LayoutNode(frac.Denominator, childCtx);

        float padX = ctx.SizePx * 0.14f;
        float barWidth = Math.Max(num.Width, den.Width) + padX * 2f;
        float gap = Math.Max(1.5f, ctx.SizePx * 0.12f);
        float ruleThickness = frac.HasBar ? ctx.RuleThickness : 0f;
        float axis = ctx.MathAxis;

        float numX = (barWidth - num.Width) * 0.5f;
        float denX = (barWidth - den.Width) * 0.5f;

        // Position numerator above the bar and denominator below the bar
        float numBaselineOffsetAboveMain = axis + ruleThickness * 0.5f + gap + num.Descent;
        float denBaselineOffsetBelowMain = -axis + ruleThickness * 0.5f + gap + den.Ascent;

        float totalAscent = numBaselineOffsetAboveMain + num.Ascent;
        float totalDescent = Math.Max(0f, denBaselineOffsetBelowMain + den.Descent);

        float sideMargin = ctx.SizePx * 0.08f;

        return new MathBox
        {
            Width = barWidth + sideMargin * 2f,
            Ascent = totalAscent,
            Descent = totalDescent,
            Drawer = (g, bx, by, color) =>
            {
                float startX = bx + sideMargin;
                float barY = by - axis;

                num.Drawer?.Invoke(g, startX + numX, by - numBaselineOffsetAboveMain, color);
                den.Drawer?.Invoke(g, startX + denX, by + denBaselineOffsetBelowMain, color);

                if (frac.HasBar)
                {
                    using var pen = new Pen(color, ruleThickness);
                    g.DrawLine(pen, startX, barY, startX + barWidth, barY);
                }
            }
        };
    }

    private static MathBox LayoutSqrt(SqrtNode sqrt, LayoutContext ctx)
    {
        MathBox body = LayoutNode(sqrt.Radicand, ctx);
        float rule = ctx.RuleThickness;
        float topGap = Math.Max(2.0f, ctx.SizePx * 0.14f);
        float bodyPadRight = ctx.SizePx * 0.10f;

        float contentHeight = Math.Max(body.Height, ctx.SizePx * 0.9f);
        float radicalWidth = Math.Max(ctx.SizePx * 0.52f, contentHeight * 0.30f);
        radicalWidth = Math.Min(radicalWidth, ctx.SizePx * 0.95f);

        MathBox? degreeBox = null;
        float degreeExtraLeft = 0f;
        if (sqrt.Degree != null)
        {
            var degCtx = ctx with { FontSizePt = Math.Max(6.5f, ctx.FontSizePt * 0.58f), IsDisplay = false };
            degreeBox = LayoutNode(sqrt.Degree, degCtx);
            degreeExtraLeft = Math.Max(0f, degreeBox.Width - radicalWidth * 0.42f);
        }

        float totalAscent = body.Ascent + topGap + rule;
        float totalDescent = body.Descent + 1f;
        float totalWidth = degreeExtraLeft + radicalWidth + body.Width + bodyPadRight;

        if (degreeBox != null)
        {
            float degTopAboveBaseline = totalAscent * 0.42f + degreeBox.Height;
            totalAscent = Math.Max(totalAscent, degTopAboveBaseline);
        }

        float sizePx = ctx.SizePx;
        float hookDip = sizePx * 0.06f;
        float degLift = sizePx * 0.14f;

        return new MathBox
        {
            Width = totalWidth,
            Ascent = totalAscent,
            Descent = totalDescent,
            Drawer = (g, bx, by, color) =>
            {
                float radLeft = bx + degreeExtraLeft;
                float topY = by - (body.Ascent + topGap);
                float bottomY = by + body.Descent;
                float midY = topY + (bottomY - topY) * 0.58f;

                float x0 = radLeft;
                float x1 = radLeft + radicalWidth * 0.22f;
                float x2 = radLeft + radicalWidth * 0.46f;
                float x3 = radLeft + radicalWidth;
                float x4 = x3 + body.Width + bodyPadRight;

                using var pen = new Pen(color, rule)
                {
                    LineJoin = LineJoin.Miter,
                    StartCap = LineCap.Flat,
                    EndCap = LineCap.Flat
                };

                // Radical checkmark + overbar
                g.DrawLines(pen, [
                    new PointF(x0, midY),
                    new PointF(x1, midY - hookDip),
                    new PointF(x2, bottomY - rule * 0.5f),
                    new PointF(x3, topY),
                    new PointF(x4, topY)
                ]);

                // Optional n-th root degree
                if (degreeBox != null)
                {
                    float degX = radLeft + radicalWidth * 0.44f - degreeBox.Width;
                    float degBaseY = midY - degLift - degreeBox.Descent;
                    degreeBox.Drawer?.Invoke(g, degX, degBaseY, color);
                }

                body.Drawer?.Invoke(g, x3, by, color);
            }
        };
    }

    private static MathBox LayoutScript(ScriptNode script, LayoutContext ctx)
    {
        MathBox baseBox = LayoutNode(script.Base, ctx);
        var scriptCtx = ctx.ScriptContext();
        MathBox? subBox = script.Sub != null ? LayoutNode(script.Sub, scriptCtx) : null;
        MathBox? supBox = script.Sup != null ? LayoutNode(script.Sup, scriptCtx) : null;

        bool useLimits = script.LimitsMode && ctx.IsDisplay;

        if (useLimits)
        {
            float maxW = baseBox.Width;
            if (subBox != null) maxW = Math.Max(maxW, subBox.Width);
            if (supBox != null) maxW = Math.Max(maxW, supBox.Width);

            float gap = Math.Max(1.5f, ctx.SizePx * 0.10f);
            float baseX = (maxW - baseBox.Width) * 0.5f;

            float ascent = baseBox.Ascent;
            float supBaseOffset = 0f;
            if (supBox != null)
            {
                supBaseOffset = baseBox.Ascent + gap + supBox.Descent;
                ascent = supBaseOffset + supBox.Ascent;
            }

            float descent = baseBox.Descent;
            float subBaseOffset = 0f;
            if (subBox != null)
            {
                subBaseOffset = baseBox.Descent + gap + subBox.Ascent;
                descent = subBaseOffset + subBox.Descent;
            }

            return new MathBox
            {
                Width = maxW,
                Ascent = ascent,
                Descent = descent,
                Drawer = (g, bx, by, color) =>
                {
                    baseBox.Drawer?.Invoke(g, bx + baseX, by, color);
                    if (supBox != null)
                    {
                        float sx = (maxW - supBox.Width) * 0.5f;
                        supBox.Drawer?.Invoke(g, bx + sx, by - supBaseOffset, color);
                    }
                    if (subBox != null)
                    {
                        float sx = (maxW - subBox.Width) * 0.5f;
                        subBox.Drawer?.Invoke(g, bx + sx, by + subBaseOffset, color);
                    }
                }
            };
        }

        // Standard right-side super/subscripts
        float scriptX = baseBox.Width + ctx.SizePx * 0.03f;
        float supShift = Math.Max(baseBox.Ascent * 0.45f, ctx.SizePx * 0.36f);
        float subShift = Math.Max(baseBox.Descent + ctx.SizePx * 0.18f, ctx.SizePx * 0.24f);

        // Prevent overlap between super and sub when both are present
        if (supBox != null && subBox != null)
        {
            float supBottom = -supShift + supBox.Descent;
            float subTop = subShift - subBox.Ascent;
            float minGap = ctx.SizePx * 0.08f;
            if (supBottom + minGap > subTop)
            {
                float adjust = (supBottom + minGap - subTop) * 0.5f;
                supShift += adjust;
                subShift += adjust;
            }
        }

        float scriptW = Math.Max(supBox?.Width ?? 0f, subBox?.Width ?? 0f);
        float totalAscent = baseBox.Ascent;
        float totalDescent = baseBox.Descent;

        if (supBox != null)
            totalAscent = Math.Max(totalAscent, supShift + supBox.Ascent);
        if (subBox != null)
            totalDescent = Math.Max(totalDescent, subShift + subBox.Descent);

        return new MathBox
        {
            Width = scriptX + scriptW,
            Ascent = totalAscent,
            Descent = totalDescent,
            Drawer = (g, bx, by, color) =>
            {
                baseBox.Drawer?.Invoke(g, bx, by, color);
                supBox?.Drawer?.Invoke(g, bx + scriptX, by - supShift, color);
                subBox?.Drawer?.Invoke(g, bx + scriptX, by + subShift, color);
            }
        };
    }

    private static MathBox LayoutDelimited(DelimitedNode node, LayoutContext ctx)
    {
        MathBox body = LayoutNode(node.Body, ctx);
        float padV = ctx.SizePx * 0.08f;
        float delimAscent = Math.Max(body.Ascent + padV, ctx.SizePx * 0.72f);
        float delimDescent = Math.Max(body.Descent + padV, ctx.SizePx * 0.22f);
        float delimHeight = delimAscent + delimDescent;

        float leftW = MeasureDelimiterWidth(node.Left, delimHeight, ctx);
        float rightW = MeasureDelimiterWidth(node.Right, delimHeight, ctx);
        float innerGap = ctx.SizePx * 0.08f;

        float bodyX = leftW + (leftW > 0 ? innerGap : 0f);
        float rightX = bodyX + body.Width + (rightW > 0 ? innerGap : 0f);
        float totalW = rightX + rightW;

        float ruleThickness = ctx.RuleThickness;
        float fontSizePt = ctx.FontSizePt;

        return new MathBox
        {
            Width = totalW,
            Ascent = delimAscent,
            Descent = delimDescent,
            Drawer = (g, bx, by, color) =>
            {
                float topY = by - delimAscent;
                if (leftW > 0)
                    DrawDelimiter(g, node.Left, bx, topY, leftW, delimHeight, color, ruleThickness, fontSizePt);
                body.Drawer?.Invoke(g, bx + bodyX, by, color);
                if (rightW > 0)
                    DrawDelimiter(g, node.Right, bx + rightX, topY, rightW, delimHeight, color, ruleThickness, fontSizePt);
            }
        };
    }

    private static float MeasureDelimiterWidth(string delim, float height, LayoutContext ctx)
    {
        if (string.IsNullOrEmpty(delim) || delim == ".") return 0f;
        float baseW = ctx.SizePx * 0.36f;
        return delim switch
        {
            "||" or "‖" => baseW * 1.15f,
            "{" or "}" => Math.Min(ctx.SizePx * 0.65f, Math.Max(baseW * 1.1f, height * 0.22f)),
            _ => Math.Min(ctx.SizePx * 0.55f, Math.Max(baseW, height * 0.18f))
        };
    }

    private static void DrawDelimiter(Graphics g, string delim, float x, float topY, float width, float height, Color color, float ruleThickness, float fontSizePt)
    {
        float stroke = Math.Max(1.1f, ruleThickness * 1.1f);
        using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float bottomY = topY + height;
        float midY = topY + height * 0.5f;

        switch (delim)
        {
            case "(":
                g.DrawBezier(pen,
                    new PointF(x + width * 0.82f, topY + 1f),
                    new PointF(x + width * 0.15f, topY + height * 0.25f),
                    new PointF(x + width * 0.15f, bottomY - height * 0.25f),
                    new PointF(x + width * 0.82f, bottomY - 1f));
                break;

            case ")":
                g.DrawBezier(pen,
                    new PointF(x + width * 0.18f, topY + 1f),
                    new PointF(x + width * 0.85f, topY + height * 0.25f),
                    new PointF(x + width * 0.85f, bottomY - height * 0.25f),
                    new PointF(x + width * 0.18f, bottomY - 1f));
                break;

            case "[":
                g.DrawLines(pen, [
                    new PointF(x + width * 0.82f, topY + 1f),
                    new PointF(x + width * 0.28f, topY + 1f),
                    new PointF(x + width * 0.28f, bottomY - 1f),
                    new PointF(x + width * 0.82f, bottomY - 1f)
                ]);
                break;

            case "]":
                g.DrawLines(pen, [
                    new PointF(x + width * 0.18f, topY + 1f),
                    new PointF(x + width * 0.72f, topY + 1f),
                    new PointF(x + width * 0.72f, bottomY - 1f),
                    new PointF(x + width * 0.18f, bottomY - 1f)
                ]);
                break;

            case "{":
                using (var path = new GraphicsPath())
                {
                    float rx = x + width * 0.85f;
                    float mx = x + width * 0.45f;
                    float lx = x + width * 0.12f;
                    path.AddBezier(rx, topY + 1f, mx, topY + 1f, mx, midY - height * 0.08f, lx, midY);
                    path.AddBezier(lx, midY, mx, midY + height * 0.08f, mx, bottomY - 1f, rx, bottomY - 1f);
                    g.DrawPath(pen, path);
                }
                break;

            case "}":
                using (var path = new GraphicsPath())
                {
                    float lx = x + width * 0.15f;
                    float mx = x + width * 0.55f;
                    float rx = x + width * 0.88f;
                    path.AddBezier(lx, topY + 1f, mx, topY + 1f, mx, midY - height * 0.08f, rx, midY);
                    path.AddBezier(rx, midY, mx, midY + height * 0.08f, mx, bottomY - 1f, lx, bottomY - 1f);
                    g.DrawPath(pen, path);
                }
                break;

            case "|":
                g.DrawLine(pen, x + width * 0.5f, topY + 1f, x + width * 0.5f, bottomY - 1f);
                break;

            case "||":
            case "‖":
                g.DrawLine(pen, x + width * 0.32f, topY + 1f, x + width * 0.32f, bottomY - 1f);
                g.DrawLine(pen, x + width * 0.68f, topY + 1f, x + width * 0.68f, bottomY - 1f);
                break;

            case "⟨":
                g.DrawLines(pen, [
                    new PointF(x + width * 0.85f, topY + 1f),
                    new PointF(x + width * 0.20f, midY),
                    new PointF(x + width * 0.85f, bottomY - 1f)
                ]);
                break;

            case "⟩":
                g.DrawLines(pen, [
                    new PointF(x + width * 0.15f, topY + 1f),
                    new PointF(x + width * 0.80f, midY),
                    new PointF(x + width * 0.15f, bottomY - 1f)
                ]);
                break;

            default:
                var f = GetMathFont(MathSerifFont, fontSizePt, FontStyle.Regular);
                using (var brush = new SolidBrush(color))
                {
                    g.DrawString(delim, f, brush, new PointF(x, topY), TypographicFormat);
                }
                break;
        }
    }

    private static MathBox LayoutAccent(AccentNode node, LayoutContext ctx)
    {
        MathBox body = LayoutNode(node.Body, ctx);
        float rule = ctx.RuleThickness;
        float gap = Math.Max(1.5f, ctx.SizePx * 0.10f);

        if (node.Accent == "underline")
        {
            return new MathBox
            {
                Width = body.Width,
                Ascent = body.Ascent,
                Descent = body.Descent + gap + rule,
                Drawer = (g, bx, by, color) =>
                {
                    body.Drawer?.Invoke(g, bx, by, color);
                    using var pen = new Pen(color, rule);
                    float y = by + body.Descent + gap;
                    g.DrawLine(pen, bx, y, bx + body.Width, y);
                }
            };
        }

        if (node.Accent is "overline" or "bar")
        {
            return new MathBox
            {
                Width = body.Width,
                Ascent = body.Ascent + gap + rule,
                Descent = body.Descent,
                Drawer = (g, bx, by, color) =>
                {
                    body.Drawer?.Invoke(g, bx, by, color);
                    using var pen = new Pen(color, rule);
                    float y = by - body.Ascent - gap;
                    g.DrawLine(pen, bx, y, bx + body.Width, y);
                }
            };
        }

        if (node.Accent == "vec")
        {
            float arrowH = Math.Max(3f, ctx.SizePx * 0.22f);
            return new MathBox
            {
                Width = body.Width,
                Ascent = body.Ascent + gap + arrowH,
                Descent = body.Descent,
                Drawer = (g, bx, by, color) =>
                {
                    body.Drawer?.Invoke(g, bx, by, color);
                    using var pen = new Pen(color, rule);
                    float y = by - body.Ascent - gap - arrowH * 0.4f;
                    float x1 = bx + 1f;
                    float x2 = bx + Math.Max(body.Width - 1f, 6f);
                    g.DrawLine(pen, x1, y, x2, y);
                    g.DrawLine(pen, x2 - arrowH * 0.55f, y - arrowH * 0.4f, x2, y);
                    g.DrawLine(pen, x2 - arrowH * 0.55f, y + arrowH * 0.4f, x2, y);
                }
            };
        }

        string mark = node.Accent switch
        {
            "hat" or "widehat" => "^",
            "tilde" or "widetilde" => "~",
            "dot" => "·",
            "ddot" => "¨",
            _ => "^"
        };

        Font markFont = GetMathFont(MathSerifFont, Math.Max(7f, ctx.FontSizePt * 0.85f), FontStyle.Regular);
        float markW = MeasureWidth(ctx.Graphics, mark, markFont);
        float extraH = ctx.SizePx * 0.24f;

        return new MathBox
        {
            Width = Math.Max(body.Width, markW),
            Ascent = body.Ascent + extraH,
            Descent = body.Descent,
            Drawer = (g, bx, by, color) =>
            {
                float bodyX = bx + (Math.Max(body.Width, markW) - body.Width) * 0.5f;
                body.Drawer?.Invoke(g, bodyX, by, color);
                float markX = bx + (Math.Max(body.Width, markW) - markW) * 0.5f;
                using var brush = new SolidBrush(color);
                g.DrawString(mark, markFont, brush, new PointF(markX, by - body.Ascent - extraH * 1.15f), TypographicFormat);
            }
        };
    }

    private static MathBox LayoutMatrix(MatrixNode node, LayoutContext ctx)
    {
        if (node.Rows.Count == 0)
            return new MathBox();

        int colCount = node.Rows.Max(r => r.Count);
        var cellBoxes = new MathBox[node.Rows.Count, colCount];
        var colWidths = new float[colCount];
        var rowAscents = new float[node.Rows.Count];
        var rowDescents = new float[node.Rows.Count];

        var cellCtx = ctx with { IsDisplay = false };

        for (int r = 0; r < node.Rows.Count; r++)
        {
            for (int c = 0; c < colCount; c++)
            {
                MathBox cell = c < node.Rows[r].Count
                    ? LayoutNode(node.Rows[r][c], cellCtx)
                    : new MathBox();
                cellBoxes[r, c] = cell;
                colWidths[c] = Math.Max(colWidths[c], cell.Width);
                rowAscents[r] = Math.Max(rowAscents[r], Math.Max(cell.Ascent, ctx.SizePx * 0.65f));
                rowDescents[r] = Math.Max(rowDescents[r], Math.Max(cell.Descent, ctx.SizePx * 0.20f));
            }
        }

        float colGap = ctx.SizePx * 0.65f;
        float rowGap = ctx.SizePx * 0.30f;

        float totalW = colWidths.Sum() + Math.Max(0, colCount - 1) * colGap;
        float totalH = 0f;
        for (int r = 0; r < node.Rows.Count; r++)
        {
            totalH += rowAscents[r] + rowDescents[r];
            if (r < node.Rows.Count - 1) totalH += rowGap;
        }

        // Center matrix vertically on math axis
        float ascent = totalH * 0.5f + ctx.MathAxis;
        float descent = totalH - ascent;
        bool leftAlign = node.EnvName is "cases" or "aligned" or "align" or "align*";

        var gridBox = new MathBox
        {
            Width = totalW,
            Ascent = ascent,
            Descent = descent,
            Drawer = (g, bx, by, color) =>
            {
                float curY = by - ascent;
                for (int r = 0; r < node.Rows.Count; r++)
                {
                    float rowBaselineY = curY + rowAscents[r];
                    float curX = bx;
                    for (int c = 0; c < colCount; c++)
                    {
                        var cell = cellBoxes[r, c];
                        float cellX = leftAlign ? curX : curX + (colWidths[c] - cell.Width) * 0.5f;
                        cell.Drawer?.Invoke(g, cellX, rowBaselineY, color);
                        curX += colWidths[c] + colGap;
                    }
                    curY += rowAscents[r] + rowDescents[r] + rowGap;
                }
            }
        };

        var (leftDelim, rightDelim) = node.EnvName switch
        {
            "pmatrix" => ("(", ")"),
            "bmatrix" => ("[", "]"),
            "Bmatrix" => ("{", "}"),
            "vmatrix" => ("|", "|"),
            "Vmatrix" => ("||", "||"),
            "cases" => ("{", "."),
            _ => (".", ".")
        };

        if (leftDelim == "." && rightDelim == ".")
            return gridBox;

        // Wrap gridBox in delimiters
        float padV = ctx.SizePx * 0.08f;
        float dAsc = gridBox.Ascent + padV;
        float dDesc = gridBox.Descent + padV;
        float dH = dAsc + dDesc;
        float lw = MeasureDelimiterWidth(leftDelim, dH, ctx);
        float rw = MeasureDelimiterWidth(rightDelim, dH, ctx);
        float gap = ctx.SizePx * 0.12f;

        float gx = lw + (lw > 0 ? gap : 0f);
        float rx = gx + gridBox.Width + (rw > 0 ? gap : 0f);

        float ruleThickness = ctx.RuleThickness;
        float fontSizePt = ctx.FontSizePt;

        return new MathBox
        {
            Width = rx + rw,
            Ascent = dAsc,
            Descent = dDesc,
            Drawer = (g, bx, by, color) =>
            {
                float topY = by - dAsc;
                if (lw > 0) DrawDelimiter(g, leftDelim, bx, topY, lw, dH, color, ruleThickness, fontSizePt);
                gridBox.Drawer?.Invoke(g, bx + gx, by, color);
                if (rw > 0) DrawDelimiter(g, rightDelim, bx + rx, topY, rw, dH, color, ruleThickness, fontSizePt);
            }
        };
    }

    // --- Recursive Descent LaTeX Parser ---

    private sealed class LatexParser
    {
        private readonly string _src;
        private int _pos;

        public LatexParser(string src)
        {
            _src = src ?? string.Empty;
        }

        public MathNode ParseAll()
        {
            var items = ParseSequence(stopOnCloseBrace: false, stopOnRight: false, stopOnEndEnv: null);
            return items.Count == 1 ? items[0] : new RowNode(items);
        }

        private void SkipSpaces()
        {
            while (_pos < _src.Length && char.IsWhiteSpace(_src[_pos]))
                _pos++;
        }

        private List<MathNode> ParseSequence(bool stopOnCloseBrace, bool stopOnRight, string? stopOnEndEnv)
        {
            var items = new List<MathNode>();

            while (_pos < _src.Length)
            {
                SkipSpaces();
                if (_pos >= _src.Length) break;

                char c = _src[_pos];
                if (stopOnCloseBrace && c == '}')
                {
                    _pos++;
                    break;
                }

                if (stopOnRight && MatchAhead("\\right"))
                {
                    break;
                }

                if (stopOnEndEnv != null && MatchAhead("\\end{" + stopOnEndEnv + "}"))
                {
                    break;
                }

                // In matrix environments, & and \\ are handled by ParseMatrix
                if (stopOnEndEnv != null && (c == '&' || MatchAhead("\\\\")))
                {
                    break;
                }

                MathNode? atom = ParsePrimaryWithScripts();
                if (atom != null)
                {
                    items.Add(atom);
                }
            }

            return items;
        }

        private MathNode? ParsePrimaryWithScripts()
        {
            SkipSpaces();
            if (_pos >= _src.Length) return null;

            MathNode? baseNode = ParsePrimary();
            if (baseNode == null) return null;

            MathNode? sub = null;
            MathNode? sup = null;
            bool forceLimits = false;
            bool forceNoLimits = false;

            while (true)
            {
                SkipSpaces();
                if (_pos >= _src.Length) break;

                if (MatchAhead("\\limits") && !IsLetterAt(_pos + 7))
                {
                    _pos += 7;
                    forceLimits = true;
                    continue;
                }
                if (MatchAhead("\\nolimits") && !IsLetterAt(_pos + 9))
                {
                    _pos += 9;
                    forceNoLimits = true;
                    continue;
                }

                if (_src[_pos] == '_' && sub == null)
                {
                    _pos++;
                    sub = ParseArgument();
                    continue;
                }

                if (_src[_pos] == '^' && sup == null)
                {
                    _pos++;
                    sup = ParseArgument();
                    continue;
                }

                break;
            }

            if (sub != null || sup != null)
            {
                bool defaultLimits = baseNode is TextNode tn && (tn.Kind == MathAtomKind.LargeOp || tn.Text is "lim" or "max" or "min" or "sup" or "inf");
                bool limitsMode = forceLimits || (defaultLimits && !forceNoLimits);
                return new ScriptNode(baseNode, sub, sup, limitsMode);
            }

            return baseNode;
        }

        private MathNode ParseArgument()
        {
            SkipSpaces();
            if (_pos >= _src.Length) return new RowNode([]);

            if (_src[_pos] == '{')
            {
                _pos++;
                var items = ParseSequence(stopOnCloseBrace: true, stopOnRight: false, stopOnEndEnv: null);
                return items.Count == 1 ? items[0] : new RowNode(items);
            }

            return ParsePrimary() ?? new RowNode([]);
        }

        private string ParseRawGroupText()
        {
            SkipSpaces();
            if (_pos >= _src.Length) return string.Empty;

            if (_src[_pos] != '{')
            {
                char single = _src[_pos++];
                return single.ToString();
            }

            _pos++; // consume '{'
            int depth = 1;
            var sb = new StringBuilder();
            while (_pos < _src.Length && depth > 0)
            {
                char c = _src[_pos++];
                if (c == '\\' && _pos < _src.Length)
                {
                    char next = _src[_pos++];
                    if (next is '{' or '}' or '$' or '%' or '_' or '&' or '#')
                        sb.Append(next);
                    else
                        sb.Append('\\').Append(next);
                }
                else if (c == '{')
                {
                    depth++;
                    sb.Append(c);
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth > 0) sb.Append(c);
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private MathNode? ParsePrimary()
        {
            SkipSpaces();
            if (_pos >= _src.Length) return null;

            char c = _src[_pos];

            if (c == '{')
            {
                _pos++;
                var items = ParseSequence(stopOnCloseBrace: true, stopOnRight: false, stopOnEndEnv: null);
                return items.Count == 1 ? items[0] : new RowNode(items);
            }

            if (c == '}')
            {
                _pos++;
                return null;
            }

            if (c == '\\')
            {
                return ParseCommand();
            }

            if (c == '\'')
            {
                _pos++;
                return new TextNode("′", MathAtomKind.Symbol);
            }

            // Number run (e.g., 123.45)
            if (char.IsDigit(c))
            {
                int start = _pos;
                while (_pos < _src.Length && (char.IsDigit(_src[_pos]) || (_src[_pos] == '.' && _pos + 1 < _src.Length && char.IsDigit(_src[_pos + 1]))))
                    _pos++;
                return new TextNode(_src[start.._pos], MathAtomKind.Number);
            }

            _pos++;
            return c switch
            {
                '+' => new TextNode("+", MathAtomKind.BinaryOp),
                '-' => new TextNode("−", MathAtomKind.BinaryOp),
                '*' => new TextNode("∗", MathAtomKind.BinaryOp),
                '=' => new TextNode("=", MathAtomKind.RelOp),
                '<' => new TextNode("<", MathAtomKind.RelOp),
                '>' => new TextNode(">", MathAtomKind.RelOp),
                '(' or '[' => new TextNode(c.ToString(), MathAtomKind.OpenDelim),
                ')' or ']' => new TextNode(c.ToString(), MathAtomKind.CloseDelim),
                ',' or ';' or ':' => new TextNode(c.ToString(), MathAtomKind.Punct),
                '|' => new TextNode("|", MathAtomKind.Symbol),
                '/' => new TextNode("/", MathAtomKind.Symbol),
                '!' => new TextNode("!", MathAtomKind.Symbol),
                _ => new TextNode(c.ToString(), char.IsLetter(c) ? MathAtomKind.Variable : MathAtomKind.Symbol)
            };
        }

        private MathNode? ParseCommand()
        {
            _pos++; // consume '\'
            if (_pos >= _src.Length) return new TextNode("\\", MathAtomKind.Symbol);

            // Single non-letter command (e.g. \, \; \: \! \{ \} \% \$ \\ \ )
            if (!char.IsLetter(_src[_pos]))
            {
                char sym = _src[_pos++];
                return sym switch
                {
                    ',' => new TextNode("", MathAtomKind.Space, 0.17f),
                    ':' => new TextNode("", MathAtomKind.Space, 0.22f),
                    ';' => new TextNode("", MathAtomKind.Space, 0.28f),
                    '!' => new TextNode("", MathAtomKind.Space, 0f),
                    ' ' => new TextNode("", MathAtomKind.Space, 0.30f),
                    '{' => new TextNode("{", MathAtomKind.OpenDelim),
                    '}' => new TextNode("}", MathAtomKind.CloseDelim),
                    '|' => new TextNode("‖", MathAtomKind.Symbol),
                    _ => new TextNode(sym.ToString(), MathAtomKind.Symbol)
                };
            }

            int start = _pos;
            while (_pos < _src.Length && char.IsLetter(_src[_pos]))
                _pos++;
            string cmd = _src[start.._pos];

            // Structural commands
            switch (cmd)
            {
                case "frac":
                case "dfrac":
                case "tfrac":
                {
                    MathNode num = ParseArgument();
                    MathNode den = ParseArgument();
                    bool? forceDisplay = cmd == "dfrac" ? true : cmd == "tfrac" ? false : null;
                    return new FracNode(num, den, HasBar: true, ForceDisplay: forceDisplay);
                }

                case "binom":
                case "dbinom":
                case "tbinom":
                {
                    MathNode top = ParseArgument();
                    MathNode bot = ParseArgument();
                    bool? forceDisplay = cmd == "dbinom" ? true : cmd == "tbinom" ? false : null;
                    return new DelimitedNode("(", new FracNode(top, bot, HasBar: false, ForceDisplay: forceDisplay), ")");
                }

                case "sqrt":
                {
                    SkipSpaces();
                    MathNode? degree = null;
                    if (_pos < _src.Length && _src[_pos] == '[')
                    {
                        _pos++;
                        int degStart = _pos;
                        int bracketDepth = 1;
                        while (_pos < _src.Length && bracketDepth > 0)
                        {
                            if (_src[_pos] == '[') bracketDepth++;
                            else if (_src[_pos] == ']') bracketDepth--;
                            if (bracketDepth > 0) _pos++;
                        }
                        string degStr = _src[degStart.._pos];
                        if (_pos < _src.Length && _src[_pos] == ']') _pos++;
                        degree = new LatexParser(degStr).ParseAll();
                    }
                    MathNode rad = ParseArgument();
                    return new SqrtNode(rad, degree);
                }

                case "left":
                {
                    string leftDelim = ParseDelimiterToken();
                    var bodyItems = ParseSequence(stopOnCloseBrace: false, stopOnRight: true, stopOnEndEnv: null);
                    string rightDelim = ".";
                    if (MatchAhead("\\right"))
                    {
                        _pos += 6;
                        rightDelim = ParseDelimiterToken();
                    }
                    MathNode body = bodyItems.Count == 1 ? bodyItems[0] : new RowNode(bodyItems);
                    return new DelimitedNode(leftDelim, body, rightDelim);
                }

                case "right":
                {
                    // Stray \right without matching \left
                    string delim = ParseDelimiterToken();
                    return delim == "." ? null : new TextNode(delim, MathAtomKind.CloseDelim);
                }

                case "begin":
                {
                    string envName = ParseRawGroupText().Trim();
                    return ParseEnvironment(envName);
                }

                case "text":
                case "textrm":
                case "mbox":
                    return new TextNode(ParseRawGroupText(), MathAtomKind.Text);

                case "mathrm":
                case "operatorname":
                    return new StyledNode(ParseArgument(), MathFontVariant.Roman);
                case "mathbf":
                case "boldsymbol":
                case "bm":
                    return new StyledNode(ParseArgument(), MathFontVariant.Bold);
                case "mathit":
                    return new StyledNode(ParseArgument(), MathFontVariant.Italic);
                case "mathbb":
                    return new StyledNode(ParseArgument(), MathFontVariant.Blackboard);
                case "mathcal":
                    return new StyledNode(ParseArgument(), MathFontVariant.Calligraphic);
                case "mathsf":
                    return new StyledNode(ParseArgument(), MathFontVariant.Sans);
                case "mathtt":
                    return new StyledNode(ParseArgument(), MathFontVariant.Mono);

                case "hat":
                case "widehat":
                case "bar":
                case "overline":
                case "underline":
                case "vec":
                case "tilde":
                case "widetilde":
                case "dot":
                case "ddot":
                    return new AccentNode(ParseArgument(), cmd);

                case "quad":
                    return new TextNode("", MathAtomKind.Space, 1.0f);
                case "qquad":
                    return new TextNode("", MathAtomKind.Space, 2.0f);
                case "enspace":
                    return new TextNode("", MathAtomKind.Space, 0.5f);
                case "thinspace":
                    return new TextNode("", MathAtomKind.Space, 0.17f);
                case "displaystyle":
                case "textstyle":
                case "scriptstyle":
                case "big":
                case "Big":
                case "bigg":
                case "Bigg":
                    return null;
            }

            // Function names (upright roman)
            if (FunctionNames.Contains(cmd))
                return new TextNode(cmd, MathAtomKind.Function);

            // Large operators
            if (LargeOperators.TryGetValue(cmd, out string? largeOp))
                return new TextNode(largeOp, MathAtomKind.LargeOp);

            // Greek letters, binary ops, relations, arrows, misc symbols
            if (Symbols.TryGetValue(cmd, out var symInfo))
                return new TextNode(symInfo.Glyph, symInfo.Kind);

            // Unknown command fallback: display cleanly
            return new TextNode(cmd, MathAtomKind.Text);
        }

        private string ParseDelimiterToken()
        {
            SkipSpaces();
            if (_pos >= _src.Length) return ".";

            char c = _src[_pos];
            if (c is '(' or ')' or '[' or ']' or '|' or '.')
            {
                _pos++;
                return c.ToString();
            }

            if (c == '\\')
            {
                _pos++;
                if (_pos >= _src.Length) return ".";
                if (!char.IsLetter(_src[_pos]))
                {
                    char sym = _src[_pos++];
                    return sym == '|' ? "||" : sym.ToString();
                }
                int start = _pos;
                while (_pos < _src.Length && char.IsLetter(_src[_pos]))
                    _pos++;
                string cmd = _src[start.._pos];
                return cmd switch
                {
                    "lbrace" => "{",
                    "rbrace" => "}",
                    "lvert" or "rvert" or "vert" => "|",
                    "lVert" or "rVert" or "Vert" => "||",
                    "langle" => "⟨",
                    "rangle" => "⟩",
                    _ => "."
                };
            }

            _pos++;
            return c.ToString();
        }

        private MathNode ParseEnvironment(string envName)
        {
            var rows = new List<List<MathNode>>();
            var currentRow = new List<MathNode>();

            while (_pos < _src.Length)
            {
                SkipSpaces();
                if (MatchAhead("\\end{" + envName + "}"))
                {
                    _pos += 5 + envName.Length + 1;
                    break;
                }

                var cellItems = ParseSequence(stopOnCloseBrace: false, stopOnRight: false, stopOnEndEnv: envName);
                MathNode cell = cellItems.Count == 1 ? cellItems[0] : new RowNode(cellItems);
                currentRow.Add(cell);

                SkipSpaces();
                if (_pos < _src.Length && _src[_pos] == '&')
                {
                    _pos++;
                    continue;
                }

                if (MatchAhead("\\\\"))
                {
                    _pos += 2;
                    rows.Add(currentRow);
                    currentRow = [];
                    continue;
                }

                if (MatchAhead("\\end{" + envName + "}"))
                {
                    _pos += 5 + envName.Length + 1;
                    break;
                }
            }

            if (currentRow.Count > 0)
                rows.Add(currentRow);

            return new MatrixNode(rows, envName);
        }

        private bool MatchAhead(string s)
        {
            return _pos + s.Length <= _src.Length &&
                   string.Compare(_src, _pos, s, 0, s.Length, StringComparison.Ordinal) == 0;
        }

        private bool IsLetterAt(int index)
        {
            return index >= 0 && index < _src.Length && char.IsLetter(_src[index]);
        }
    }

    // --- Symbol Tables ---

    private static readonly HashSet<string> FunctionNames = new(StringComparer.Ordinal)
    {
        "sin", "cos", "tan", "cot", "sec", "csc",
        "arcsin", "arccos", "arctan",
        "sinh", "cosh", "tanh", "coth",
        "log", "ln", "exp", "lg",
        "lim", "limsup", "liminf",
        "max", "min", "sup", "inf", "arg", "deg", "det", "dim", "gcd", "hom", "ker", "Pr", "mod"
    };

    private static readonly Dictionary<string, string> LargeOperators = new(StringComparer.Ordinal)
    {
        ["sum"] = "∑",
        ["prod"] = "∏",
        ["coprod"] = "∐",
        ["int"] = "∫",
        ["iint"] = "∬",
        ["iiint"] = "∭",
        ["oint"] = "∮",
        ["bigcup"] = "⋃",
        ["bigcap"] = "⋂",
        ["bigoplus"] = "⨁",
        ["bigotimes"] = "⨂",
        ["bigvee"] = "⋁",
        ["bigwedge"] = "⋀"
    };

    private static readonly Dictionary<string, (string Glyph, MathAtomKind Kind)> Symbols = new(StringComparer.Ordinal)
    {
        // Lowercase Greek
        ["alpha"] = ("α", MathAtomKind.Variable),
        ["beta"] = ("β", MathAtomKind.Variable),
        ["gamma"] = ("γ", MathAtomKind.Variable),
        ["delta"] = ("δ", MathAtomKind.Variable),
        ["epsilon"] = ("ϵ", MathAtomKind.Variable),
        ["varepsilon"] = ("ε", MathAtomKind.Variable),
        ["zeta"] = ("ζ", MathAtomKind.Variable),
        ["eta"] = ("η", MathAtomKind.Variable),
        ["theta"] = ("θ", MathAtomKind.Variable),
        ["vartheta"] = ("ϑ", MathAtomKind.Variable),
        ["iota"] = ("ι", MathAtomKind.Variable),
        ["kappa"] = ("κ", MathAtomKind.Variable),
        ["lambda"] = ("λ", MathAtomKind.Variable),
        ["mu"] = ("μ", MathAtomKind.Variable),
        ["nu"] = ("ν", MathAtomKind.Variable),
        ["xi"] = ("ξ", MathAtomKind.Variable),
        ["pi"] = ("π", MathAtomKind.Variable),
        ["varpi"] = ("ϖ", MathAtomKind.Variable),
        ["rho"] = ("ρ", MathAtomKind.Variable),
        ["varrho"] = ("ϱ", MathAtomKind.Variable),
        ["sigma"] = ("σ", MathAtomKind.Variable),
        ["varsigma"] = ("ς", MathAtomKind.Variable),
        ["tau"] = ("τ", MathAtomKind.Variable),
        ["upsilon"] = ("υ", MathAtomKind.Variable),
        ["phi"] = ("ϕ", MathAtomKind.Variable),
        ["varphi"] = ("φ", MathAtomKind.Variable),
        ["chi"] = ("χ", MathAtomKind.Variable),
        ["psi"] = ("ψ", MathAtomKind.Variable),
        ["omega"] = ("ω", MathAtomKind.Variable),

        // Uppercase Greek
        ["Gamma"] = ("Γ", MathAtomKind.Symbol),
        ["Delta"] = ("Δ", MathAtomKind.Symbol),
        ["Theta"] = ("Θ", MathAtomKind.Symbol),
        ["Lambda"] = ("Λ", MathAtomKind.Symbol),
        ["Xi"] = ("Ξ", MathAtomKind.Symbol),
        ["Pi"] = ("Π", MathAtomKind.Symbol),
        ["Sigma"] = ("Σ", MathAtomKind.Symbol),
        ["Upsilon"] = ("Υ", MathAtomKind.Symbol),
        ["Phi"] = ("Φ", MathAtomKind.Symbol),
        ["Psi"] = ("Ψ", MathAtomKind.Symbol),
        ["Omega"] = ("Ω", MathAtomKind.Symbol),

        // Binary operators
        ["pm"] = ("±", MathAtomKind.BinaryOp),
        ["mp"] = ("∓", MathAtomKind.BinaryOp),
        ["times"] = ("×", MathAtomKind.BinaryOp),
        ["div"] = ("÷", MathAtomKind.BinaryOp),
        ["cdot"] = ("·", MathAtomKind.BinaryOp),
        ["ast"] = ("∗", MathAtomKind.BinaryOp),
        ["star"] = ("⋆", MathAtomKind.BinaryOp),
        ["circ"] = ("∘", MathAtomKind.BinaryOp),
        ["bullet"] = ("•", MathAtomKind.BinaryOp),
        ["oplus"] = ("⊕", MathAtomKind.BinaryOp),
        ["ominus"] = ("⊖", MathAtomKind.BinaryOp),
        ["otimes"] = ("⊗", MathAtomKind.BinaryOp),
        ["odot"] = ("⊙", MathAtomKind.BinaryOp),
        ["cup"] = ("∪", MathAtomKind.BinaryOp),
        ["cap"] = ("∩", MathAtomKind.BinaryOp),
        ["setminus"] = ("∖", MathAtomKind.BinaryOp),
        ["wedge"] = ("∧", MathAtomKind.BinaryOp),
        ["land"] = ("∧", MathAtomKind.BinaryOp),
        ["vee"] = ("∨", MathAtomKind.BinaryOp),
        ["lor"] = ("∨", MathAtomKind.BinaryOp),

        // Relations
        ["le"] = ("≤", MathAtomKind.RelOp),
        ["leq"] = ("≤", MathAtomKind.RelOp),
        ["ge"] = ("≥", MathAtomKind.RelOp),
        ["geq"] = ("≥", MathAtomKind.RelOp),
        ["ne"] = ("≠", MathAtomKind.RelOp),
        ["neq"] = ("≠", MathAtomKind.RelOp),
        ["approx"] = ("≈", MathAtomKind.RelOp),
        ["equiv"] = ("≡", MathAtomKind.RelOp),
        ["sim"] = ("∼", MathAtomKind.RelOp),
        ["simeq"] = ("≃", MathAtomKind.RelOp),
        ["cong"] = ("≅", MathAtomKind.RelOp),
        ["propto"] = ("∝", MathAtomKind.RelOp),
        ["ll"] = ("≪", MathAtomKind.RelOp),
        ["gg"] = ("≫", MathAtomKind.RelOp),
        ["in"] = ("∈", MathAtomKind.RelOp),
        ["notin"] = ("∉", MathAtomKind.RelOp),
        ["ni"] = ("∋", MathAtomKind.RelOp),
        ["subset"] = ("⊂", MathAtomKind.RelOp),
        ["supset"] = ("⊃", MathAtomKind.RelOp),
        ["subseteq"] = ("⊆", MathAtomKind.RelOp),
        ["supseteq"] = ("⊇", MathAtomKind.RelOp),
        ["perp"] = ("⊥", MathAtomKind.RelOp),
        ["parallel"] = ("∥", MathAtomKind.RelOp),
        ["mid"] = ("∣", MathAtomKind.RelOp),
        ["models"] = ("⊨", MathAtomKind.RelOp),
        ["vdash"] = ("⊢", MathAtomKind.RelOp),

        // Arrows
        ["to"] = ("→", MathAtomKind.RelOp),
        ["rightarrow"] = ("→", MathAtomKind.RelOp),
        ["leftarrow"] = ("←", MathAtomKind.RelOp),
        ["gets"] = ("←", MathAtomKind.RelOp),
        ["leftrightarrow"] = ("↔", MathAtomKind.RelOp),
        ["Rightarrow"] = ("⇒", MathAtomKind.RelOp),
        ["Leftarrow"] = ("⇐", MathAtomKind.RelOp),
        ["Leftrightarrow"] = ("⇔", MathAtomKind.RelOp),
        ["iff"] = ("⇔", MathAtomKind.RelOp),
        ["implies"] = ("⇒", MathAtomKind.RelOp),
        ["mapsto"] = ("↦", MathAtomKind.RelOp),
        ["longrightarrow"] = ("⟶", MathAtomKind.RelOp),
        ["longleftarrow"] = ("⟵", MathAtomKind.RelOp),
        ["uparrow"] = ("↑", MathAtomKind.RelOp),
        ["downarrow"] = ("↓", MathAtomKind.RelOp),

        // Misc symbols
        ["infty"] = ("∞", MathAtomKind.Symbol),
        ["partial"] = ("∂", MathAtomKind.Symbol),
        ["nabla"] = ("∇", MathAtomKind.Symbol),
        ["forall"] = ("∀", MathAtomKind.Symbol),
        ["exists"] = ("∃", MathAtomKind.Symbol),
        ["nexists"] = ("∄", MathAtomKind.Symbol),
        ["neg"] = ("¬", MathAtomKind.Symbol),
        ["lnot"] = ("¬", MathAtomKind.Symbol),
        ["emptyset"] = ("∅", MathAtomKind.Symbol),
        ["varnothing"] = ("∅", MathAtomKind.Symbol),
        ["therefore"] = ("∴", MathAtomKind.RelOp),
        ["because"] = ("∵", MathAtomKind.RelOp),
        ["cdots"] = ("⋯", MathAtomKind.Symbol),
        ["ldots"] = ("…", MathAtomKind.Symbol),
        ["dots"] = ("…", MathAtomKind.Symbol),
        ["vdots"] = ("⋮", MathAtomKind.Symbol),
        ["ddots"] = ("⋱", MathAtomKind.Symbol),
        ["angle"] = ("∠", MathAtomKind.Symbol),
        ["triangle"] = ("△", MathAtomKind.Symbol),
        ["degree"] = ("°", MathAtomKind.Symbol),
        ["hbar"] = ("ℏ", MathAtomKind.Variable),
        ["ell"] = ("ℓ", MathAtomKind.Variable),
        ["Re"] = ("ℜ", MathAtomKind.Symbol),
        ["Im"] = ("ℑ", MathAtomKind.Symbol),
        ["aleph"] = ("ℵ", MathAtomKind.Symbol),
        ["wp"] = ("℘", MathAtomKind.Symbol),
        ["prime"] = ("′", MathAtomKind.Symbol),
        ["langle"] = ("⟨", MathAtomKind.OpenDelim),
        ["rangle"] = ("⟩", MathAtomKind.CloseDelim),
        ["lfloor"] = ("⌊", MathAtomKind.OpenDelim),
        ["rfloor"] = ("⌋", MathAtomKind.CloseDelim),
        ["lceil"] = ("⌈", MathAtomKind.OpenDelim),
        ["rceil"] = ("⌉", MathAtomKind.CloseDelim),
    };

    private static string MapBlackboard(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            sb.Append(c switch
            {
                'C' => "ℂ",
                'H' => "ℍ",
                'N' => "ℕ",
                'P' => "ℙ",
                'Q' => "ℚ",
                'R' => "ℝ",
                'Z' => "ℤ",
                _ => c.ToString()
            });
        }
        return sb.ToString();
    }

    private static string MapCalligraphic(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            sb.Append(c switch
            {
                'A' => "𝒜",
                'B' => "ℬ",
                'C' => "𝒞",
                'D' => "𝒟",
                'E' => "ℰ",
                'F' => "ℱ",
                'G' => "𝒢",
                'H' => "ℋ",
                'I' => "ℐ",
                'J' => "𝒥",
                'K' => "𝒦",
                'L' => "ℒ",
                'M' => "ℳ",
                'N' => "𝒩",
                'O' => "𝒪",
                'P' => "𝒫",
                'Q' => "𝒬",
                'R' => "ℛ",
                'S' => "𝒮",
                'T' => "𝒯",
                'U' => "𝒰",
                'V' => "𝒱",
                'W' => "𝒲",
                'X' => "𝒳",
                'Y' => "𝒴",
                'Z' => "𝒵",
                _ => c.ToString()
            });
        }
        return sb.ToString();
    }
}
