using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

/// <summary>
/// Tests for gc-profile's skew modes (BK-13): plain GC skew (G−C)/(G+C) and the 4d-site-restricted
/// variant (four-fold degenerate 3rd positions of a predicted gene panel — invisible to
/// protein-level selection). Motivated by the #177 verification (array-flanking skew steps).
/// </summary>
public class GcProfileAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public GcProfileAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_gc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    private string WriteFasta(string seq)
    {
        var path = Path.Combine(_tmpDir, "g.fasta");
        File.WriteAllText(path, $">g\n{seq}\n");
        return path;
    }

    [Fact]
    public void Skew_ReportsSignedValues()
    {
        // G-only window → +1, C-only → −1, A/T windows have G+C=0 → 0. (AT filler matters:
        // without T the sequence stays IUPAC-ambiguous and the reader infers protein.)
        var seq = new string('A', 50) + new string('G', 50) + new string('C', 50) + new string('T', 50);
        var path = WriteFasta(seq);

        var report = GcProfileAnalyzer.Analyze(path, windowSize: 50, step: 50, skew: true);

        Assert.Contains("GC skew", report);
        Assert.Contains("+1.000", report);
        Assert.Contains("-1.000", report);
    }

    [Fact]
    public void FourD_RestrictsToCodingThirdPositions()
    {
        // Two genes: GGC×50 (Gly, 4d 3rd = C → skew −1) and GGG×50 (4d 3rd = G → skew +1),
        // separated by non-coding noise whose G/C bases must NOT enter the 4d readout.
        var geneC = "ATG" + string.Concat(Enumerable.Repeat("GGC", 100)) + "TAA";
        var geneG = "ATG" + string.Concat(Enumerable.Repeat("GGG", 100)) + "TAA";
        var seq = new string('A', 200) + geneC + new string('A', 200) + geneG + new string('A', 200);
        var path = WriteFasta(seq);

        var report = GcProfileAnalyzer.Analyze(path, windowSize: 120, step: 60, fourD: true);

        Assert.Contains("4d sites: 200", report);          // exactly the two genes' 3rd positions
        Assert.Contains("-1.000", report);                 // window inside geneC
        Assert.Contains("+1.000", report);                 // window inside geneG
        Assert.Contains("Sites: 200", report);             // overall line
    }

    [Fact]
    public void FourD_ReverseStrandGene_ContributesPlusStrandLetter()
    {
        // A reverse-strand gene coding GGC×50: its 4d sites map onto plus-strand coordinates
        // carrying C (complement of the mRNA G), so the plus-strand readout is again −1-ish.
        // Built by reverse-complementing the forward gene.
        var fwd = "ATG" + string.Concat(Enumerable.Repeat("GGC", 100)) + "TAA";
        var rc = new string(fwd.Reverse().Select(c => c switch
        { 'A' => 'T', 'T' => 'A', 'C' => 'G', 'G' => 'C', _ => c }).ToArray());
        var seq = new string('A', 200) + rc + new string('A', 200);
        var path = WriteFasta(seq);

        var report = GcProfileAnalyzer.Analyze(path, windowSize: 120, step: 60, fourD: true);

        Assert.Contains("4d sites: 100", report);
        // The gene's own GGC codons (mRNA) carry C at the 3rd position; on the plus strand those
        // coordinates hold G. So the plus-strand skew over the gene's 4d sites is +1.
        Assert.Contains("+1.000", report);
    }

    [Fact]
    public void FourD_NoOrfs_GivesGuidance()
    {
        // Alternating AT: no ATG anywhere → no ORFs → no 4d sites: guidance, not zeros
        // (and the T content keeps the type inference on DNA).
        var path = WriteFasta(string.Concat(Enumerable.Repeat("AT", 300)));

        var report = GcProfileAnalyzer.Analyze(path, windowSize: 100, step: 50, fourD: true);

        Assert.Contains("No four-fold degenerate sites found", report);
    }

    [Fact]
    public void Skew_And_4D_AreMutuallyExclusive()
    {
        var path = WriteFasta("ACGTACGTACGT");

        Assert.StartsWith("Error:", GcProfileAnalyzer.Analyze(path, skew: true, fourD: true));
    }

    [Fact]
    public void DefaultPath_StillReportsGcContent()
    {
        // T filler keeps the reader on DNA (pure G/C infers protein — IUPAC ambiguity).
        var path = WriteFasta(new string('G', 100) + new string('C', 100) + new string('T', 100));

        var report = GcProfileAnalyzer.Analyze(path, windowSize: 50, step: 50);

        Assert.Contains("66.67%", report);
        Assert.DoesNotContain("Skew", report);
    }
}
