using System.Runtime.CompilerServices;
using System.Text;
using IronNet.Documents.Fonts;
using QRCoder;
using SkiaSharp;

namespace IronNet.Documents;

/// <summary>
/// Lays a <see cref="PdfDocument"/> out into pages and draws it with Skia's PDF backend. Layout
/// measures with the full fonts; drawing uses fonts cut down to the characters the document
/// contains, so a one-page invoice is tens of kilobytes instead of several hundred.
/// </summary>
public static class PdfRenderer
{
    public static byte[] Render(PdfDocument document)
    {
        using var stream = new MemoryStream();
        Render(document, stream);
        return stream.ToArray();
    }

    public static void Render(PdfDocument document, Stream output)
    {
        var page = document.Landscape ? new PageSize(document.Size.Height, document.Size.Width) : document.Size;
        var context = new RenderContext(document);
        float width = page.Width - document.Margins.Horizontal;

        var headerPieces = document.Header is null ? [] : Layout.Of(document.Header, width, context).ToList();
        float headerHeight = headerPieces.Sum(p => p.Height);
        float footerHeight = document.Footer is null ? 0 : context.LineHeight(document.Footer.Style) + 6;
        float bodyHeight = page.Height - document.Margins.Vertical - headerHeight - footerHeight;

        var pages = Paginate(document.Body.SelectMany(b => Layout.Of(b, width, context)).ToList(), bodyHeight);

        if (document.Footer is { } footer)
        {
            // Every digit may appear in a page number.
            context.Use("0123456789 /", footer.Style.Bold);
            foreach (var text in new[] { footer.Left, footer.Center, footer.Right }) if (text is not null) context.Use(text, footer.Style.Bold);
        }
        context.PrepareDrawing();

        using var pdf = SKDocument.CreatePdf(output, new SKDocumentPdfMetadata
        {
            Title = document.Title ?? string.Empty,
            Author = document.Author ?? string.Empty,
            Subject = document.Subject ?? string.Empty,
            Creator = "IronNet.Documents",
            Producer = "IronNet.Documents",
            Creation = DateTime.UtcNow,
            Modified = DateTime.UtcNow
        });

        for (int index = 0; index < pages.Count; index++)
        {
            var canvas = pdf.BeginPage(page.Width, page.Height);
            float x = document.Margins.Left, y = document.Margins.Top;
            foreach (var piece in headerPieces) { piece.Draw(canvas, x, y, width, context); y += piece.Height; }
            foreach (var piece in pages[index]) { piece.Draw(canvas, x, y, width, context); y += piece.Height; }
            if (document.Footer is { } f)
            {
                float fy = page.Height - document.Margins.Bottom - context.LineHeight(f.Style);
                string Fill(string s) => s.Replace("{page}", (index + 1).ToString()).Replace("{pages}", pages.Count.ToString());
                if (f.Left is not null) context.DrawLine(canvas, Fill(f.Left), x, fy, width, f.Style, Align.Left);
                if (f.Center is not null) context.DrawLine(canvas, Fill(f.Center), x, fy, width, f.Style, Align.Center);
                if (f.Right is not null) context.DrawLine(canvas, Fill(f.Right), x, fy, width, f.Style, Align.Right);
            }
            pdf.EndPage();
        }
        pdf.Close();
    }

    private static List<List<Piece>> Paginate(List<Piece> pieces, float height)
    {
        var pages = new List<List<Piece>> { new() };
        float used = 0;
        Piece? lastHeader = null;

        void NewPage(Piece? repeat)
        {
            pages.Add([]);
            used = 0;
            if (repeat is not null) { pages[^1].Add(repeat); used += repeat.Height; }
        }

        for (int i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            var current = pages[^1];
            if (piece is BreakPiece) { if (current.Count > 0) NewPage(null); continue; }
            if (piece is SpacePiece && current.Count == 0) continue;

            float needed = piece.Height;
            // A heading is kept with what follows it.
            if (piece.KeepWithNext && i + 1 < pieces.Count) needed += pieces[i + 1].Height;

            if (used + needed > height && current.Count > 0)
            {
                NewPage(piece.RepeatedHeader is not null && piece.RepeatedHeader != piece ? piece.RepeatedHeader : null);
                if (piece is SpacePiece) continue;
            }
            pages[^1].Add(piece);
            used += piece.Height;
            lastHeader = piece.RepeatedHeader;
        }
        if (pages.Count > 1 && pages[^1].Count == 0) pages.RemoveAt(pages.Count - 1);
        return pages;
    }
}

