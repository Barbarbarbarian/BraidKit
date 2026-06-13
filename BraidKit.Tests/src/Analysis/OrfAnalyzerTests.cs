using BraidKit.Core.Analysis;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.Analysis;

public class OrfAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public OrfAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_orf_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    [Fact]
    public void ReverseStrandOrf_HasStartBeforeEnd()
    {
        // Build a forward ORF, then reverse-complement the whole thing so the ORF now lies
        // on the minus strand of the input. Before the fix the reverse-strand row reported
        // Start == End (both derived from the ATG); after the fix Start < End.
        var orf = "ATG" + string.Concat(Enumerable.Repeat("GCA", 40)) + "TAA"; // 126 bp
        var rcBytes = NucleotideHelper.GetReverseComplement(NucleotideHelper.Parse(orf));
        File.WriteAllText(Path.Combine(_tmpDir, "rc.fasta"),
            $">rc\n{NucleotideHelper.ToString(rcBytes, SequenceType.DNA)}\n");

        var report = OrfAnalyzer.Analyze(Path.Combine(_tmpDir, "rc.fasta"), minLength: 100);

        var row = report.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.Length > 0 && char.IsDigit(l[0]) && l.Contains(" -"));
        Assert.True(row is not null, "expected a minus-strand ORF row in the report");

        var parts = row!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Columns: #  Frame  Start  End  Length  Codons  aa
        int start = int.Parse(parts[2]);
        int end = int.Parse(parts[3]);
        int len = int.Parse(parts[4]);
        Assert.True(end > start, $"reverse-strand ORF must have End ({end}) > Start ({start})");
        Assert.Equal(len, end - start + 1);
    }

    [Fact]
    public void ForwardStrandOrf_IsReported()
    {
        var orf = "ATG" + string.Concat(Enumerable.Repeat("GCA", 40)) + "TAA";
        File.WriteAllText(Path.Combine(_tmpDir, "fwd.fasta"), $">fwd\n{orf}\n");
        var report = OrfAnalyzer.Analyze(Path.Combine(_tmpDir, "fwd.fasta"), minLength: 100);
        Assert.DoesNotContain("No ORFs meeting", report);
        Assert.Contains("+1", report);
    }
}
