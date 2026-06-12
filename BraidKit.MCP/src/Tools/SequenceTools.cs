using System.ComponentModel;
using BraidKit.Core.Analysis;
using BraidKit.Core.DataSource;
using ModelContextProtocol.Server;

namespace BraidKit.MCP.Tools;

internal class SequenceTools
{
    private static readonly HttpClient _http = new();

    private static readonly Dictionary<string, ISequenceService> _services = new()
    {
        ["ncbi"] = new NcbiService(_http),
        ["ensembl"] = new EnsemblService(_http),
        ["uniprot"] = new UniProtService(_http),
    };

    // ── Online data retrieval ──

    [McpServerTool]
    [Description("搜索序列数据库（NCBI GenBank / Ensembl / UniProt），返回序列元信息。")]
    public async Task<string> SearchSequence(
        string database, string query, int maxResults = 20, string? organism = null)
    {
        if (!_services.TryGetValue(database.ToLowerInvariant(), out var service))
            return $"不支持的数据库: {database}。支持: {string.Join(", ", _services.Keys)}";

        var result = await service.SearchAsync(new SeqSearchRequest
        {
            Query = query, Database = database, MaxResults = maxResults, Organism = organism,
        });

        if (result.Records.Count == 0)
            return $"未找到与 '{query}' 相关的序列。";

        var lines = new List<string> { $"共找到 {result.TotalCount} 条结果，显示前 {result.Records.Count} 条", "" };
        for (int i = 0; i < result.Records.Count; i++)
        {
            var r = result.Records[i];
            lines.Add($"{i + 1}. {r.Accession}");
            if (r.Name is not null) lines.Add($"   名称: {r.Name}");
            if (r.Organism is not null) lines.Add($"   物种: {r.Organism}");
            if (r.SequenceType is not null) lines.Add($"   类型: {r.SequenceType}");
            lines.Add($"   长度: {r.Length:N0} bp/aa");
            if (r.Url is not null) lines.Add($"   URL:  {r.Url}");
            lines.Add("");
        }
        return string.Join("\n", lines);
    }

    [McpServerTool]
    [Description("按 accession 编号下载序列，保存为 FASTA 文件。")]
    public async Task<string> FetchSequence(string database, string id, string outputDir)
    {
        if (!_services.TryGetValue(database.ToLowerInvariant(), out var service))
            return $"不支持的数据库: {database}。支持: {string.Join(", ", _services.Keys)}";
        if (!Directory.Exists(outputDir))
            return $"目录不存在: {outputDir}";

        try
        {
            var record = await service.FetchSequenceAsync(id);
            if (record is null || record.Sequence is null)
                return $"未找到序列: {id}";

            var filename = $"{SanitizeFilename(record.Accession)}.fasta";
            var path = Path.Combine(outputDir, filename);
            using var writer = new StreamWriter(path);
            writer.WriteLine($">{record.Accession} {record.Name ?? ""} [{record.Organism ?? ""}]");
            WriteFastaLines(writer, record.Sequence);

            var lines = new List<string> { $"已保存: {path} ({record.Sequence.Length:N0} bp/aa)" };
            lines.Add($"Accession: {record.Accession}");
            lines.Add($"Database:  {record.Database}");
            if (record.Organism is not null) lines.Add($"Organism:  {record.Organism}");
            if (record.Url is not null) lines.Add($"URL:       {record.Url}");
            return string.Join("\n", lines);
        }
        catch (Exception ex) { return $"获取序列失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("列出可用的序列数据库及其说明。")]
    public string Databases() => string.Join("\n",
        "可用数据库:", "",
        "  ncbi     NCBI GenBank — 核酸与蛋白质序列",
        "  ensembl  Ensembl — 基因组序列、转录本、基因注释",
        "  uniprot  UniProt — 蛋白质序列、功能注释");

    // ── Analysis tools ──

    [McpServerTool]
    [Description("k-mer 频率统计、熵、Zipf 幂律分析。用于密码子使用表、序列特征发现。")]
    public string Kmer(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("最大 n-gram 大小（默认 6）")] int maxN = 6)
    {
        try { return KmerAnalyzer.Analyze(filePath, maxN); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("滑动窗口熵剖面。用于 GC 含量分析、编码/非编码区边界检测。")]
    public string Entropy(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("窗口大小（默认 100）")] int windowSize = 100,
        [Description("步长（0=自动）")] int step = 0,
        [Description("编码方式: raw（原始值）, gc（GC bias: G/C=1, A/T=0）")] string encoding = "raw")
    {
        try { return EntropyAnalyzer.Analyze(filePath, windowSize, step, encoding); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("自相关与周期性检测。用于检测密码子周期(3bp)、核小体重复(~147bp)等。")]
    public string Autocorrelation(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("最大滞后值（默认 50）")] int maxLag = 50,
        [Description("编码方式: raw, gc, hydrophobicity")] string encoding = "raw")
    {
        try { return AutocorrAnalyzer.Analyze(filePath, maxLag, encoding); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("游程长度分析。用于检测同聚物（poly-A 尾巴、单碱基串联重复等）。")]
    public string RunLength(
        [Description("FASTA/FASTQ 文件路径")] string filePath)
    {
        try { return RunLengthAnalyzer.Analyze(filePath); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("重复序列检测。使用后缀数组检测串联重复、微卫星、SINE/LINE 等重复元件。")]
    public string Repeats(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("最小重复长度（默认 10）")] int minLength = 10,
        [Description("显示前 N 个结果（默认 20）")] int topN = 20)
    {
        try { return RepeatsAnalyzer.Analyze(filePath, minLength, topN); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("序列比对与差异检测。比较两条序列的编辑距离，定位 SNP 和 indel。")]
    public string Compare(
        [Description("第一条序列的 FASTA/FASTQ 文件路径")] string fileA,
        [Description("第二条序列的 FASTA/FASTQ 文件路径")] string fileB,
        [Description("差异位点上下文显示长度（默认 5）")] int contextSize = 5)
    {
        try { return CompareAnalyzer.Analyze(fileA, fileB, contextSize); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("逐点互信息分析。检测碱基/氨基酸之间的位置关联。支持多尺度分析。")]
    public string Pmi(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("窗口大小（默认 10）")] int windowSize = 10,
        [Description("模式: single（单尺度）, multi（多尺度 DNA 预设）")] string mode = "single",
        [Description("显示前 N 对（默认 20）")] int topN = 20)
    {
        try { return PmiAnalyzer.Analyze(filePath, windowSize, mode, topN); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("计算多条序列间的归一化压缩距离（NCD）矩阵。")]
    public string Ncd(
        [Description("两个或多个 FASTA/FASTQ 文件路径")] string[] filePaths)
    {
        try { return NcdAnalyzer.Analyze(filePaths); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("基于 NCD 距离矩阵构建系统发育树（UPGMA 聚类），输出 Newick 格式。")]
    public string Phylogeny(
        [Description("三个或多个 FASTA/FASTQ 文件路径")] string[] filePaths)
    {
        try { return PhylogenyAnalyzer.Analyze(filePaths); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    // ── Helpers ──

    private static void WriteFastaLines(StreamWriter writer, string seq, int lineLen = 70)
    {
        for (int i = 0; i < seq.Length; i += lineLen)
        {
            var len = Math.Min(lineLen, seq.Length - i);
            writer.WriteLine(seq.AsSpan(i, len));
        }
    }

    private static string SanitizeFilename(string accession)
    {
        var chars = accession.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (Path.GetInvalidFileNameChars().Contains(chars[i])) chars[i] = '_';
        return new string(chars);
    }
}
