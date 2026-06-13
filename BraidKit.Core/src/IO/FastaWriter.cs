using System.IO;

namespace BraidKit.Core.IO;

/// <summary>
/// Writes sequences in FASTA format. Shared by the CLI and MCP so the header layout and
/// line-wrapping live in one place.
/// </summary>
public static class FastaWriter
{
    /// <summary>Write a FASTA record: a header line, then the sequence wrapped at <paramref name="lineLen"/>.</summary>
    public static void Write(StreamWriter writer, string accession, string? name, string? organism, string sequence, int lineLen = 70)
    {
        writer.WriteLine(BuildHeader(accession, name, organism));
        WriteLines(writer, sequence, lineLen);
    }

    /// <summary>
    /// Build a FASTA header, omitting empty name/organism fields — avoids the stray spaces and
    /// empty <c>[]</c> the old inline <c>$"&gt;{acc} {name ?? ""} [{organism ?? ""}]"</c> produced.
    /// </summary>
    public static string BuildHeader(string accession, string? name, string? organism)
    {
        var header = ">" + accession;
        if (!string.IsNullOrEmpty(name)) header += " " + name;
        if (!string.IsNullOrEmpty(organism)) header += " [" + organism + "]";
        return header;
    }

    public static void WriteLines(StreamWriter writer, string sequence, int lineLen = 70)
    {
        for (var i = 0; i < sequence.Length; i += lineLen)
        {
            var len = Math.Min(lineLen, sequence.Length - i);
            writer.WriteLine(sequence.AsSpan(i, len));
        }
    }
}
