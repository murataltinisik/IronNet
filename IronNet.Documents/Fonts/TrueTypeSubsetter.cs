using System.Buffers.Binary;

namespace IronNet.Documents.Fonts;

/// <summary>
/// Shrinks a TrueType font to the glyphs a document uses, so the embedded font weighs kilobytes
/// instead of the whole file (Skia embeds what it is given). Glyph ids are kept: unused glyphs
/// become empty outlines, so cmap and hmtx stay valid. Layout tables (GSUB, GPOS, kern…) are
/// dropped because text is drawn glyph by glyph, and glyph names (post) are removed.
/// </summary>
internal static class TrueTypeSubsetter
{
    private static readonly HashSet<string> Kept =
        ["cmap", "head", "hhea", "hmtx", "maxp", "name", "OS/2", "post", "glyf", "loca", "cvt ", "fpgm", "prep", "gasp"];

    public static byte[] Subset(byte[] font, IEnumerable<int> codePoints)
    {
        var tables = ReadDirectory(font);
        if (!tables.ContainsKey("glyf") || !tables.ContainsKey("loca"))
            return font;                                   // CFF (OpenType) fonts are embedded whole

        var head = Slice(font, tables["head"]);
        int numGlyphs = BinaryPrimitives.ReadUInt16BigEndian(Slice(font, tables["maxp"]).AsSpan(4));
        bool longLoca = BinaryPrimitives.ReadInt16BigEndian(head.AsSpan(50)) == 1;
        var loca = ReadLoca(Slice(font, tables["loca"]), numGlyphs, longLoca);
        var glyf = Slice(font, tables["glyf"]);
        var cmap = ReadCmap(Slice(font, tables["cmap"]));

        var keep = new HashSet<int> { 0 };
        var queue = new Queue<int>();
        foreach (int cp in codePoints)
            if (cmap.TryGetValue(cp, out int gid) && gid < numGlyphs && keep.Add(gid)) queue.Enqueue(gid);
        while (queue.Count > 0)
            foreach (int component in Components(glyf, loca, queue.Dequeue()))
                if (component < numGlyphs && keep.Add(component)) queue.Enqueue(component);

        // New glyf with only the kept outlines, and a long-format loca to match.
        using var newGlyf = new MemoryStream();
        var newLoca = new byte[(numGlyphs + 1) * 4];
        for (int g = 0; g < numGlyphs; g++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(newLoca.AsSpan(g * 4), (uint)newGlyf.Length);
            if (!keep.Contains(g)) continue;
            int length = loca[g + 1] - loca[g];
            if (length <= 0) continue;
            newGlyf.Write(glyf, loca[g], length);
            while (newGlyf.Length % 4 != 0) newGlyf.WriteByte(0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(newLoca.AsSpan(numGlyphs * 4), (uint)newGlyf.Length);

        var output = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (tag, entry) in tables)
            if (Kept.Contains(tag)) output[tag] = Slice(font, entry);
        output["glyf"] = newGlyf.ToArray();
        output["loca"] = newLoca;
        var newHead = (byte[])head.Clone();
        BinaryPrimitives.WriteInt16BigEndian(newHead.AsSpan(50), 1);        // indexToLocFormat: long
        output["head"] = newHead;
        if (output.TryGetValue("post", out var post) && post.Length >= 32)
        {
            var newPost = post[..32];
            BinaryPrimitives.WriteUInt32BigEndian(newPost.AsSpan(0), 0x00030000); // version 3: no glyph names
            output["post"] = newPost;
        }
        return Write(output);
    }

    private readonly record struct Entry(int Offset, int Length);

    private static Dictionary<string, Entry> ReadDirectory(byte[] font)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        var tables = new Dictionary<string, Entry>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            int record = 12 + i * 16;
            string tag = System.Text.Encoding.ASCII.GetString(font, record, 4);
            tables[tag] = new Entry((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8)),
                (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12)));
        }
        return tables;
    }

    private static byte[] Slice(byte[] font, Entry entry) => font.AsSpan(entry.Offset, entry.Length).ToArray();

    private static int[] ReadLoca(byte[] loca, int numGlyphs, bool longFormat)
    {
        var offsets = new int[numGlyphs + 1];
        for (int i = 0; i <= numGlyphs; i++)
            offsets[i] = longFormat
                ? (int)BinaryPrimitives.ReadUInt32BigEndian(loca.AsSpan(i * 4))
                : BinaryPrimitives.ReadUInt16BigEndian(loca.AsSpan(i * 2)) * 2;
        return offsets;
    }

    /// <summary>Unicode → glyph id from the Windows Unicode subtables (format 12, else format 4).</summary>
    private static Dictionary<int, int> ReadCmap(byte[] cmap)
    {
        var map = new Dictionary<int, int>();
        int count = BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(2));
        int format4 = -1, format12 = -1;
        for (int i = 0; i < count; i++)
        {
            int record = 4 + i * 8;
            int platform = BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(record));
            int encoding = BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(record + 2));
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(cmap.AsSpan(record + 4));
            int format = BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(offset));
            if (format == 12 && (platform == 0 || (platform == 3 && encoding == 10))) format12 = offset;
            if (format == 4 && (platform == 0 || (platform == 3 && encoding == 1))) format4 = offset;
        }

        if (format12 >= 0)
        {
            int groups = (int)BinaryPrimitives.ReadUInt32BigEndian(cmap.AsSpan(format12 + 12));
            for (int g = 0; g < groups; g++)
            {
                int p = format12 + 16 + g * 12;
                int start = (int)BinaryPrimitives.ReadUInt32BigEndian(cmap.AsSpan(p));
                int end = (int)BinaryPrimitives.ReadUInt32BigEndian(cmap.AsSpan(p + 4));
                int glyph = (int)BinaryPrimitives.ReadUInt32BigEndian(cmap.AsSpan(p + 8));
                for (int c = start; c <= end && c - start < 0x10000; c++) map[c] = glyph + (c - start);
            }
        }
        if (format4 >= 0)
        {
            int segments = BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(format4 + 6)) / 2;
            int ends = format4 + 14, starts = ends + segments * 2 + 2, deltas = starts + segments * 2, ranges = deltas + segments * 2;
            for (int s = 0; s < segments; s++)
            {
                int end = BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(ends + s * 2));
                int start = BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(starts + s * 2));
                short delta = BinaryPrimitives.ReadInt16BigEndian(cmap.AsSpan(deltas + s * 2));
                int rangeOffset = BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(ranges + s * 2));
                for (int c = start; c <= end && c != 0xFFFF; c++)
                {
                    int glyph;
                    if (rangeOffset == 0) glyph = (c + delta) & 0xFFFF;
                    else
                    {
                        int at = ranges + s * 2 + rangeOffset + (c - start) * 2;
                        glyph = BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(at));
                        if (glyph != 0) glyph = (glyph + delta) & 0xFFFF;
                    }
                    map.TryAdd(c, glyph);
                }
            }
        }
        return map;
    }

    /// <summary>The glyphs a composite glyph is built from ("Ğ" = "G" + breve).</summary>
    private static IEnumerable<int> Components(byte[] glyf, int[] loca, int glyph)
    {
        int start = loca[glyph], length = loca[glyph + 1] - start;
        if (length <= 0 || BinaryPrimitives.ReadInt16BigEndian(glyf.AsSpan(start)) >= 0) yield break;

        int p = start + 10;
        while (true)
        {
            int flags = BinaryPrimitives.ReadUInt16BigEndian(glyf.AsSpan(p));
            yield return BinaryPrimitives.ReadUInt16BigEndian(glyf.AsSpan(p + 2));
            p += 4 + ((flags & 0x0001) != 0 ? 4 : 2);                            // ARG_1_AND_2_ARE_WORDS
            if ((flags & 0x0008) != 0) p += 2;                                    // WE_HAVE_A_SCALE
            else if ((flags & 0x0040) != 0) p += 4;                               // X_AND_Y_SCALE
            else if ((flags & 0x0080) != 0) p += 8;                               // TWO_BY_TWO
            if ((flags & 0x0020) == 0) yield break;                               // MORE_COMPONENTS
        }
    }

    private static byte[] Write(SortedDictionary<string, byte[]> tables)
    {
        int count = tables.Count;
        int entrySelector = (int)Math.Floor(Math.Log2(count));
        int searchRange = (1 << entrySelector) * 16;
        int offset = 12 + count * 16;

        using var output = new MemoryStream();
        var header = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(header, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), (ushort)count);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6), (ushort)searchRange);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8), (ushort)entrySelector);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(10), (ushort)(count * 16 - searchRange));
        output.Write(header);

        var directory = new byte[count * 16];
        int i = 0, headOffset = 0;
        foreach (var (tag, data) in tables)
        {
            var record = directory.AsSpan(i++ * 16);
            System.Text.Encoding.ASCII.GetBytes(tag, record);
            if (tag == "head")
            {
                headOffset = offset;
                BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), 0);           // checkSumAdjustment, set below
            }
            BinaryPrimitives.WriteUInt32BigEndian(record[4..], Checksum(data));
            BinaryPrimitives.WriteUInt32BigEndian(record[8..], (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(record[12..], (uint)data.Length);
            offset += (data.Length + 3) & ~3;
        }
        output.Write(directory);
        foreach (var data in tables.Values)
        {
            output.Write(data);
            for (int pad = data.Length; pad % 4 != 0; pad++) output.WriteByte(0);
        }

        var font = output.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(headOffset + 8), unchecked(0xB1B0AFBA - Checksum(font)));
        return font;
    }

    private static uint Checksum(byte[] data)
    {
        uint sum = 0;
        for (int i = 0; i < data.Length; i += 4)
        {
            uint word = 0;
            for (int b = 0; b < 4; b++) word = (word << 8) | (i + b < data.Length ? data[i + b] : 0u);
            sum = unchecked(sum + word);
        }
        return sum;
    }
}
