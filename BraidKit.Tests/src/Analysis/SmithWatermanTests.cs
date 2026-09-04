using System.Text;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Tests.Analysis;

/// <summary>
/// Tests for <c>Sequentia.Core.SmithWaterman</c>, the affine-gap optimal local alignment
/// shared with BinToolkit (source kept identical across both repos, like AnchorDiff).
/// Cases are hand-computed: local trimming, gap open vs extend, the (11,1)
/// mismatch-over-short-gap behavior, and the Durbin et al. textbook pair.
/// </summary>
public class SmithWatermanTests
{
    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static readonly IScoringMatrix<byte> Match3 = new DelegateMatrix<byte>((x, y) => x == y ? 3 : -2);
    private static readonly IScoringMatrix<byte> Match4 = new DelegateMatrix<byte>((x, y) => x == y ? 4 : -100);
    private static readonly IScoringMatrix<byte> Match1 = new DelegateMatrix<byte>((x, y) => x == y ? 1 : -1);

    private static int CountSteps(SmithWatermanResult r, AlignOp op) => r.Steps.Count(s => s == op);

    [Fact]
    public void Local_alignment_trims_unmatched_flanks()
    {
        // Best local alignment is "YY"/"YY" = 6; any extension adds a -2 mismatch column.
        var result = SmithWaterman.Align(Ascii("XXYY"), Ascii("YYZZ"), Match3, new GapCost(1, 1));

        Assert.Equal(6, result.Score);
        Assert.Equal(2, result.StartA);
        Assert.Equal(0, result.StartB);
        Assert.Equal(2, result.ConsumedA);
        Assert.Equal(2, result.ConsumedB);
        Assert.Equal([AlignOp.Pair, AlignOp.Pair], result.Steps);
    }

    [Fact]
    public void No_positive_score_yields_empty_alignment()
    {
        var result = SmithWaterman.Align(Ascii("AAAA"), Ascii("DDDD"), Match1, new GapCost(1, 1));

        Assert.Equal(0, result.Score);
        Assert.Empty(result.Steps);
        Assert.Equal(-1, result.EndA); // contract: End offsets are -1 when no alignment
    }

    [Fact]
    public void Empty_input_yields_no_alignment()
    {
        var result = SmithWaterman.Align([], Ascii("AAA"), Match1, new GapCost(1, 1));
        Assert.Equal(0, result.Score);
    }

    [Fact]
    public void Affine_gap_open_pays_open_plus_extend_per_residue()
    {
        // Conserved WWW flanks on A bracket an AAA insertion absent from B. The gap path
        // scores 6*4 - (2 + 3*1) = 19 and beats the best gapless trim (3*4 = 12).
        var result = SmithWaterman.Align(Ascii("WWWAAAWWW"), Ascii("WWWWWW"), Match4, new GapCost(2, 1));

        Assert.Equal(19, result.Score);
        Assert.Equal(0, result.StartA);
        Assert.Equal(0, result.StartB);
        Assert.Equal(9, result.ConsumedA);
        Assert.Equal(6, result.ConsumedB);
        Assert.Equal(6, CountSteps(result, AlignOp.Pair));
        Assert.Equal(3, CountSteps(result, AlignOp.GapB));
        Assert.Equal(0, CountSteps(result, AlignOp.GapA));
    }

    [Fact]
    public void Long_gap_pays_extend_not_repeated_open()
    {
        // 16 conserved columns joined by a 2-residue insertion in A.
        // gap(5,1): 16*4 - (5 + 2*1) = 57, beating the best 8-column trim (32).
        var withCheapGap = SmithWaterman.Align(
            Ascii("AAAAAAAAXXAAAAAAAA"), Ascii("AAAAAAAAAAAAAAAA"), Match4, new GapCost(5, 1));
        Assert.Equal(57, withCheapGap.Score);
        Assert.Equal(16, CountSteps(withCheapGap, AlignOp.Pair));
        Assert.Equal(2, CountSteps(withCheapGap, AlignOp.GapB));

        // gap(50,1): 64 - (50 + 2) = 12 < 32, so the alignment restarts and trims to one flank.
        var withHugeGap = SmithWaterman.Align(
            Ascii("AAAAAAAAXXAAAAAAAA"), Ascii("AAAAAAAAAAAAAAAA"), Match4, new GapCost(50, 1));
        Assert.Equal(32, withHugeGap.Score);
        Assert.Equal(0, CountSteps(withHugeGap, AlignOp.GapB));
    }

