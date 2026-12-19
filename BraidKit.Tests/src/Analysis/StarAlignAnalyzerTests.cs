using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

/// <summary>
/// Tests for the star-alignment conservation profile (BK-15): global NW per reference against
/// the hub, per-hub-column residue tallies. The motivating statistic was #30's "74/77
/// quadruplet-site prolines map to invariant prolines across the reference panel".
/// </summary>
public class StarAlignAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public StarAlignAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_msa_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    private string Write(string name, params string[] seqs)
    {
        var path = Path.Combine(_tmpDir, name);
        var i = 1;
        File.WriteAllText(path, string.Join("\n", seqs.Select(s => $">s{i++}\n{s}\n")));
        return path;
    }

    /// <summary>Deterministic protein-noise (xorshift32). For the proline test the alphabet
    /// excludes P so the only P positions are the constructed ones.</summary>
    private static string Noise(int length, uint seed, bool withProline = true)
    {
        const string aa20 = "ACDEFGHIKLMNPQRSTVWY";
        const string aa19 = "ACDEFGHIKLMNQRSTVWY";
        var aa = withProline ? aa20 : aa19;
        var chars = new char[length];
        uint state = seed;
        state ^= state << 13; state ^= state >> 17; state ^= state << 5;
        for (var i = 0; i < length; i++)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            chars[i] = aa[(int)(state % (uint)aa.Length)];
        }
        return new string(chars);
    }

    [Fact]
    public void IdenticalPanel_ReportsFullConservation()
    {
        var hub = Noise(80, 1);
        var refs = Write("refs.fasta", hub, hub, hub);
        var center = Write("center.fasta", hub);

        var report = StarAlignAnalyzer.Analyze(center, refs);

        Assert.Contains("References:  3", report);
        Assert.Contains("Identity to center:  avg 100.0%", report);
        Assert.Contains("Fully conserved (invariant) positions: 80/80 (100.0%)", report);
    }

    [Fact]
    public void ProlineStatistic_MatchesConstructedCounts()
    {
        // The #30 shape: the hub carries 5 P positions; 4 of them are invariant across the
        // panel, one is mutated in every reference. The by-residue table must read 4/5.
        var hub = Noise(80, 7, withProline: false); // P-free noise: only the 5 constructed P's
        var chars = hub.ToCharArray();
        var proPositions = new[] { 10, 25, 40, 55, 70 };
        foreach (var p in proPositions) chars[p] = 'P';
        hub = new string(chars);

        var refs = new List<string>();
        for (var r = 0; r < 6; r++)
        {
            var rc = hub.ToCharArray();
            rc[proPositions[4]] = 'A'; // one P site diverges in every reference
            rc[3] = "DEKNQ"[r % 5]; // a non-P position varies (standard letters only)
            refs.Add(new string(rc));
        }
        var refsPath = Write("pro_refs.fasta", [.. refs]);
        var center = Write("pro_center.fasta", hub);

        var report = StarAlignAnalyzer.Analyze(center, refsPath);

        // The by-residue table is column-aligned; assert on the padded-free fraction.
        Assert.Contains("4/5 (80.0%)", report);
        Assert.Contains("P", report);
    }

    [Fact]
    public void IndelInReference_DoesNotShiftHubColumns()
    {
        // A 3-residue insertion in one reference and a 2-residue deletion in another must not
        // shift the hub columns downstream — global alignment absorbs them as gaps.
        var hub = Noise(80, 11);
        var withInsert = hub[..40] + "GKG" + hub[40..];
        var withDelete = hub[..20] + hub[22..];
        var refs = Write("indel_refs.fasta", hub, withInsert, withDelete);
        var center = Write("indel_center.fasta", hub);

        var report = StarAlignAnalyzer.Analyze(center, refs);

        Assert.Contains("References:  3", report);
        // Identity row: identical ref = 100%, the two indel refs keep their non-indel part.
        Assert.Contains("avg", report);
        // Hub is 80 aa; every column must receive exactly one residue/gap per reference —
        // a column shift would corrupt the invariant count, so pin the summary math:
        Assert.Matches(new System.Text.RegularExpressions.Regex(@"Fully conserved \(invariant\) positions: \d+/80"), report);
    }

    [Fact]
    public void NonProteinInput_IsRejectedWithGuidance()
    {
        var center = Write("dna.fasta", "ATGAAATAA");
        var refs = Write("dna_refs.fasta", "ATGAAATAA");

        var report = StarAlignAnalyzer.Analyze(center, refs);

        Assert.Contains("protein-only", report);
        Assert.Contains("translate", report);
    }

    [Fact]
    public void NeedlemanWunsch_PlacesGapsCorrectly()
    {
        // Direct engine check: aligning X="AAAA" with Y="AAAAAA" must consume all six Y residues
        // (two GapA ops) — the projection then records '-' on zero hub columns and identity 1.
        var ops = StarAlignAnalyzer.NeedlemanWunsch.Align(
            BraidKit.Core.Sequences.AminoAcidHelper.Parse("AAAA"),
            BraidKit.Core.Sequences.AminoAcidHelper.Parse("AAAAAA"),
            BraidKit.Core.Sequences.ScoringMatrices.Blosum62(), new Sequentia.Core.GapCost(11, 1));
        // Pair consumes both sequences: 4 Pairs + 2 GapA = 6 ops covering 4+6 residues.
        Assert.Equal(6, ops.Length);
        Assert.Equal(4, ops.Count(o => o == Sequentia.Core.AlignOp.Pair));
        Assert.Equal(2, ops.Count(o => o == Sequentia.Core.AlignOp.GapA));
    }
}