/// <summary>Fonts, measuring and drawing for one render.</summary>
internal sealed class RenderContext
{
    private static readonly ConditionalWeakTable<byte[], SKTypeface> FullFaces = new();

    private readonly PdfDocument _document;
    private readonly SKTypeface _regular;
    private readonly SKTypeface _bold;
    private readonly HashSet<int> _usedRegular = [];
    private readonly HashSet<int> _usedBold = [];
    private SKTypeface? _drawRegular;
    private SKTypeface? _drawBold;

    public RenderContext(PdfDocument document)
    {
        _document = document;
        _regular = Face(document.Fonts.Regular);
        _bold = Face(document.Fonts.Bold);
    }

    public PdfDocument Document => _document;

    private static SKTypeface Face(byte[] font) => FullFaces.GetValue(font, f =>
    {
        using var data = SKData.CreateCopy(f);
        return SKTypeface.FromData(data) ?? throw new InvalidOperationException("The font is not a valid TrueType font.");
    });

    public float SizeOf(TextStyle style) => style.Size ?? _document.FontSize;

    public float LineHeight(TextStyle style) => SizeOf(style) * style.LineHeight;

    public float Measure(string text, bool bold, float size)
    {
        using var font = new SKFont(bold ? _bold : _regular, size);
        return font.MeasureText(text);
    }

    public void Use(string text, bool bold)
    {
        var set = bold ? _usedBold : _usedRegular;
        foreach (var rune in text.EnumerateRunes()) set.Add(rune.Value);
    }

    /// <summary>Breaks text into lines that fit <paramref name="width"/>; words longer than a line are split.</summary>
    public List<string> Wrap(string text, bool bold, float size, float width)
    {
        Use(text, bold);
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = new StringBuilder();
            foreach (var word in paragraph.Split(' '))
            {
                string candidate = line.Length == 0 ? word : $"{line} {word}";
                if (Measure(candidate, bold, size) <= width) { line.Clear().Append(candidate); continue; }
                if (line.Length > 0) { lines.Add(line.ToString()); line.Clear(); }
                string rest = word;
                while (rest.Length > 0 && Measure(rest, bold, size) > width)
                {
                    int take = rest.Length - 1;
                    while (take > 1 && Measure(rest[..take], bold, size) > width) take--;
                    lines.Add(rest[..take]);
                    rest = rest[take..];
                }
                line.Append(rest);
            }
            lines.Add(line.ToString());
        }
        return lines;
    }

    public void PrepareDrawing()
    {
        _drawRegular = Subset(_document.Fonts.Regular, _usedRegular);
        _drawBold = Subset(_document.Fonts.Bold, _usedBold);
    }

    private static SKTypeface Subset(byte[] font, HashSet<int> used)
    {
        using var data = SKData.CreateCopy(TrueTypeSubsetter.Subset(font, used));
        return SKTypeface.FromData(data) ?? Face(font);
    }

    /// <summary>Draws one line in the box (x, y, width); y is the top of the line.</summary>
    public void DrawLine(SKCanvas canvas, string text, float x, float y, float width, TextStyle style, Align align)
        => DrawLine(canvas, text, x, y, width, style.Bold, SizeOf(style), style.Color ?? _document.TextColor, style.LineHeight, align);

    public void DrawLine(SKCanvas canvas, string text, float x, float y, float width, bool bold, float size, SKColor color, float lineHeight, Align align)
    {
        if (text.Length == 0) return;
        using var font = new SKFont((bold ? _drawBold : _drawRegular) ?? (bold ? _bold : _regular), size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        var metrics = font.Metrics;
        float baseline = y + (size * lineHeight - (metrics.Descent - metrics.Ascent)) / 2 - metrics.Ascent;
        float textWidth = Measure(text, bold, size);
        float left = align switch
        {
            Align.Center => x + (width - textWidth) / 2,
            Align.Right => x + width - textWidth,
            _ => x
        };
        canvas.DrawText(text, left, baseline, SKTextAlign.Left, font, paint);
    }
}

