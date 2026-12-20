using SkiaSharp;

namespace IronNet.Documents;

/// <summary>
/// A PDF document built from blocks: text, tables, columns, images, QR codes. Blocks flow from
/// page to page; paragraphs break between lines and tables between rows (the header is repeated).
/// <code>
/// var pdf = new PdfDocument { Title = "Sipariş 42" }
///     .Add(new Heading("Sipariş 42"))
///     .Add(new Paragraph("Teşekkürler."))
///     .Add(new Table(["Ürün", "Adet"]).Row("Kalem", "3"));
/// byte[] bytes = pdf.ToPdf();
/// </code>
/// Text uses DejaVu Sans (Turkish and most European scripts), embedded with only the glyphs used.
/// </summary>
public sealed class PdfDocument
{
    public string? Title { get; set; }
    public string? Author { get; set; }
    public string? Subject { get; set; }
    public PageSize Size { get; set; } = PageSize.A4;
    public bool Landscape { get; set; }
    public Spacing Margins { get; set; } = new(40);
    public float FontSize { get; set; } = 9.5f;
    public SKColor TextColor { get; set; } = new(0x22, 0x22, 0x22);
    public PdfFonts Fonts { get; set; } = PdfFonts.Default;

    /// <summary>Drawn at the top of every page.</summary>
    public Block? Header { get; set; }

    /// <summary>Drawn at the bottom of every page; "{page}" and "{pages}" are replaced.</summary>
    public PageFooter? Footer { get; set; }

    public List<Block> Body { get; } = [];

    public PdfDocument Add(Block block)
    {
        Body.Add(block);
        return this;
    }

    public PdfDocument AddRange(IEnumerable<Block> blocks)
    {
        Body.AddRange(blocks);
        return this;
    }

    public byte[] ToPdf() => PdfRenderer.Render(this);

    public void WriteTo(Stream stream) => PdfRenderer.Render(this, stream);
}

/// <summary>Page size in points (1/72 inch).</summary>
public readonly record struct PageSize(float Width, float Height)
{
    public static PageSize A4 { get; } = new(595.28f, 841.89f);
    public static PageSize A5 { get; } = new(419.53f, 595.28f);
    public static PageSize Letter { get; } = new(612, 792);
}

public readonly record struct Spacing(float Top, float Right, float Bottom, float Left)
{
    public Spacing(float all) : this(all, all, all, all) { }
    public Spacing(float vertical, float horizontal) : this(vertical, horizontal, vertical, horizontal) { }
    public float Horizontal => Left + Right;
    public float Vertical => Top + Bottom;
}

public enum Align { Left, Center, Right }

/// <summary>How a text looks; unset values come from the document.</summary>
public sealed record TextStyle
{
    public float? Size { get; init; }
    public bool Bold { get; init; }
    public SKColor? Color { get; init; }

    /// <summary>Line height as a multiple of the font size.</summary>
    public float LineHeight { get; init; } = 1.3f;

    public static TextStyle Normal { get; } = new();
    public static TextStyle Strong { get; } = new() { Bold = true };
    public static TextStyle Small { get; } = new() { Size = 7.5f, Color = new SKColor(0x66, 0x66, 0x66) };
}

/// <summary>Page footer: left and right text, "{page}" / "{pages}" replaced per page.</summary>
public sealed record PageFooter(string? Left = null, string? Right = "{page} / {pages}", string? Center = null)
{
    public TextStyle Style { get; init; } = TextStyle.Small;
}

/// <summary>A piece of the document.</summary>
public abstract class Block
{
    /// <summary>Space below the block.</summary>
    public float SpaceAfter { get; init; } = 6;
}

public sealed class Paragraph(string text, TextStyle? style = null) : Block
{
    public string Text { get; } = text;
    public TextStyle Style { get; init; } = style ?? TextStyle.Normal;
    public Align Align { get; init; }
}

public sealed class Heading(string text, int level = 1) : Block
{
    public string Text { get; } = text;
    public int Level { get; } = Math.Clamp(level, 1, 3);
    public SKColor? Color { get; init; }
}

/// <summary>A table; rows break across pages and the header row is repeated.</summary>
public sealed class Table : Block
{
    public Table(IEnumerable<TableColumn> columns) => Columns = columns.ToList();

    public Table(IEnumerable<string> headers) => Columns = headers.Select(h => new TableColumn(h)).ToList();

