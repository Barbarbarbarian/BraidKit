using Sequentia.Core;

namespace BraidKit.Tests.Analysis;

/// <summary>
/// Tests for <c>Sequentia.Core.AnchorDiff</c>, the indel-tolerant anchor-based diff shared
/// with BinToolkit. These mirror the BinToolkit test suite (the Sequentia source is identical
/// across both repos) so the contract is verified on this side after sync.
/// </summary>
public class AnchorDiffTests
{
    /// <summary>Deterministic PRNG (no Math.Random / Date.Now, per Sequentia rules).</summary>
    private static byte[] RandomBytes(int n, uint seed)
    {
        var r = new byte[n];
        var s = seed;
        for (var i = 0; i < n; i++)
        {
            // xorshift32
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            r[i] = (byte)(s & 0xFF);
        }
        return r;
    }

    private static byte[] Genome(int n, uint seed)
    {
        var alphabet = "ACGT"u8.ToArray();
        var bytes = RandomBytes(n, seed);
        var r = new byte[n];
        for (var i = 0; i < n; i++) r[i] = alphabet[bytes[i] & 3];
        return r;
    }

    [Fact]
    public void Identical_sequences_single_match_100pct()
    {
        var a = Genome(1000, 1);
        var result = AnchorDiff.Compare<byte>(a, a);

        Assert.Equal(1000, result.ALength);
        Assert.Equal(1000, result.BLength);
        Assert.Equal(1.0, result.OverallIdentity, 5);
        Assert.Equal(0, result.IndelBytes);
        Assert.Equal(1000, result.AlignedLength);

        // The chain collapses identical anchors into one Match covering everything.
        var matches = result.Segments.Where(s => s.Type == DiffType.Match).ToList();
        Assert.NotEmpty(matches);
        Assert.Equal(1000, matches.Sum(s => s.Length));
        Assert.DoesNotContain(result.Segments, s => s.Type is DiffType.Insert or DiffType.Delete or DiffType.Replace);
    }

    [Fact]
    public void Single_point_substitution_emits_one_replace()
    {
        var a = Genome(1000, 7);
        var b = (byte[])a.Clone();
        b[500] = (byte)(b[500] == (byte)'A' ? 'C' : 'A'); // flip

        var result = AnchorDiff.Compare<byte>(a, b);

        Assert.True(result.OverallIdentity > 0.998, $"identity {result.OverallIdentity}");
        Assert.Equal(0, result.IndelBytes);

        var replaces = result.Segments.Where(s => s.Type == DiffType.Replace).ToList();
        Assert.NotEmpty(replaces);
        // Exactly one substitution byte in the aligned region.
        Assert.Equal(1, replaces.Sum(s => s.Mismatches));
    }

    [Fact]
    public void Insertion_emits_insert_segment_and_keeps_100pct_identity()
    {
        var a = Genome(1000, 3);
        var inserted = Genome(20, 99);
        var b = new byte[a.Length + inserted.Length];
        Array.Copy(a, 0, b, 0, 500);
        Array.Copy(inserted, 0, b, 500, inserted.Length);
        Array.Copy(a, 500, b, 500 + inserted.Length, 500);

        var result = AnchorDiff.Compare<byte>(a, b);

        // Identity is over aligned (Match + Replace) regions; indel excluded → still 100%.
        Assert.Equal(1.0, result.OverallIdentity, 5);
        Assert.Equal(20, result.IndelBytes);

        var inserts = result.Segments.Where(s => s.Type == DiffType.Insert).ToList();
        Assert.NotEmpty(inserts);
        Assert.Equal(20, inserts.Sum(s => s.Length));

        // A is fully covered by Match segments.
        var matchLen = result.Segments.Where(s => s.Type == DiffType.Match).Sum(s => s.Length);
        Assert.Equal(1000, matchLen);
    }

    [Fact]
    public void Deletion_emits_delete_segment()
    {
        var a = Genome(1000, 5);
        // B is A with bytes [500..520) removed.
        var b = new byte[a.Length - 20];
        Array.Copy(a, 0, b, 0, 500);
        Array.Copy(a, 520, b, 500, 480);

        var result = AnchorDiff.Compare<byte>(a, b);

        Assert.Equal(1.0, result.OverallIdentity, 5);
        Assert.Equal(20, result.IndelBytes);

        var deletes = result.Segments.Where(s => s.Type == DiffType.Delete).ToList();
        Assert.NotEmpty(deletes);
        Assert.Equal(20, deletes.Sum(s => s.Length));
    }