/// <summary>An unbreakable part of the laid-out document.</summary>
internal abstract class Piece
{
    public float Height { get; protected init; }
    public bool KeepWithNext { get; init; }

    /// <summary>For table rows: the header to repeat at the top of a new page.</summary>
    public Piece? RepeatedHeader { get; set; }

    public abstract void Draw(SKCanvas canvas, float x, float y, float width, RenderContext context);
}

internal sealed class SpacePiece : Piece
{
    public SpacePiece(float height) => Height = height;
    public override void Draw(SKCanvas canvas, float x, float y, float width, RenderContext context) { }
}

internal sealed class BreakPiece : Piece
{
    public override void Draw(SKCanvas canvas, float x, float y, float width, RenderContext context) { }
}

internal sealed class TextLinePiece : Piece
{
    private readonly string _text;
    private readonly bool _bold;
    private readonly float _size;
    private readonly SKColor? _color;
    private readonly float _lineHeight;
    private readonly Align _align;

    public TextLinePiece(string text, bool bold, float size, SKColor? color, float lineHeight, Align align)
    {
        (_text, _bold, _size, _color, _lineHeight, _align) = (text, bold, size, color, lineHeight, align);
        Height = size * lineHeight;
    }

    public override void Draw(SKCanvas canvas, float x, float y, float width, RenderContext context)
        => context.DrawLine(canvas, _text, x, y, width, _bold, _size, _color ?? context.Document.TextColor, _lineHeight, _align);
}

/// <summary>Pieces drawn one under another and kept together (columns, boxes).</summary>
internal sealed class GroupPiece : Piece
{
    private readonly List<Piece> _pieces;
    public GroupPiece(List<Piece> pieces) { _pieces = pieces; Height = pieces.Sum(p => p.Height); }

    public override void Draw(SKCanvas canvas, float x, float y, float width, RenderContext context)
    {
        foreach (var piece in _pieces) { piece.Draw(canvas, x, y, width, context); y += piece.Height; }
    }
}

internal sealed class DrawPiece : Piece
{
    private readonly Action<SKCanvas, float, float, float, RenderContext> _draw;
    public DrawPiece(float height, Action<SKCanvas, float, float, float, RenderContext> draw) { Height = height; _draw = draw; }
    public override void Draw(SKCanvas canvas, float x, float y, float width, RenderContext context) => _draw(canvas, x, y, width, context);
}

internal static class Layout
{
    private const float CellPadX = 3, CellPadY = 2;

    public static IEnumerable<Piece> Of(Block block, float width, RenderContext context)
    {
        var pieces = block switch
        {
            Paragraph p => Paragraph(p.Text, p.Style, p.Align, width, context),
            Heading h => [Heading(h, width, context)],
            Table t => Table(t, width, context),
            Stack s => s.Blocks.SelectMany(b => Of(b, width, context)).ToList(),
            Columns c => [Columns(c, width, context)],
            Box b => [Box(b, width, context)],
            KeyValues kv => [KeyValues(kv, width, context)],
            Image i => [Image(i, width)],
            QrCode q => [Qr(q, width)],
            Spacer s => [new SpacePiece(s.Height)],
            Rule r => [new DrawPiece(r.Thickness + 4, (canvas, x, y, w, _) =>
            {
                using var paint = new SKPaint { Color = r.Color, StrokeWidth = r.Thickness, IsStroke = true };
                canvas.DrawLine(x, y + 2, x + w, y + 2, paint);
            })],
            PageBreak => [new BreakPiece()],
            _ => throw new NotSupportedException($"{block.GetType().Name} is not a known block.")
        };
        if (block.SpaceAfter > 0 && block is not PageBreak) pieces.Add(new SpacePiece(block.SpaceAfter));
        return pieces;
    }

    /// <summary>All pieces of a block as one unbreakable group (inside columns and boxes).</summary>
    private static List<Piece> Inner(Block block, float width, RenderContext context)
    {
        var pieces = Of(block, width, context).ToList();
        // The last block's spacing would only pad the inside of a box or column.
        if (pieces.Count > 0 && pieces[^1] is SpacePiece) pieces.RemoveAt(pieces.Count - 1);
        return pieces;
    }

