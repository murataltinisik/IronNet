using System.Text;

namespace IronNet.AI;

/// <summary>Cuts text into overlapping pieces for embeddings, at paragraph, then sentence, then word borders.</summary>
public static class TextChunker
{
    public static IReadOnlyList<string> Split(string text, int maxCharacters = 1_500, int overlap = 200)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCharacters, 50);
        if (overlap < 0 || overlap >= maxCharacters) throw new ArgumentOutOfRangeException(nameof(overlap));
        text = (text ?? "").Replace("\r\n", "\n").Trim();
        if (text.Length == 0) return [];
        if (text.Length <= maxCharacters) return [text];

        var pieces = Pieces(text, maxCharacters);
        var chunks = new List<string>();
        var current = new StringBuilder();
        foreach (var piece in pieces)
        {
            if (current.Length > 0 && current.Length + piece.Length + 1 > maxCharacters)
            {
                string done = current.ToString().Trim();
                chunks.Add(done);
                current.Clear();
                // The overlap shrinks when the next piece is long, so no chunk is longer than the limit.
                int room = Math.Min(overlap, maxCharacters - piece.Length - 1);
                if (room > 0) current.Append(Tail(done, room)).Append(' ');
            }
            current.Append(piece).Append(' ');
        }
        if (current.ToString().Trim() is { Length: > 0 } last) chunks.Add(last);
        return chunks;
    }

    /// <summary>Paragraphs, and inside long ones sentences, and inside long sentences words: each piece fits.</summary>
    private static IEnumerable<string> Pieces(string text, int max)
    {
        foreach (var paragraph in text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (paragraph.Length <= max) { yield return paragraph; continue; }
            foreach (var sentence in Sentences(paragraph))
            {
                if (sentence.Length <= max) { yield return sentence; continue; }
                var words = new StringBuilder();
                foreach (var word in sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (words.Length + word.Length + 1 > max && words.Length > 0) { yield return words.ToString().Trim(); words.Clear(); }
                    // A single "word" longer than a chunk (a hash, a URL) is cut where it must be.
                    for (int i = 0; i < word.Length; i += max)
                        if (word.Length - i > max) yield return word.Substring(i, max);
                        else words.Append(word, i, word.Length - i).Append(' ');
                }
                if (words.Length > 0) yield return words.ToString().Trim();
            }
        }
    }

    private static IEnumerable<string> Sentences(string paragraph)
    {
        int start = 0;
        for (int i = 0; i < paragraph.Length; i++)
        {
            if (paragraph[i] is '.' or '!' or '?' or '\n' && (i + 1 == paragraph.Length || char.IsWhiteSpace(paragraph[i + 1])))
            {
                yield return paragraph[start..(i + 1)].Trim();
                start = i + 1;
            }
        }
        if (start < paragraph.Length && paragraph[start..].Trim() is { Length: > 0 } rest) yield return rest;
    }

    private static string Tail(string text, int length)
    {
        if (text.Length <= length) return text;
        int cut = text.IndexOf(' ', text.Length - length);
        return cut < 0 ? text[^length..] : text[(cut + 1)..];
    }
}