    [Fact]
    public void One_residue_gap_costs_open_plus_extend()
    {
        // W-W = 11 under BLOSUM62. Gapping the K: 4*11 - (11+1) = 32, beating every
        // gapless path (best trim 2*11 = 22) — and the gap costs exactly open+extend.
        var a = AminoAcidHelper.Parse("WWKWW");
        var b = AminoAcidHelper.Parse("WWWW");
        var result = SmithWaterman.Align(a, b, ScoringMatrices.Blosum62(), new GapCost(11, 1));

        Assert.Equal(32, result.Score);
        Assert.Equal(4, CountSteps(result, AlignOp.Pair));
        Assert.Equal(1, CountSteps(result, AlignOp.GapB));
    }

    [Fact]
    public void Conservative_mismatch_beats_opening_a_short_gap()
    {
        // K/L = -2 is cheaper than a 1-residue gap (-(11+1) = -12), so the optimal path
        // runs through all 6 columns with no gap: W-W 11, W-W 11, K-L -2, V-V 4,
        // W-W 11, W-W 11 = 46. The best gap path (4*11 - 12 = 32) loses badly.
        var a = AminoAcidHelper.Parse("WWKVWW");
        var b = AminoAcidHelper.Parse("WWLVWW");
        var result = SmithWaterman.Align(a, b, ScoringMatrices.Blosum62(), new GapCost(11, 1));

        Assert.Equal(46, result.Score);
        Assert.Equal(6, CountSteps(result, AlignOp.Pair));
        Assert.Equal(0, CountSteps(result, AlignOp.GapB));
        Assert.Equal(0, CountSteps(result, AlignOp.GapA));
    }

    [Fact]
    public void Blosum62_table_is_symmetric_and_matches_known_values()
    {
        var m = ScoringMatrices.Blosum62();

        for (var x = 0; x < 20; x++)
            for (var y = 0; y < 20; y++)
                Assert.Equal(m.Score((byte)x, (byte)y), m.Score((byte)y, (byte)x));

        // Canonical spot values (rare residues score high; conservative swaps positive).
        Assert.Equal(4, m.Score((byte)AminoAcid.Ala, (byte)AminoAcid.Ala));
        Assert.Equal(11, m.Score((byte)AminoAcid.Trp, (byte)AminoAcid.Trp));
        Assert.Equal(9, m.Score((byte)AminoAcid.Cys, (byte)AminoAcid.Cys));
        Assert.Equal(3, m.Score((byte)AminoAcid.Ile, (byte)AminoAcid.Val));
        Assert.Equal(2, m.Score((byte)AminoAcid.Lys, (byte)AminoAcid.Arg));
        Assert.Equal(2, m.Score((byte)AminoAcid.Trp, (byte)AminoAcid.Tyr));
        Assert.Equal(-2, m.Score((byte)AminoAcid.Lys, (byte)AminoAcid.Val));
        Assert.Equal(-3, m.Score((byte)AminoAcid.Arg, (byte)AminoAcid.Trp));

        // Stop/Gap/Unknown score like X.
        Assert.Equal(-1, m.Score((byte)AminoAcid.Stop, (byte)AminoAcid.Stop));
        Assert.Equal(-1, m.Score((byte)AminoAcid.Unknown, (byte)AminoAcid.Ala));
    }

    [Fact]
    public void Durbin_textbook_pair_picks_the_best_scoring_local_core()
    {
        // Durbin et al., Biological Sequence Analysis builds this pair (HEAGAWGHEE vs
        // PAWHEAE) for BLOSUM50, where AWGHE/AW-HE = 28 is the optimal local alignment.
        // Under BLOSUM62 the tables turn: the perfect HEA trimer (8 + 5 + 4 = 17, shared
        // by a[0..2] and b[3..5]) outscores AWGHE/AW-HE (4 + 11 - 12 + 8 + 5 = 16).
        var a = AminoAcidHelper.Parse("HEAGAWGHEE");
        var b = AminoAcidHelper.Parse("PAWHEAE");
        var result = SmithWaterman.Align(a, b, ScoringMatrices.Blosum62(), new GapCost(11, 1));

        Assert.Equal(17, result.Score);
        Assert.Equal(3, CountSteps(result, AlignOp.Pair));
        Assert.Equal(0, CountSteps(result, AlignOp.GapB));
        Assert.Equal(0, result.StartA);
        Assert.Equal(3, result.StartB);
    }

