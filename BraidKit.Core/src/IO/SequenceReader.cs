using BraidKit.Core.Sequences;

namespace BraidKit.Core.IO;

public static class SequenceReader
{
    public static IEnumerable<SequenceRecord> Read(string path)
    {
        string format = DetectFormat(path);
        return format switch
        {
            "fasta" => FastaReader.Read(path),
            "fastq" => FastqReader.Read(path),
            "genbank" => ReadGenBank(path),
            "txt" => ReadTextFile(path),
            _ => FastaReader.Read(path),
        };
    }

    public static IEnumerable<SequenceRecord> ReadRegion(string path, int start = 0, int end = 0)
    {
        foreach (var rec in Read(path))
        {
            if (start > 0 || end > 0)
            {
                var s = start > 0 ? start : 1;
                var e = end > 0 ? end : rec.Length;
                yield return rec.Subsequence(s, e);
            }
            else
            {
                yield return rec;
            }
        }
    }

    public static IEnumerable<SequenceRecord> ReadFromText(string text)
    {
        using var reader = new StringReader(text);
        string? firstLine = reader.ReadLine();

        if (firstLine != null && firstLine.Length > 0)
        {
            if (firstLine[0] == '>')
                return FastaReader.Read(new StringReader(text));
            if (firstLine[0] == '@')
                return FastqReader.Read(new StringReader(text));
        }

        return ReadPlainText(text);
    }

    public static string DetectFormat(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".fa" or ".fasta" or ".fna" or ".faa" or ".ffn" or ".frn" => "fasta",
            ".fq" or ".fastq" => "fastq",
            ".gb" or ".gbk" or ".genbank" => "genbank",
            ".txt" => "txt",
            _ => "fasta",
        };
    }

    private static IEnumerable<SequenceRecord> ReadGenBank(string path)
    {
        foreach (var rec in GenBankReader.Read(path))
            yield return rec.ToSequenceRecord();
    }

    private static IEnumerable<SequenceRecord> ReadTextFile(string path)
    {
        string text = File.ReadAllText(path);
        using var reader = new StringReader(text);
        string? firstLine = reader.ReadLine();

        if (firstLine != null && firstLine.Length > 0)
        {
            if (firstLine[0] == '>')
            {
                foreach (var r in FastaReader.Read(new StringReader(text)))
                    yield return r;
                yield break;
            }
            if (firstLine[0] == '@')
            {
                foreach (var r in FastqReader.Read(new StringReader(text)))
                    yield return r;
                yield break;
            }
        }

        var sequence = ParsePlainSequence(text);
        var type = SequenceValidator.InferType(sequence);
        yield return new SequenceRecord(null, sequence, type: type);
    }

    private static IEnumerable<SequenceRecord> ReadPlainText(string text)
    {
        var sequence = ParsePlainSequence(text);
        var type = SequenceValidator.InferType(sequence);
        yield return new SequenceRecord(null, sequence, type: type);
    }

    private static byte[] ParsePlainSequence(string text)
    {
        var result = new List<byte>(text.Length);
        foreach (char c in text)
        {
            if (c is ' ' or '\t' or '\n' or '\r')
                continue;

            byte b = NucleotideHelper.FromChar(c);
            if (b == byte.MaxValue)
            {
                b = AminoAcidHelper.FromChar(c);
                if (b == byte.MaxValue)
                    throw new FormatException($"Invalid character '{c}' in plain text sequence");
            }
            result.Add(b);
        }
        return [.. result];
    }
}
