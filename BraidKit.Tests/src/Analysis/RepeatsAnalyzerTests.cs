using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class RepeatsAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public RepeatsAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_repeats_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    [Fact]
    public void TandemRepeat_IsFound()
    {
        // Smoke test guarding the dedup-key change (tuple (start,len) instead of a collision-prone
        // content hash): repeats must still be discovered and counted.
        var seq = string.Concat(Enumerable.Repeat("ATG", 40)); // 120 bp, strong tandem repeat
        var path = Path.Combine(_tmpDir, "r.fasta");
        File.WriteAllText(path, $">r\n{seq}\n");

        var report = RepeatsAnalyzer.Analyze(path, minLength: 3);
        Assert.DoesNotContain("No significant repeats", report);
    }

    [Fact]
    public void Join_DetectsCrossContigRepeat()
    {
        // BK-5: an exact repeat split across two contigs of a draft assembly. Per-record mode
        // sees one copy per contig — nothing. Join mode must see the pair and report both
        // occurrences as contig:position.
        const string unit = "ACGTAGCTTAAGGCATCGTATGACCAGTAAC"; // 31 bp
        var path = Path.Combine(_tmpDir, "multi.fasta");
        File.WriteAllText(path, $">ctg1 some assembly\n{Filler(120, 1)}{unit}{Filler(131, 2)}\n>ctg2\n{Filler(97, 3)}{unit}{Filler(150, 4)}\n");

        var perRecord = RepeatsAnalyzer.Analyze(path, minLength: 30);
        Assert.Contains("No significant repeats", perRecord); // each contig alone: single copy

        var joined = RepeatsAnalyzer.Analyze(path, minLength: 30, join: true);
        Assert.Contains("Joined repeat analysis (2 records", joined);
        Assert.Contains("ctg1:", joined);
        Assert.Contains("ctg2:", joined);
        Assert.DoesNotContain("No significant repeats", joined);
    }

    [Fact]
    public void Join_FiltersSpacerDerivedRepeats()
    {
        // N-vs-N matching makes every 150N spacer a perfect repeat family — the join's own
        // construction artifact. It must be filtered out of the table (and disclosed).
        var path = Path.Combine(_tmpDir, "multi2.fasta");
        File.WriteAllText(path, $">ctg1\n{Filler(200, 11)}\n>ctg2\n{Filler(210, 12)}\n>ctg3\n{Filler(190, 13)}\n");

        var joined = RepeatsAnalyzer.Analyze(path, minLength: 30, join: true);

        // Both the footer ("Spacer-derived repeats filtered: N") and the empty-result early
        // exit ("(N spacer-derived repeat(s) filtered out.)") count as disclosure.
        Assert.Contains("pacer-derived", joined);
        Assert.DoesNotContain("NNNNNN", joined); // no all-N preview rows
    }

    [Fact]
    public void Join_ProteinInput_IsRejected()
    {
        // An N spacer is an Asn run against protein — silently poisoning every match. Refuse.
        var path = Path.Combine(_tmpDir, "prot.fasta");
        File.WriteAllText(path, ">p1\nMTEYKLVVVGAGGVGKSALTIQLIQNHFVDEYDPTIEDSYRKQVVIDGETCLLDILDTAGQEEYSAMRDQYMRTGEGFLCVFAINNTKSFEDIHQYREQIKRVKDSDDVPMVRVLNFL\n");

        var joined = RepeatsAnalyzer.Analyze(path, minLength: 10, join: true);

        Assert.Contains("nucleotide", joined);
    }

    /// <summary>Deterministic pseudo-random filler (xorshift32): no internal repeats long enough to
    /// matter. Warm-up round decorrelates adjacent seeds (bare `seed | 1` made 2 and 3 collide).</summary>
    private static string Filler(int length, uint seed = 0x2F6E2B1u)
    {
        var chars = new char[length];
        uint state = seed == 0 ? 0x9E3779B9u : seed;
        var bases = "ACGT";
        state ^= state << 13; state ^= state >> 17; state ^= state << 5; // warm-up
        for (var i = 0; i < length; i++)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            chars[i] = bases[(int)(state >> 30) & 3];
        }
        return new string(chars);
    }
}