    public IReadOnlyList<TableColumn> Columns { get; }
    public List<TableRow> Rows { get; } = [];
    public bool ShowHeader { get; init; } = true;
    public bool Zebra { get; init; } = true;
    public bool Borders { get; init; } = true;
    public float? FontSize { get; init; }
    public SKColor HeaderBackground { get; init; } = new(0xEE, 0xEE, 0xEE);

    public Table Row(params string?[] cells)
    {
        Rows.Add(new TableRow(cells));
        return this;
    }

    public Table Row(TableRow row)
    {
        Rows.Add(row);
        return this;
    }
}

/// <param name="Header">Header text.</param>
/// <param name="Width">Relative width (weights are shared out), unless <see cref="Fixed"/>.</param>
/// <param name="Align">Alignment of the cells.</param>
/// <param name="Fixed">The width is in points.</param>
public sealed record TableColumn(string Header, float Width = 1, Align Align = Align.Left, bool Fixed = false);

public sealed record TableRow(IReadOnlyList<string?> Cells)
{
    public bool Bold { get; init; }
    public SKColor? Background { get; init; }
}

/// <summary>Blocks side by side, e.g. seller and buyer. Kept on one page.</summary>
public sealed class Columns(params (float Weight, Block Block)[] columns) : Block
{
    public IReadOnlyList<(float Weight, Block Block)> Items { get; } = columns;
    public float Gap { get; init; } = 12;
}

/// <summary>Blocks one under another, e.g. inside a column or a box.</summary>
public sealed class Stack(params Block[] blocks) : Block
{
    public IReadOnlyList<Block> Blocks { get; } = blocks;
}

/// <summary>A frame around a block. Kept on one page.</summary>
public sealed class Box(Block content) : Block
{
    public Block Content { get; } = content;
    public Spacing Padding { get; init; } = new(6);
    public SKColor? Border { get; init; } = new(0xBB, 0xBB, 0xBB);
    public SKColor? Background { get; init; }
}

/// <summary>"Label: value" rows.</summary>
public sealed class KeyValues(IEnumerable<(string Key, string? Value)> pairs) : Block
{
    public IReadOnlyList<(string Key, string? Value)> Pairs { get; } = pairs.ToList();

    /// <summary>Width of the label column as a share of the block.</summary>
    public float KeyWidth { get; init; } = 0.4f;
    public float? FontSize { get; init; }
    public Align ValueAlign { get; init; }
}

/// <summary>A PNG/JPEG/WebP image, scaled to <see cref="Width"/> points (aspect kept).</summary>
public sealed class Image(byte[] data, float width) : Block
{
    public byte[] Data { get; } = data;
    public float Width { get; } = width;
    public Align Align { get; init; }
}

/// <summary>A QR code drawn as vectors (sharp at any zoom).</summary>
public sealed class QrCode(string text, float size = 90) : Block
{
    public string Text { get; } = text;
    public float Size { get; } = size;
    public Align Align { get; init; }
}

public sealed class Spacer(float height) : Block
{
    public float Height { get; } = height;
}

/// <summary>A horizontal rule.</summary>
public sealed class Rule : Block
{
    public SKColor Color { get; init; } = new(0xBB, 0xBB, 0xBB);
    public float Thickness { get; init; } = 0.6f;
}

/// <summary>Starts a new page.</summary>
public sealed class PageBreak : Block;

/// <summary>The fonts of a document: regular and bold TrueType files.</summary>
public sealed class PdfFonts
{
    private PdfFonts(byte[] regular, byte[] bold)
    {
        Regular = regular;
        Bold = bold;
    }

    internal byte[] Regular { get; }
    internal byte[] Bold { get; }

    /// <summary>DejaVu Sans, shipped with the package (Bitstream Vera license, see Fonts/LICENSE-DejaVu.txt).</summary>
    public static PdfFonts Default { get; } = new(Resource("DejaVuSans.ttf"), Resource("DejaVuSans-Bold.ttf"));

    /// <summary>Your own TrueType (.ttf) fonts, e.g. a corporate font.</summary>
    public static PdfFonts FromFiles(string regularPath, string boldPath)
        => new(File.ReadAllBytes(regularPath), File.ReadAllBytes(boldPath));

    public static PdfFonts FromBytes(byte[] regular, byte[] bold) => new(regular, bold);

    private static byte[] Resource(string name)
    {
        using var stream = typeof(PdfFonts).Assembly.GetManifestResourceStream($"IronNet.Documents.Fonts.{name}")
                           ?? throw new InvalidOperationException($"Font resource {name} is missing.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
