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
        string? pendingField = null;   // tracks a multi-line top-level field (DEFINITION / ORGANISM)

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

            // A column-0 (non-space) line begins a new top-level field, so any pending
            // multi-line field (long DEFINITION or an ORGANISM lineage) ends here.
            if (line.Length > 0 && line[0] != ' ')
                pendingField = null;

            if (line.StartsWith("LOCUS"))      { ParseLocus(line, rec); continue; }
            if (line.StartsWith("DEFINITION")) { rec.Definition = line[12..].Trim(); pendingField = "DEFINITION"; continue; }
            if (line.StartsWith("ACCESSION"))  { rec.Accession = line[12..].Trim(); continue; }
            if (line.StartsWith("VERSION"))    { rec.Version = line[12..].Trim(); continue; }
            if (line.StartsWith("  ORGANISM")) { rec.Organism = line[12..].Trim(); pendingField = "ORGANISM"; continue; }
            if (line.StartsWith("FEATURES"))   { continue; }

            // Continuation of the most recent multi-line top-level field (an indented line
            // still inside the DEFINITION/ORGANISM region). The feature section starts at
            // column 5 and has pendingField == null by then, so this never collides with it.
            if (pendingField is not null)
            {
                var cont = line.Trim();
                if (cont.Length > 0)
                {
                    if (pendingField == "DEFINITION")
                        rec.Definition = (rec.Definition + " " + cont).Trim();
                    else if (pendingField == "ORGANISM")
                        rec.Organism = (rec.Organism + " " + cont).Trim();
                }
                continue;
            }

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

        // Genetic code: take /transl_table= from the first CDS feature that has it.
        foreach (var f in rec.Features)
            if (f.Type == "CDS" && f.Qualifiers.TryGetValue("transl_table", out var tt) && int.TryParse(tt, out var n))
            {
                rec.TranslTable = n;
                break;
            }

        return rec;
    }

    private static byte[] EncodeSequence(StringBuilder seq, out SequenceType type)
    {
        var result = new byte[seq.Length];
        bool hasNonNucleotide = false;
        bool hasU = false;
        for (int i = 0; i < seq.Length; i++)
        {
            // FromChar('U') collapses to T(1), so detect RNA before the type decision below;
            // otherwise a GenBank RNA record is mislabeled DNA and the U information is lost.
            if (seq[i] == 'U' || seq[i] == 'u') hasU = true;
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
        type = hasNonNucleotide ? SequenceType.Protein : (hasU ? SequenceType.RNA : SequenceType.DNA);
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