    [Fact]
    public void Score_only_mode_matches_traceback_score()
    {
        var a = Genome(300, 42);
        var b = Genome(260, 7);
        var matrix = new DelegateMatrix<byte>((x, y) => x == y ? 2 : -3);
        var gap = new GapCost(5, 2);

        var full = SmithWaterman.Align(a, b, matrix, gap);
        var scoreOnly = SmithWaterman.Align(a, b, matrix, gap, scoreOnly: true);

        Assert.Equal(full.Score, scoreOnly.Score);
        Assert.NotEqual(0, full.Score);
        Assert.NotEmpty(full.Steps);
        Assert.Empty(scoreOnly.Steps);
    }

    [Fact]
    public void Steps_reconstruct_the_consumed_spans()
    {
        var a = Ascii("AAAAAAAAXXAAAAAAAA");
        var b = Ascii("AAAAAAAAAAAAAAAA");
        var result = SmithWaterman.Align(a, b, Match4, new GapCost(5, 1));

        var walkedA = new List<byte>(); var walkedB = new List<byte>();
        var ia = result.StartA; var ib = result.StartB;
        foreach (var op in result.Steps)
        {
            switch (op)
            {
                case AlignOp.Pair: walkedA.Add(a[ia]); walkedB.Add(b[ib]); ia++; ib++; break;
                case AlignOp.GapB: walkedA.Add(a[ia]); ia++; break;
                case AlignOp.GapA: walkedB.Add(b[ib]); ib++; break;
            }
        }

        Assert.Equal(result.ConsumedA, walkedA.Count);
        Assert.Equal(result.ConsumedB, walkedB.Count);
        Assert.Equal(a.Skip(result.StartA).Take(result.ConsumedA), walkedA);
        Assert.Equal(b.Skip(result.StartB).Take(result.ConsumedB), walkedB);
    }

    [Fact]
    public void AlignMultiple_Recovers_Two_Blocks_As_Non_Overlapping_Hsps()
    {
        // Two conserved blocks (AAAA..., BBBB...) joined by non-homologous spacers of
        // different lengths (X vs Y, mismatch -100). Gap(40,1) makes one gapped HSP
        // spanning both blocks (16*4 - 44 = 20) lose to reporting them separately (32 each).
        var a = Ascii("AAAAAAAAXXXXBBBBBBBB");      // 20
        var b = Ascii("AAAAAAAAYYYYYYBBBBBBBB");    // 22
        var results = SmithWaterman.AlignMultiple(a, b, Match4, new GapCost(40, 1), maxAlignments: 8, minScore: 1);

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Equal(32, r.Score));

        // Block A first (first-encountered tie), then block B, disjoint on both axes.
        Assert.Equal(0, results[0].StartA);
        Assert.Equal(0, results[0].StartB);
        Assert.Equal(12, results[1].StartA); // B block = a[12..19]
        Assert.Equal(14, results[1].StartB); //           b[14..21]
        Assert.True(results[0].EndA < results[1].StartA);
        Assert.True(results[0].EndB < results[1].StartB);
    }

    [Fact]
    public void AlignMultiple_Orders_Hsps_By_Descending_Score()
    {
        // Block B is one column longer (36) than block A (32), so it must be reported first
        // even though it sits later in the sequences.
        var a = Ascii("AAAAAAAAXXXXBBBBBBBBB");
        var b = Ascii("AAAAAAAAYYYYYYBBBBBBBBB");
        var results = SmithWaterman.AlignMultiple(a, b, Match4, new GapCost(40, 1));

        Assert.Equal(2, results.Count);
        Assert.Equal(36, results[0].Score);
        Assert.Equal(12, results[0].StartA);
        Assert.Equal(14, results[0].StartB);
        Assert.Equal(32, results[1].Score);
        Assert.Equal(0, results[1].StartA);
    }

    [Fact]
    public void AlignMultiple_Stops_At_MinScore()
    {
        var a = Ascii("AAAAAAAAXXXXBBBBBBBB");
        var b = Ascii("AAAAAAAAYYYYYYBBBBBBBB");
        var results = SmithWaterman.AlignMultiple(a, b, Match4, new GapCost(40, 1), maxAlignments: 8, minScore: 40);
        Assert.Empty(results);
    }

    /// <summary>Deterministic ACGT sequence (no Random, per Sequentia test rules).</summary>
    private static byte[] Genome(int n, uint seed)
    {
        var alphabet = "ACGT"u8.ToArray();
        var r = new byte[n];
        var s = seed;
        for (var i = 0; i < n; i++)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            r[i] = alphabet[s & 3];
        }
        return r;
    }
}