    private static List<Piece> Paragraph(string text, TextStyle style, Align align, float width, RenderContext context)
    {
        float size = context.SizeOf(style);
        return context.Wrap(text, style.Bold, size, width)
            .Select(line => (Piece)new TextLinePiece(line, style.Bold, size, style.Color, style.LineHeight, align)).ToList();
    }

    private static Piece Heading(Heading heading, float width, RenderContext context)
    {
        float size = context.Document.FontSize * heading.Level switch { 1 => 1.7f, 2 => 1.35f, _ => 1.15f };
        var lines = context.Wrap(heading.Text, true, size, width);
        return new GroupPiece(lines.Select(l => (Piece)new TextLinePiece(l, true, size, heading.Color, 1.25f, Align.Left)).ToList())
        {
            KeepWithNext = true
        };
    }

    private static float[] ColumnWidths(IReadOnlyList<TableColumn> columns, float width)
    {
        float fixedWidth = columns.Where(c => c.Fixed).Sum(c => c.Width);
        float weights = columns.Where(c => !c.Fixed).Sum(c => c.Width);
        float flexible = Math.Max(0, width - fixedWidth);
        return columns.Select(c => c.Fixed ? c.Width : weights == 0 ? 0 : flexible * c.Width / weights).ToArray();
    }

    private static List<Piece> Table(Table table, float width, RenderContext context)
    {
        float size = table.FontSize ?? context.Document.FontSize - 0.5f;
        float line = size * 1.25f;
        var widths = ColumnWidths(table.Columns, width);
        var border = new SKColor(0xCC, 0xCC, 0xCC);

        Piece Row(IReadOnlyList<string?> cells, bool bold, SKColor? background, bool header)
        {
            var wrapped = widths.Select((w, i) => context.Wrap(i < cells.Count ? cells[i] ?? "" : "", bold, size, Math.Max(1, w - 2 * CellPadX))).ToList();
            float height = wrapped.Max(l => l.Count) * line + 2 * CellPadY;
            return new DrawPiece(height, (canvas, x, y, _, ctx) =>
            {
                if (background is { } fill)
                {
                    using var paint = new SKPaint { Color = fill };
                    canvas.DrawRect(x, y, widths.Sum(), height, paint);
                }
                float cx = x;
                for (int i = 0; i < widths.Length; i++)
                {
                    float cy = y + CellPadY;
                    foreach (var text in wrapped[i])
                    {
                        ctx.DrawLine(canvas, text, cx + CellPadX, cy, widths[i] - 2 * CellPadX, bold || header, size, ctx.Document.TextColor, 1.25f, table.Columns[i].Align);
                        cy += line;
                    }
                    cx += widths[i];
                }
                if (table.Borders)
                {
                    using var stroke = new SKPaint { Color = border, StrokeWidth = 0.5f, IsStroke = true };
                    canvas.DrawRect(x, y, widths.Sum(), height, stroke);
                    float vx = x;
                    for (int i = 0; i < widths.Length - 1; i++) { vx += widths[i]; canvas.DrawLine(vx, y, vx, y + height, stroke); }
                }
            });
        }

        var pieces = new List<Piece>();
        Piece? header = null;
        if (table.ShowHeader)
        {
            header = Row(table.Columns.Select(c => (string?)c.Header).ToList(), true, table.HeaderBackground, true);
            pieces.Add(header);
            header.RepeatedHeader = header;
        }
        for (int r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            var background = row.Background ?? (table.Zebra && r % 2 == 1 ? new SKColor(0xF7, 0xF7, 0xF7) : null);
            var piece = Row(row.Cells, row.Bold, background, false);
            piece.RepeatedHeader = header;
            pieces.Add(piece);
        }
        return pieces;
    }

