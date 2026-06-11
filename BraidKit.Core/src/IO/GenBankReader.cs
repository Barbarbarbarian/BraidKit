using System.Text;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.IO;

public static class GenBankReader
{
    public static List<GenBankRecord> Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new StreamReader(stream);
        var results = new List<GenBankRecord>();
        while (reader.Peek() >= 0)
        {
            var rec = ParseRecord(reader);
            if (rec.Locus != null || rec.Sequence.Length > 0)
                results.Add(rec);
        }
        return results;
    }

    public static IEnumerable<GenBankRecord> Read(TextReader reader)
    {
        while (reader.Peek() >= 0)
            yield return ParseRecord(reader);
    }

    private static GenBankRecord ParseRecord(TextReader reader)
    {
        var rec = new GenBankRecord();
        var seq = new StringBuilder();

        string? featType = null;
        string featLocation = "";
        var featQuals = new Dictionary<string, string>();
        string qualKey = "";
        var qualVal = new StringBuilder();
        bool inQuote = false;
        bool inOrigin = false;

        void FlushQualifier()
        {
            if (qualKey.Length == 0) return;
            var v = qualVal.ToString();
            if (inQuote) v = v.TrimEnd('"');
            featQuals[qualKey] = v;
            qualKey = "";
            qualVal.Clear();
            inQuote = false;
        }

        void FlushFeature()
        {
            FlushQualifier();
            if (featType == null) return;
            rec.Features.Add(new GenBankFeature
            {
                Type = featType,
                Location = featLocation,
                Qualifiers = new Dictionary<string, string>(featQuals),
            });
            featType = null;
            featQuals.Clear();
        }

        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line == "//")
                break;

            if (inOrigin)
            {
                foreach (char c in line)
                    if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z')
                        seq.Append(c);
                continue;
            }

            if (line.StartsWith("ORIGIN"))
            {
                FlushFeature();
                inOrigin = true;
                continue;
            }

            if (line.StartsWith("LOCUS"))      { ParseLocus(line, rec); continue; }
            if (line.StartsWith("DEFINITION")) { rec.Definition = line[12..].Trim(); continue; }
            if (line.StartsWith("ACCESSION"))  { rec.Accession = line[12..].Trim(); continue; }
            if (line.StartsWith("VERSION"))    { rec.Version = line[12..].Trim(); continue; }
            if (line.StartsWith("  ORGANISM")) { rec.Organism = line[12..].Trim(); continue; }
            if (line.StartsWith("FEATURES"))   { continue; }

            if (line.Length < 6 || !line.StartsWith("     "))
                continue;

            // Feature key line: "     source          1..9181"
            if (line[5] != ' ' && char.IsLetter(line[5]))
            {
                FlushFeature();
                var span = line.AsSpan(5);
                int sp = span.IndexOf(' ');
                if (sp < 0) sp = span.Length;
                featType = span[..sp].ToString();
                featLocation = span[sp..].Trim().ToString();
                qualKey = "";
                qualVal.Clear();
                inQuote = false;
                continue;
            }

            // Qualifier start: "                     /gene=\"gag\""
            if (line.Length > 21 && line.StartsWith("                     /"))
            {
                FlushQualifier();
                var span = line.AsSpan(22);
                int eq = span.IndexOf('=');
                if (eq >= 0)
                {
                    qualKey = span[..eq].ToString();
                    qualVal.Clear();
                    var val = span[(eq + 1)..];
                    inQuote = val.StartsWith('"');
                    qualVal.Append(val.TrimStart('"'));
                }
                else
                {
                    qualKey = span.ToString();
                    qualVal.Clear();
                    inQuote = false;
                }
                continue;
            }

            // Continuation: "                     AGAAAAGGGGCACTAAAGAA"
            if (line.StartsWith("                     "))
            {
                if (qualKey.Length > 0)
                    qualVal.Append(line.AsSpan(21).TrimStart());
                continue;
            }
        }

        FlushFeature();

        if (seq.Length > 0)
        {
            rec.Sequence = EncodeSequence(seq, out var type);
            rec.Type = type;
        }

        return rec;
    }

    private static byte[] EncodeSequence(StringBuilder seq, out SequenceType type)
    {
        var result = new byte[seq.Length];
        bool hasNonNucleotide = false;
        for (int i = 0; i < seq.Length; i++)
        {
            byte b = NucleotideHelper.FromChar(seq[i]);
            if (b == byte.MaxValue)
            {
                b = AminoAcidHelper.FromChar(seq[i]);
                if (b != byte.MaxValue)
                    hasNonNucleotide = true;
                else
                    throw new FormatException($"Invalid character '{seq[i]}' in ORIGIN sequence");
            }
            result[i] = b;
        }
        type = hasNonNucleotide ? SequenceType.Protein : SequenceType.DNA;
        return result;
    }

    private static void ParseLocus(string line, GenBankRecord rec)
    {
        var span = line.AsSpan(12);
        int i = 0;

        while (i < span.Length && span[i] != ' ') i++;
        rec.Locus = span[..i].ToString();

        while (i < span.Length && span[i] == ' ') i++;
        int lenStart = i;
        while (i < span.Length && span[i] != ' ') i++;
        _ = int.TryParse(span[lenStart..i], out int len);
        rec.SequenceLength = len;

        while (i < span.Length && span[i] == ' ') i++;
        while (i < span.Length && span[i] != ' ') i++; // skip unit (bp/aa)

        while (i < span.Length && span[i] == ' ') i++;
        int molStart = i;
        while (i < span.Length && span[i] != ' ') i++;
        rec.MoleculeType = span[molStart..i].ToString();

        while (i < span.Length && span[i] == ' ') i++;
        int topoStart = i;
        while (i < span.Length && span[i] != ' ') i++;
        rec.Topology = span[topoStart..i].ToString();

        while (i < span.Length && span[i] == ' ') i++;
        int divStart = i;
        while (i < span.Length && span[i] != ' ') i++;
        rec.Division = span[divStart..i].ToString();

        while (i < span.Length && span[i] == ' ') i++;
        if (i < span.Length)
        {
            if (DateOnly.TryParseExact(span[i..].Trim(), "dd-MMM-yyyy",
                    System.Globalization.CultureInfo.InvariantCulture, default, out var d))
                rec.Date = d;
        }
    }
}
