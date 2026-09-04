using BraidKit.Core.Analysis;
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

    public static IEnumerable<SequenceRecord> ReadRegion(string path, int start = 0, int end = 0, bool cds = false, GeneticCode? geneticCode = null)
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
                // CLI override wins over the record's own code (e.g. GenBank /transl_table=).
                var code = geneticCode ?? region.GeneticCode;
                var best = OrfFinder.FindAll(region.Sequence,
                    new OrfOptions(MinLengthBp: 300, RequireStop: true, Strands: StrandSearch.Both, GeneticCode: code))
                    .FirstOrDefault();

                if (best is not null)
                {
                    // Extract the sense-strand coding sequence (reverse-complement the genomic slice
                    // for a minus-strand CDS so downstream translation reads 5'->3').
                    var slice = region.Sequence.AsSpan(best.Start - 1, best.LengthBp).ToArray();
                    var cdsSeq = best.Strand == '-'
                        ? NucleotideHelper.GetReverseComplement(slice)
                        : slice;

                    var totalOffset = start > 0 ? start : 1;
                    region = new SequenceRecord(
                        region.Header is not null
                            ? $"{region.Header} [CDS frame {best.Strand}{best.Frame}, nt {totalOffset - 1 + best.Start}-{totalOffset - 1 + best.End}]"
                            : null,
                        cdsSeq, region.Qualities, region.Type, best.Strand, best.Frame, code);
                }
            }

            yield return region;
        }
    }

    /// <summary>
    /// Detect the longest forward-strand ORF (complete, with an in-frame stop) of >= 300 bp.
    /// Returns (startIndex, endIndex, frame) — 0-based indices into <paramref name="seq"/> — or null.
    /// Thin wrapper over OrfFinder; kept for callers that want the forward-only CDS span
    /// (e.g. MutationAnalyzer on a sense-strand transcript).
    /// </summary>
    public static (int start, int end, int frame)? DetectCds(byte[] seq, GeneticCode? code = null)
    {
        var best = OrfFinder.FindAll(seq,
            new OrfOptions(MinLengthBp: 300, RequireStop: true, Strands: StrandSearch.Forward, GeneticCode: code))
            .FirstOrDefault();
        return best is null ? null : (best.Start - 1, best.End - 1, best.Frame - 1);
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
        // Infer the alphabet first, then encode with the matching table — nucleotide-first
        // per-char parsing scrambles proteins (most amino-acid letters are IUPAC nucleotide
        // letters too). Same contract as FastaReader.BuildRecord.
        var letters = new List<char>(text.Length);
        foreach (char c in text)
        {
            if (c is ' ' or '\t' or '\n' or '\r')
                continue;
            letters.Add(char.ToUpperInvariant(c));
        }

        var isProtein = SequenceValidator.InferType(letters.ToArray()) == SequenceType.Protein;
        var result = new byte[letters.Count];
        for (int i = 0; i < letters.Count; i++)
        {
            byte b = isProtein
                ? AminoAcidHelper.FromChar(letters[i])
                : NucleotideHelper.FromChar(letters[i]);
            if (b == byte.MaxValue)
                throw new FormatException($"Invalid character '{letters[i]}' in plain text sequence");
            result[i] = b;
        }
        return result;
    }
}