    private static Piece Columns(Columns columns, float width, RenderContext context)
    {
        float weights = columns.Items.Sum(c => c.Weight);
        float available = width - columns.Gap * (columns.Items.Count - 1);
        var laid = columns.Items.Select(c =>
        {
            float w = weights == 0 ? 0 : available * c.Weight / weights;
            return (Width: w, Pieces: Inner(c.Block, w, context));
        }).ToList();
        float height = laid.Max(c => c.Pieces.Sum(p => p.Height));
        return new DrawPiece(height, (canvas, x, y, _, ctx) =>
        {
            float cx = x;
            foreach (var (w, pieces) in laid)
            {
                float cy = y;
                foreach (var piece in pieces) { piece.Draw(canvas, cx, cy, w, ctx); cy += piece.Height; }
                cx += w + columns.Gap;
            }
        });
    }

    private static Piece Box(Box box, float width, RenderContext context)
    {
        float inner = width - box.Padding.Horizontal;
        var pieces = Inner(box.Content, inner, context);
        float height = pieces.Sum(p => p.Height) + box.Padding.Vertical;
        return new DrawPiece(height, (canvas, x, y, w, ctx) =>
        {
            var rect = new SKRect(x, y, x + w, y + height);
            if (box.Background is { } fill) { using var paint = new SKPaint { Color = fill }; canvas.DrawRect(rect, paint); }
            if (box.Border is { } line) { using var paint = new SKPaint { Color = line, StrokeWidth = 0.6f, IsStroke = true }; canvas.DrawRect(rect, paint); }
            float cy = y + box.Padding.Top;
            foreach (var piece in pieces) { piece.Draw(canvas, x + box.Padding.Left, cy, inner, ctx); cy += piece.Height; }
        });
    }

    private static Piece KeyValues(KeyValues kv, float width, RenderContext context)
    {
        float size = kv.FontSize ?? context.Document.FontSize - 0.5f;
        float line = size * 1.3f;
        float keyWidth = width * kv.KeyWidth, valueWidth = width - keyWidth - 4;
        var rows = kv.Pairs.Where(p => !string.IsNullOrEmpty(p.Value))
            .Select(p => (Keys: context.Wrap(p.Key, true, size, keyWidth), Values: context.Wrap(p.Value!, false, size, valueWidth)))
            .ToList();
        float height = rows.Sum(r => Math.Max(r.Keys.Count, r.Values.Count) * line);
        return new DrawPiece(height, (canvas, x, y, _, ctx) =>
        {
            foreach (var (keys, values) in rows)
            {
                for (int i = 0; i < keys.Count; i++) ctx.DrawLine(canvas, keys[i], x, y + i * line, keyWidth, true, size, ctx.Document.TextColor, 1.3f, Align.Left);
                for (int i = 0; i < values.Count; i++) ctx.DrawLine(canvas, values[i], x + keyWidth + 4, y + i * line, valueWidth, false, size, ctx.Document.TextColor, 1.3f, kv.ValueAlign);
                y += Math.Max(keys.Count, values.Count) * line;
            }
        });
    }

    private static float AlignX(Align align, float x, float width, float content)
        => align switch { Align.Center => x + (width - content) / 2, Align.Right => x + width - content, _ => x };

    private static Piece Image(Image image, float width)
    {
        var bitmap = SKBitmap.Decode(image.Data) ?? throw new ArgumentException("The image could not be decoded.");
        float w = Math.Min(image.Width, width);
        float h = w * bitmap.Height / bitmap.Width;
        return new DrawPiece(h, (canvas, x, y, bw, _) =>
        {
            float left = AlignX(image.Align, x, bw, w);
            using var img = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(img, new SKRect(left, y, left + w, y + h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        });
    }

    private static Piece Qr(QrCode qr, float width)
    {
        using var generator = new QRCodeGenerator();
        var matrix = generator.CreateQrCode(qr.Text, QRCodeGenerator.ECCLevel.M).ModuleMatrix;
        float size = Math.Min(qr.Size, width);
        float module = size / matrix.Count;
        return new DrawPiece(size, (canvas, x, y, bw, _) =>
        {
            float left = AlignX(qr.Align, x, bw, size);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
            for (int row = 0; row < matrix.Count; row++)
                for (int col = 0; col < matrix[row].Length; col++)
                    if (matrix[row][col]) canvas.DrawRect(left + col * module, y + row * module, module + 0.05f, module + 0.05f, paint);
        });
    }
}
