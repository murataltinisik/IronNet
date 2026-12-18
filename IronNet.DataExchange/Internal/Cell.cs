namespace IronNet.DataExchange.Internal;

/// <summary>
/// A raw cell from a file. IsNumber marks an Excel numeric cell, whose text is
/// an invariant number (dates arrive as OLE automation day numbers).
/// </summary>
internal readonly record struct Cell(string? Text, bool IsNumber = false)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Text);
}

/// <summary>A record of a file with its 1-based row number.</summary>
internal readonly record struct RawRow(int RowNumber, Cell[] Cells);
