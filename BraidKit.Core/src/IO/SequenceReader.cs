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

    public static IEnumerable<SequenceRecord> ReadRegion(string path, int start = 0, int end = 0, bool cds = false)
    {
        foreach (var rec in Read(path))
        {
            var region = rec;
            if (start > 0 || end > 0)
            {
                var s = start > 0 ? start : 1;
                var e = end > 0 ? end : rec.Length;
                region = rec.Subsequence(s, e);
            }

            if (cds && region.Type is SequenceType.DNA or SequenceType.RNA)
            {
                var cdsResult = DetectCds(region.Sequence);
                if (cdsResult is not null)
                {
                    var (cdsStart, cdsEnd, cdsFrame) = cdsResult.Value;
                    var cdsSeq = region.Sequence.AsSpan(cdsStart, cdsEnd - cdsStart + 1).ToArray();
                    var totalOffset = (start > 0 ? start : 1) + cdsStart;
                    region = new SequenceRecord(
                        region.Header is not null
                            ? $"{region.Header} [CDS frame +{cdsFrame + 1}, nt {totalOffset}-{totalOffset + cdsSeq.Length - 1}]"
                            : null,
                        cdsSeq, region.Qualities, region.Type, region.Strand, cdsFrame);
                }
            }

            yield return region;
        }
    }

    /// <summary>
    /// Detect longest ORF in forward strand.
    /// Returns (startIndex, endIndex, frame) or null if no ORF >= 100aa.
    /// startIndex/endIndex are 0-based indices into the sequence.
    /// </summary>
    public static (int start, int end, int frame)? DetectCds(byte[] seq)
    {
        const int MIN_ORF_LEN = 300;
        const byte A = 0, T = 1, G = 3;

        int bestStart = 0, bestEnd = 0, bestFrame = 0, bestLen = 0;

        for (int frame = 0; frame < 3; frame++)
        {
            int i = frame;
            while (i + 3 <= seq.Length)
            {
                if (seq[i] == A && seq[i + 1] == T && seq[i + 2] == G)
                {
                    int orfStart = i;
                    int j = i + 3;
                    bool foundStop = false;
                    while (j + 3 <= seq.Length)
                    {
                        var b = seq[j];
                        var b1 = seq[j + 1];
                        var b2 = seq[j + 2];
                        if (b == T && b1 == A && (b2 == A || b2 == G))
                        { j += 3; foundStop = true; break; }
                        if (b == T && b1 == G && b2 == A)
                        { j += 3; foundStop = true; break; }
                        j += 3;
                    }
                    // Only complete ORFs (with an in-frame stop codon) are valid CDS candidates;
                    // an ATG that runs off the end of the sequence without a stop is not a real
                    // coding sequence and must not be reported/translated as one.
                    if (foundStop)
                    {
                        int len = j - orfStart;
                        if (len > bestLen)
                        {
                            bestLen = len;
                            bestStart = orfStart;
                            bestEnd = j - 1;
                            bestFrame = frame;
                        }
                    }
                    i = j;
                }
                else
                {
                    i += 3;
                }
            }
        }

        if (bestLen >= MIN_ORF_LEN)
            return (bestStart, bestEnd, bestFrame);
        return null;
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
