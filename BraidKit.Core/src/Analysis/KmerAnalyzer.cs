using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class KmerAnalyzer
{
    public static string Analyze(string filePath, int maxN = 6, int start = 0, int end = 0, bool cds = false, bool translate = false, bool aggregate = false, bool shuffleControl = false)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end, cds);
            var sb = new StringBuilder();

            if (aggregate || shuffleControl)
                return AnalyzePooled(records, maxN, translate, shuffleControl);

            foreach (var record in records)
            {
                if (translate && record.Type is SequenceType.DNA or SequenceType.RNA)
                {
                    sb.AppendLine($"# {record.Header ?? record.Type.ToString()} (translated, frame 0)");
                    var protein = TranslationTable.Translate(record.Sequence);
                    var protRecord = new SequenceRecord(
                        $"{record.Header} [translated]",
                        protein, type: SequenceType.Protein);
                    sb.AppendLine($"Length: {protein.Length:N0} aa");
                    sb.AppendLine();
                    var pCurve = NgramAnalyzer.ConditionalEntropyCurve<byte>(protein, maxN);
                    AppendNgramResults(sb, protein, SequenceType.Protein, maxN, pCurve);
                    sb.AppendLine();
                    sb.AppendLine("--- Conditional Entropy Curve ---");
                    sb.AppendLine("  n   H(n)      ΔH(n)");
                    sb.AppendLine("  --  --------  --------");
                    var pH = 0.0;
                    for (int n = 1; n <= maxN; n++)
                    {
                        pH += pCurve[n - 1].H;          // cumulative joint entropy H(n) = Σ increments
                        sb.AppendLine($"  {n,2}  {pH,8:F4}  {pCurve[n - 1].H,8:F4}");
                    }
                    sb.AppendLine();
                    continue;
                }

                sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
                sb.AppendLine($"Length: {record.Length:N0} {SequenceTypeLabels.GetTypeLabel(record.Type)}");
                sb.AppendLine();

                var curve = NgramAnalyzer.ConditionalEntropyCurve<byte>(record.Sequence, maxN);
                AppendNgramResults(sb, record.Sequence, record.Type, maxN, curve);

                sb.AppendLine();
                sb.AppendLine("--- Conditional Entropy Curve ---");
                sb.AppendLine("  n   H(n)      ΔH(n)");
                sb.AppendLine("  --  --------  --------");

                var h = 0.0;
                for (int n = 1; n <= maxN; n++)
                {
                    h += curve[n - 1].H;                // cumulative joint entropy H(n) = Σ increments
                    sb.AppendLine($"  {n,2}  {h,8:F4}  {curve[n - 1].H,8:F4}");
                }

                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static void AppendNgramResults(StringBuilder sb, ReadOnlySpan<byte> data, SequenceType type, int maxN, ConditionalEntropyCurve[] curve)
    {
        sb.AppendLine("  n   Entropy    Cond.H   Hapax%   Top10%   Zipf-α   Zipf-R²  Coverage");
        sb.AppendLine("  --  --------   ------   ------   ------   -------   --------  --------");

        for (int n = 1; n <= maxN; n++)
        {
            var profile = NgramAnalyzer.Analyze<byte>(data, n);
            var distinct = KmerComposition.Profile<byte>(data, n).Count;
            var alphabetSize = type == SequenceType.Protein ? 21 : 4;
            var possible = (long)Math.Pow(alphabetSize, n);
            var covStr = possible > 1000000
                ? $"{distinct}/{possible:N0}"
                : $"{distinct}/{possible}";
            sb.AppendLine($"  {n,2}  {profile.Entropy,8:F4}  {curve[n - 1].H,6:F4}  "
                + $"{profile.HapaxRatio * 100,6:F1}%  {profile.Top10Concentration * 100,6:F1}%  "
                + $"{profile.ZipfAlpha,7:F2}  {profile.ZipfR2,8:F3}  {covStr}");
        }
    }

    /// <summary>
    /// Pool all records into one k-mer distribution and analyze as a single sequence.
    /// Junction k-mers at record boundaries are included (negligible at Mb scale).
    /// shuffleControl adds a composition-matched Fisher–Yates shuffle as a zero-context
    /// null: S_k = Cond.H(shuf) − Cond.H(real) is the per-base context structure beyond
    /// composition. Small samples inflate S_k via occupancy bias — a warning fires when
    /// bp &lt; 50 × alphabet^n.
    /// </summary>
    private static string AnalyzePooled(IEnumerable<SequenceRecord> records, int maxN, bool translate, bool shuffleControl)
    {
        var pooled = new List<byte>();
        foreach (var r in records)
        {
            if (translate && r.Type is SequenceType.DNA or SequenceType.RNA)
                pooled.AddRange(TranslationTable.Translate(r.Sequence));
            else
                pooled.AddRange(r.Sequence);
        }
        var data = pooled.ToArray();
        if (data.Length < maxN)
            return $"Error: pooled sequence ({data.Length:N0} bp) too short for max-n {maxN}.";

        var isProtein = translate || records.All(r => r.Type == SequenceType.Protein);
        var sb = new StringBuilder();
        sb.AppendLine($"# pooled: {records.Count()} records, {data.Length:N0} {(isProtein ? "aa" : "bp")}; junction k-mers at record boundaries included" + (shuffleControl ? "; shuffle control on" : ""));
        sb.AppendLine();

        var curve = NgramAnalyzer.ConditionalEntropyCurve<byte>(data, maxN);
        AppendNgramResults(sb, data, isProtein ? SequenceType.Protein : SequenceType.DNA, maxN, curve);

        sb.AppendLine();
        sb.AppendLine("--- Conditional Entropy Curve ---");
        sb.AppendLine("  n   H(n)      ΔH(n)");
        sb.AppendLine("  --  --------  --------");
        var h = 0.0;
        for (int n = 1; n <= maxN; n++)
        {
            h += curve[n - 1].H;
            sb.AppendLine($"  {n,2}  {h,8:F4}  {curve[n - 1].H,8:F4}");
        }

        if (shuffleControl)
        {
            var shuffled = CompositionPreservingShuffle(data);
            var sCurve = NgramAnalyzer.ConditionalEntropyCurve<byte>(shuffled, maxN);
            sb.AppendLine();
            sb.AppendLine("--- Shuffle Control (composition-matched null; S_k = Cond.H_shuf − Cond.H_real) ---");
            sb.AppendLine("  n   Cond.H_real  Cond.H_shuf     S_k");
            sb.AppendLine("  --  -----------  -----------  --------");
            for (int n = 1; n <= maxN; n++)
            {
                var s = sCurve[n - 1].H - curve[n - 1].H;
                sb.AppendLine($"  {n,2}  {curve[n - 1].H,11:F4}  {sCurve[n - 1].H,11:F4}  {s,8:F4}");
                var cells = (long)Math.Pow(isProtein ? 21 : 4, n);
                if (data.Length < 50 * cells)
                    sb.AppendLine($"      ⚠ small-sample: {data.Length:N0} bp vs {cells:N0} possible {n}-mers — S_{n} may be inflated by occupancy bias");
            }
        }
        return sb.ToString();
    }

    /// <summary>Fisher–Yates with a fixed seed — deterministic output for reproducible analyses.</summary>
    private static byte[] CompositionPreservingShuffle(byte[] data)
    {
        var copy = (byte[])data.Clone();
        var rng = new Random(42); // fixed seed: deterministic output for reproducible analyses
        for (int i = copy.Length - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }
        return copy;
    }
}
