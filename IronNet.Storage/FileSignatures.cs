namespace IronNet.Storage;

/// <summary>
/// Checks a file's first bytes ("magic numbers") against its extension. A
/// name says nothing about the content: an executable uploaded as
/// "photo.png" is caught here, before it is stored and later served to users.
/// </summary>
public static class FileSignatures
{
    private sealed record Signature(int Offset, byte[] Bytes);

    private static Signature S(int offset, params byte[] bytes) => new(offset, bytes);
    private static Signature Ascii(int offset, string text) => new(offset, System.Text.Encoding.ASCII.GetBytes(text));

    private static readonly Signature[] Zip = [S(0, 0x50, 0x4B, 0x03, 0x04), S(0, 0x50, 0x4B, 0x05, 0x06)];
    private static readonly Signature[] Ole = [S(0, 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1)];

    /// <summary>Extensions with a known signature; any listed signature must match.</summary>
    private static readonly Dictionary<string, Signature[]> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["png"] = [S(0, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)],
        ["jpg"] = [S(0, 0xFF, 0xD8, 0xFF)],
        ["jpeg"] = [S(0, 0xFF, 0xD8, 0xFF)],
        ["gif"] = [Ascii(0, "GIF87a"), Ascii(0, "GIF89a")],
        ["webp"] = [Ascii(8, "WEBP")],
        ["bmp"] = [Ascii(0, "BM")],
        ["ico"] = [S(0, 0x00, 0x00, 0x01, 0x00)],
        ["tif"] = [S(0, 0x49, 0x49, 0x2A, 0x00), S(0, 0x4D, 0x4D, 0x00, 0x2A)],
        ["tiff"] = [S(0, 0x49, 0x49, 0x2A, 0x00), S(0, 0x4D, 0x4D, 0x00, 0x2A)],
        ["pdf"] = [Ascii(0, "%PDF-")],
        ["zip"] = Zip, ["docx"] = Zip, ["xlsx"] = Zip, ["pptx"] = Zip, ["odt"] = Zip, ["ods"] = Zip, ["odp"] = Zip,
        ["doc"] = Ole, ["xls"] = Ole, ["ppt"] = Ole,
        ["gz"] = [S(0, 0x1F, 0x8B)],
        ["7z"] = [S(0, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C)],
        ["rar"] = [Ascii(0, "Rar!")],
        ["mp3"] = [Ascii(0, "ID3"), S(0, 0xFF, 0xFB), S(0, 0xFF, 0xF3), S(0, 0xFF, 0xF2)],
        ["wav"] = [Ascii(8, "WAVE")],
        ["mp4"] = [Ascii(4, "ftyp")],
        ["m4a"] = [Ascii(4, "ftyp")],
        ["mov"] = [Ascii(4, "ftyp"), Ascii(4, "moov")],
        ["webm"] = [S(0, 0x1A, 0x45, 0xDF, 0xA3)],
    };

    /// <summary>Executables and libraries; never accepted, whatever the extension says.</summary>
    private static readonly Signature[] Executables =
    [
        Ascii(0, "MZ"),                              // Windows PE (exe, dll)
        S(0, 0x7F, 0x45, 0x4C, 0x46),                // ELF (Linux)
        S(0, 0xCF, 0xFA, 0xED, 0xFE), S(0, 0xCE, 0xFA, 0xED, 0xFE), // Mach-O (macOS)
        S(0, 0xCA, 0xFE, 0xBA, 0xBE),                // Mach-O universal / Java class
    ];

    /// <summary>Text formats: must not contain NUL bytes (binary data renamed to .txt).</summary>
    private static readonly HashSet<string> Text = new(StringComparer.OrdinalIgnoreCase) { "txt", "csv", "json", "xml", "md", "log" };

    /// <summary>
    /// True when <paramref name="header"/> (the first bytes of the file, 4 KB
    /// is plenty) is acceptable for <paramref name="extension"/>. Extensions
    /// without a known signature only get the executable and text checks.
    /// </summary>
    public static bool Matches(string extension, ReadOnlySpan<byte> header)
    {
        foreach (var executable in Executables)
            if (StartsWith(header, executable)) return false;

        if (Text.Contains(extension)) return !header.Contains((byte)0);

        if (!Known.TryGetValue(extension, out var signatures)) return true;

        foreach (var signature in signatures)
            if (StartsWith(header, signature)) return true;

        return false;
    }

    private static bool StartsWith(ReadOnlySpan<byte> data, Signature signature)
        => data.Length >= signature.Offset + signature.Bytes.Length
           && data.Slice(signature.Offset, signature.Bytes.Length).SequenceEqual(signature.Bytes);
}