    [Fact]
    public void Unrelated_sequences_have_low_identity()
    {
        var a = RandomBytes(2000, 11);
        var b = RandomBytes(2000, 22);

        var result = AnchorDiff.Compare<byte>(a, b);

        Assert.True(result.OverallIdentity < 0.5, $"identity {result.OverallIdentity}");
    }

    [Fact]
    public void Mixed_gap_splits_into_replace_plus_delete()
    {
        // A: 1000 bp. B: at position ~500, delete 30 bp AND change 5 bp (left-aligned).
        var a = Genome(1000, 13);
        var b = new byte[a.Length - 30];
        Array.Copy(a, 0, b, 0, 500);
        // First 5 bp of the "change region": introduce 5 substitutions.
        for (var i = 0; i < 5; i++)
            b[500 + i] = (byte)(a[500 + i] == (byte)'A' ? 'C' : 'A');
        // Then skip the deleted 30 bp.
        Array.Copy(a, 500 + 5 + 30, b, 500 + 5, 1000 - 500 - 5 - 30);

        var result = AnchorDiff.Compare<byte>(a, b);

        // Aligned-region identity: ~995 matches / 1000 ≈ 0.995 (only the 5 substitutions count).
        Assert.True(result.OverallIdentity > 0.99, $"identity {result.OverallIdentity}");
        Assert.True(result.OverallIdentity <= 1.0);

        var deletes = result.Segments.Where(s => s.Type == DiffType.Delete).ToList();
        Assert.Equal(30, deletes.Sum(s => s.Length));

        var replaces = result.Segments.Where(s => s.Type == DiffType.Replace).ToList();
        Assert.Equal(5, replaces.Sum(s => s.Mismatches));
    }

    [Fact]
    public void Large_indel_does_not_collapse_post_gap_identity()
    {
        // The headline motivation: a big indel in the middle must NOT destroy the second
        // half's identity the way positional comparison does.
        var a = Genome(5000, 17);
        var b = new byte[a.Length - 1000];
        Array.Copy(a, 0, b, 0, 2000);
        Array.Copy(a, 3000, b, 2000, 2000);

        var result = AnchorDiff.Compare<byte>(a, b);

        // Second half (2000 bp after the gap) is identical → overall identity should
        // stay very high, whereas positional comparison would drop to ~25%.
        Assert.True(result.OverallIdentity > 0.99, $"identity {result.OverallIdentity}");
        Assert.Equal(1000, result.IndelBytes);
    }

    [Fact]
    public void Works_with_char_sequence()
    {
        var a = "ACGTACGTACGTACGT".ToCharArray();
        var result = AnchorDiff.Compare<char>(a, a);

        Assert.Equal(1.0, result.OverallIdentity, 5);
        Assert.Equal(0, result.IndelBytes);
    }

    [Fact]
    public void Empty_both_returns_identity_one()
    {
        var result = AnchorDiff.Compare<byte>([], []);
        Assert.Equal(1.0, result.OverallIdentity, 5);
        Assert.Empty(result.Segments);
    }

    [Fact]
    public void Min_anchor_length_can_be_tuned()
    {
        // Short anchors let us find matches even in modest-length input.
        var a = Genome(64, 23);
        var b = (byte[])a.Clone();
        var result = AnchorDiff.Compare<byte>(a, b, minAnchorLength: 8);
        Assert.Equal(1.0, result.OverallIdentity, 5);
    }

    [Fact]
    public void Repeated_blocks_anchor_to_distinct_B_regions()
    {
        // Regression: A and B both contain two identical copies of the same block,
        // separated by differing spacers. The B-side collision check must ensure
        // each A copy anchors to a distinct B copy (not both to B's first copy).
        var block = RandomBytes(100, 31);

        var a = new List<byte>();
        a.AddRange(block);
        for (var i = 0; i < 50; i++) a.Add(0xAA);
        a.AddRange(block);
        for (var i = 0; i < 50; i++) a.Add(0xBB);

        var b = new List<byte>();
        b.AddRange(block);
        for (var i = 0; i < 50; i++) b.Add(0xCC);
        b.AddRange(block);
        for (var i = 0; i < 50; i++) b.Add(0xDD);

        var result = AnchorDiff.Compare<byte>(a.ToArray(), b.ToArray(), minAnchorLength: 16);

        Assert.Equal(2, result.AnchorCount);
        // Both block copies should be recovered as Match segments totalling 200 bytes.
        var matchLen = result.Segments.Where(s => s.Type == DiffType.Match).Sum(s => s.Length);
        Assert.Equal(200, matchLen);
    }
}
