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

    [McpServerTool]
    [Description("BPE 分词分析。通过迭代合并高频碱基/氨基酸对发现序列保守基序。")]
    public string Bpe(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("目标词汇量（默认 64）")] int vocabSize = 64,
        [Description("显示前 N 个结果（默认 20）")] int topN = 20)
    {
        try { return BpeAnalyzer.Analyze(filePath, vocabSize, topN); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("LZ 字典分析。使用 LZ78/LZ77 分解发现序列重复元素词汇。")]
    public string Lz(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("模式: lz78（短语字典）, lz77（回溯匹配）")] string mode = "lz78",
        [Description("显示前 N 个结果（默认 20）")] int topN = 20)
    {
        try { return LzAnalyzer.Analyze(filePath, mode, topN); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("小波变换多分辨率分析。检测不同尺度下的序列结构（等GC区、外显子边界等）。")]
    public string Wavelet(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("分解层数（默认 4）")] int levels = 4,
        [Description("小波类型: haar, db4")] string wavelet = "haar",
        [Description("编码: raw, gc, hydrophobicity")] string encoding = "gc")
    {
        try { return WaveletAnalyzer.Analyze(filePath, levels, wavelet, encoding); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("倒谱分析。检测频谱中隐藏的周期性结构。")]
    public string Cepstrum(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("编码: raw, gc")] string encoding = "gc",
        [Description("峰值检测阈值（默认 2.0）")] double threshold = 2.0)
    {
        try { return CepstrumAnalyzer.Analyze(filePath, encoding, threshold); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("符合指数分析。衡量序列组成偏倚，检测编码区 3-周期性。")]
    public string Ioc(
        [Description("FASTA/FASTQ 文件路径")] string filePath)
    {
        try { return IocAnalyzer.Analyze(filePath); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("排列熵分析。度量基因组局部复杂度，对绝对值偏移不敏感。")]
    public string PermEntropy(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("最大阶数（默认 7）")] int maxOrder = 7)
    {
        try { return PermEntropyAnalyzer.Analyze(filePath, maxOrder); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("频谱熵与 1/f 噪声分析。区分周期性、随机性和结构化序列区域。")]
    public string SpectralEntropy(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("编码: raw, gc, hydrophobicity")] string encoding = "gc")
    {
        try { return SpectralEntropyAnalyzer.Analyze(filePath, encoding); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    // ── Bio-specific tools (M6) ──

    [McpServerTool]
    [Description("生成互补链或反向互补链。")]
    public string Complement(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("是否反向互补（默认 true）")] bool reverse = true)
    {
        try { return ComplementAnalyzer.Analyze(filePath, reverse); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("将 DNA/RNA 序列翻译为蛋白质。支持单框和六框翻译。")]
    public string Translate(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("阅读框（0/1/2）")] int frame = 0,
        [Description("翻译全部 6 框")] bool allFrames = false)
    {
        try { return TranslateAnalyzer.Analyze(filePath, frame, allFrames); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("查找开放阅读框（ORF）。扫描全部 6 个阅读框，寻找起始密码子到终止密码子之间的区域。")]
    public string Orf(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("最小 ORF 长度（bp，默认 100）")] int minLength = 100)
    {
        try { return OrfAnalyzer.Analyze(filePath, minLength); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("密码子使用频率表与 RSCU 偏倚分析。")]
    public string CodonUsage(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("阅读框（0/1/2）")] int frame = 0)
    {
        try { return CodonUsageAnalyzer.Analyze(filePath, frame); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("GC 含量滑动窗口剖面。")]
    public string GcProfile(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("窗口大小（默认 100）")] int windowSize = 100,
        [Description("步长（0=半窗口）")] int step = 0)
    {
        try { return GcProfileAnalyzer.Analyze(filePath, windowSize, step); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("在序列中搜索 IUPAC 模式（支持模糊碱基：N=任意, R=A/G, Y=C/T 等）。")]
    public string Search(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("IUPAC 搜索模式（如 ATG, ATR, NATG）")] string pattern,
        [Description("同时搜索反向互补链")] bool includeReverse = false)
    {
        try { return SearchAnalyzer.Analyze(filePath, pattern, includeReverse); }
        catch (Exception ex) { return $"分析失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("序列哈希指纹。用于去重和快速比对筛选。")]
    public string Fingerprint(
        [Description("FASTA/FASTQ 文件路径")] string filePath)
    {
        try { return FingerprintAnalyzer.Analyze(filePath); }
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
