using System.ComponentModel;
using BraidKit.Core.Analysis;
using BraidKit.Core.DataSource;
using BraidKit.Core.IO;
using ModelContextProtocol.Server;

namespace BraidKit.MCP.Tools;

internal class SequenceTools
{
    // Shared handler for the non-NCBI services (ensembl/uniprot/cbioportal). NCBI gets its own
    // client so ServiceFactory can stack NcbiHttpHandler (retry + NCBI_API_KEY) on top of the same
    // connection-pool config. Per the CBioPortal Timeout incident, never mutate a shared client's
    // Timeout — handlers compose without polluting shared state.
    private static readonly HttpMessageHandler _handler = new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    };

    // Built from ServiceFactory so MCP and CLI expose the same database set (cannot drift —
    // e.g. cbioportal used to be CLI-only). The handler overload lets ServiceFactory stack
    // NcbiHttpHandler onto our SocketsHttpHandler for ncbi (retry + API key), and wrap the same
    // handler directly for the other three databases.
    private static readonly Dictionary<string, ISequenceService> _services = BuildServices();

    private static Dictionary<string, ISequenceService> BuildServices()
    {
        var dict = new Dictionary<string, ISequenceService>();
        foreach (var db in ServiceFactory.KnownDatabases)
        {
            var svc = ServiceFactory.Create(db, _handler);
            if (svc is not null) dict[db] = svc;
        }
        return dict;
    }

    // ── Online data retrieval ──

    [McpServerTool]
    [Description("搜索序列数据库（NCBI GenBank / Ensembl / UniProt），返回序列元信息。")]
    public async Task<string> SearchSequence(
        string database, string query, int maxResults = 20, string? organism = null)
    {
        if (!_services.TryGetValue(database.ToLowerInvariant(), out var service))
            return $"不支持的数据库: {database}。支持: {string.Join(", ", _services.Keys)}";

        try
        {
            var result = await service.SearchAsync(new SeqSearchRequest
            {
                Query = query, Database = database, MaxResults = maxResults, Organism = organism,
            });

            if (result.Records.Count == 0)
                return $"未找到与 '{query}' 相关的序列。";

            var lines = new List<string>();
            // Surface soft validation warnings (e.g. species mismatch) before the result rows so
            // the agent sees them first — they flag results that look right but may be off-species.
            foreach (var w in result.Warnings)
                lines.Add($"⚠ {w}");
            if (result.Warnings.Count > 0) lines.Add("");

            lines.Add($"共找到 {result.TotalCount} 条结果，显示前 {result.Records.Count} 条");
            lines.Add("");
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
            return McpOutput.Truncate(string.Join("\n", lines));
        }
        catch (Exception ex)
        {
            return $"搜索失败（{database}）: {ex.Message}";
        }
    }

    // Typed NCBI service for GenBank flatfile fetch (fetch format=genbank) — the annotated text
    // doesn't fit ISequenceService's SeqRecord shape. Shares the pooled handler; stacks
    // NcbiHttpHandler via the factory like every other NCBI path.
    private static NcbiService _ncbi = null!;

    private static NcbiService Ncbi => _ncbi is null
        ? _ncbi = ServiceFactory.CreateNcbiService(_handler)
        : _ncbi;

    [McpServerTool]
    [Description("按 accession 编号下载序列，保存为 FASTA 文件；format=genbank 时保存 NCBI 注释 flatfile（含 FEATURES /product 与 /translation，仅 ncbi 库）。")]
    public async Task<string> FetchSequence(
        string database, string id, string outputDir,
        [Description("输出格式：fasta（默认）或 genbank（注释 flatfile，仅 ncbi）")] string format = "fasta")
    {
        var fmt = format.ToLowerInvariant();
        if (fmt is not ("fasta" or "genbank"))
            return $"不支持的格式: {format}。支持: fasta, genbank";
        if (fmt == "genbank" && !database.Equals("ncbi", StringComparison.OrdinalIgnoreCase))
            return "genbank 格式仅支持 ncbi 库（Ensembl/UniProt 无 GenBank flatfile）。";

        if (!_services.TryGetValue(database.ToLowerInvariant(), out var service))
            return $"不支持的数据库: {database}。支持: {string.Join(", ", _services.Keys)}";
        if (!Directory.Exists(outputDir))
            return $"目录不存在: {outputDir}";

        try
        {
            if (fmt == "genbank")
            {
                var gbText = await Ncbi.FetchGenBankTextAsync(id);
                if (string.IsNullOrWhiteSpace(gbText))
                    return $"未找到记录: {id}";
                // Every GenBank flatfile starts with LOCUS; NCBI reports unknown ids as an
                // HTTP 200 error page ("Failed to understand id") — never save that as .gb.
                if (!gbText.TrimStart().StartsWith("LOCUS", StringComparison.Ordinal))
                    return $"NCBI 未返回 GenBank flatfile（id 未知或服务端错误）: {id}";

                var gbPath = Path.Combine(outputDir, $"{SanitizeFilename(id)}.gb");
                await File.WriteAllTextAsync(gbPath, gbText);
                return McpOutput.Truncate(string.Join("\n",
                    $"已保存: {gbPath} ({gbText.Length:N0} chars)",
                    "提示: flatfile 含 FEATURES 注释（gene/CDS/product/translation），可用 --region 在 CLI 端做区间抓取"));
            }
            var record = await service.FetchSequenceAsync(id);
            if (record is null || record.Sequence is null)
                return $"未找到序列: {id}";

            var filename = $"{SanitizeFilename(record.Accession)}.fasta";
            var path = Path.Combine(outputDir, filename);
            using var writer = new StreamWriter(path);
            FastaWriter.Write(writer, record.Accession, record.Name, record.Organism, record.Sequence);

            var lines = new List<string>();
            // Surface accession-vs-description warnings before the success summary so the agent
            // sees them even if it stops reading at the "已保存" line.
            foreach (var w in record.Warnings)
                lines.Add($"⚠ {w}");
            lines.Add($"已保存: {path} ({record.Sequence.Length:N0} bp/aa)");
            lines.Add($"Accession: {record.Accession}");
            lines.Add($"Database:  {record.Database}");
            if (record.Organism is not null) lines.Add($"Organism:  {record.Organism}");
            if (record.Url is not null) lines.Add($"URL:       {record.Url}");
            return McpOutput.Truncate(string.Join("\n", lines));
        }
        catch (Exception ex) { return $"获取序列失败: {ex.Message}"; }
    }

    [McpServerTool]
    [Description("列出可用的序列数据库及其说明。")]
    public string Databases() => string.Join("\n",
        "可用数据库:", "",
        "  ncbi       NCBI GenBank — 核酸与蛋白质序列",
        "  ensembl    Ensembl — 基因组序列、转录本、基因注释",
        "  uniprot    UniProt — 蛋白质序列、功能注释",
        "  cbioportal cBioPortal — TCGA 肿瘤突变数据");

    // ── Analysis tools ──

    [McpServerTool]
    [Description("k-mer 频率统计、熵、Zipf 幂律分析。用于密码子使用表、序列特征发现。aggregate/shuffleControl 用于多记录文件：池化为单一分布，shuffleControl 额外给同组成洗牌零上下文对照（S_k = 组成之外的每碱基上下文结构）。")]
    public string Kmer(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("最大 n-gram 大小（默认 6）")] int maxN = 6,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false,
        [Description("翻译为蛋白质后再统计")] bool translate = false,
        [Description("池化所有记录为单一 k-mer 频率分布（记录边界接缝 k-mer 计入）")] bool aggregate = false,
        [Description("同组成洗牌零上下文对照；S_k = Cond.H_shuf − Cond.H_real = 组成之外的每碱基上下文结构（多记录文件隐含聚合）")] bool shuffleControl = false)
        => McpOutput.Truncate(KmerAnalyzer.Analyze(filePath, maxN, start, end, cds: cds, translate: translate, aggregate: aggregate, shuffleControl: shuffleControl));

    [McpServerTool]
    [Description("熵分析。归一化熵值、自适应分段、组成异常区域检测。整体熵默认排除歧义码（N/IUPAC/gap），占比 >5% 时警告；滑动窗口始终保留歧义码。summary 模式每条记录一行并给汇总块，适合多记录文件。")]
    public string Entropy(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("窗口大小（0=自动缩放）")] int windowSize = 0,
        [Description("步长（0=自动）")] int step = 0,
        [Description("编码方式: raw（原始值）, gc（GC bias）")] string encoding = "raw",
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false,
        [Description("整体熵是否包含歧义码（默认 false=排除；滑动窗口始终包含）")] bool includeAmbiguous = false,
        [Description("summary 模式：每条记录一行 + min/median/mean/max 汇总块（适合多记录文件）")] bool summary = false)
        => McpOutput.Truncate(EntropyAnalyzer.Analyze(filePath, windowSize, step, encoding, start, end, cds: cds, includeAmbiguous: includeAmbiguous, summary: summary));

    [McpServerTool]
    [Description("自相关与周期性检测。用于检测密码子周期(3bp)、核小体重复(~147bp)等。")]
    public string Autocorrelation(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("最大滞后值（默认 50）")] int maxLag = 50,
        [Description("编码方式: raw, gc, hydrophobicity")] string encoding = "raw",
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(AutocorrAnalyzer.Analyze(filePath, maxLag, encoding, start, end, cds: cds));

    [McpServerTool]
    [Description("游程长度分析。用于检测同聚物（poly-A 尾巴、单碱基串联重复等）。")]
    public string RunLength(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(RunLengthAnalyzer.Analyze(filePath, start, end, cds: cds));

    [McpServerTool]
    [Description("重复序列检测。使用后缀数组检测串联重复、微卫星、SINE/LINE 等重复元件。join=true 拼接全部 record（150N 间隔）检测跨 contig 重复（多 contig 组装），occurrence 标注为 contig:position。")]
    public string Repeats(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("最小重复长度（默认 10）")] int minLength = 10,
        [Description("显示前 N 个结果（默认 20）")] int topN = 20,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false,
        [Description("拼接全部 record（150N 间隔）检测跨 contig 重复")] bool join = false)
        => McpOutput.Truncate(RepeatsAnalyzer.Analyze(filePath, minLength, topN, start, end, cds: cds, join: join));

    [McpServerTool]
    [Description("规律间距重复阵列检测（CRISPR/ART/DGR 式）：错配容忍的拷贝 + 近恒定间距链 + shuffle 显著性。与 repeats（哪些模式重复出现）不同，回答\"拷贝是否排成阵列\"。GenBank 输入自动排除编码重复并报告回文核心。")]
    public string RepeatArray(
        [Description("FASTA/FASTQ/GenBank 文件路径")] string filePath,
        [Description("每阵列最少拷贝数（默认 3）")] int minCopies = 3,
        [Description("种子词长 4-16（默认 10）")] int seedLen = 10,
        [Description("拷贝与种子最大错配数（默认 1）")] int mismatch = 1,
        [Description("最小起始距（默认 60）")] int spacingMin = 60,
        [Description("最大起始距（默认 600）")] int spacingMax = 600,
        [Description("shuffle 零假设次数（默认 100，0=跳过检验）")] int shuffles = 100,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0)
        => McpOutput.Truncate(RepeatArrayAnalyzer.Analyze(filePath, minCopies, seedLen, mismatch, spacingMin, spacingMax, shuffles, start, end));

    [McpServerTool]
    [Description("逐点互信息分析。检测碱基/氨基酸之间的位置关联。支持多尺度分析。")]
    public string Pmi(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("窗口大小（默认 10）")] int windowSize = 10,
        [Description("模式: single（单尺度）, multi（多尺度 DNA 预设）, bpe（BPE 分词后 PMI）")] string mode = "single",
        [Description("显示前 N 对（默认 20）")] int topN = 20,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("BPE 词汇量（mode=bpe 时，默认 64）")] int bpeVocab = 64,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(PmiAnalyzer.Analyze(filePath, windowSize, mode, topN, start, end, cds, bpeVocab));

    [McpServerTool]
    [Description("计算多条序列间的归一化压缩距离（NCD）矩阵。")]
    public string Ncd(
        [Description("两个或多个 FASTA/FASTQ 文件路径")] string[] filePaths)
        => McpOutput.Truncate(NcdAnalyzer.Analyze(filePaths));

    [McpServerTool]
    [Description("基于序列距离构建系统发育树（UPGMA 聚类），输出 Newick。method=ncd（压缩距离，适合近重复/变异序列）或 kmer（k-mer 组成距离，适合中度分化序列，比 NCD 更有区分度）。")]
    public string Phylogeny(
        [Description("三个或多个 FASTA/FASTQ 文件路径")] string[] filePaths,
        [Description("距离方法: ncd（压缩，近重复）| kmer（k-mer 组成，中度分化）。默认 ncd")] string method = "ncd",
        [Description("k-mer 大小（method=kmer）。默认 5")] int k = 5,
        [Description("k-mer 度量（method=kmer）: js（Jensen-Shannon）| cos（余弦）。默认 js")] string metric = "js")
        => McpOutput.Truncate(PhylogenyAnalyzer.Analyze(filePaths, method, k, metric));

    [McpServerTool]
    [Description("位置语法分析。在多条序列中发现位置特异性 k-mer，识别固定位置出现的保守基序。")]
    public string PositionGrammar(
        [Description("包含多条序列的 FASTA 文件路径")] string filePath,
        [Description("K-mer 大小（默认 6）")] int kmerSize = 6,
        [Description("位置分箱数（默认 10）")] int bins = 10,
        [Description("显示前 N 个结果（默认 20）")] int topN = 20)
        => McpOutput.Truncate(PositionGrammarAnalyzer.Analyze(filePath, kmerSize, bins, topN));

    [McpServerTool]
    [Description("BPE 分词分析。通过迭代合并高频碱基/氨基酸对发现序列保守基序。")]
    public string Bpe(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("目标词汇量（默认 64）")] int vocabSize = 64,
        [Description("显示前 N 个结果（默认 20）")] int topN = 20,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(BpeAnalyzer.Analyze(filePath, vocabSize, topN, start, end, cds: cds));

    [McpServerTool]
    [Description("星式比对保守谱：每条参照全局比对到中心序列（Needleman-Wunsch，BLOSUM62），逐中心位点统计参照残基分布——回答\"参照面板在该列放什么\"（跨参照不变位点统计）。按中心残基分组给出共识匹配数（如 P 位点 74/77 共识=P）。")]
    public string Msa(
        [Description("中心（hub）序列文件，蛋白 FASTA，取首条")] string centerFilePath,
        [Description("参照面板文件，多记录蛋白 FASTA")] string refsFilePath,
        [Description("gap open 罚分（默认 11）")] int gapOpen = 11,
        [Description("gap extend 罚分（默认 1）")] int gapExtend = 1,
        [Description("显示最不保守的 N 个位点（默认 20）")] int bottom = 20,
        [Description("打印全部中心位点")] bool full = false)
        => McpOutput.Truncate(StarAlignAnalyzer.Analyze(centerFilePath, refsFilePath, gapOpen, gapExtend, bottom, full));

    [McpServerTool]
    [Description("Dot Plot 比较。生成两条序列的二维相似度矩阵，可视化同源区域和重复结构。format=pairs 直接列出 top-N 高相似窗口对（坐标+identity）——定位 diverged 重复对（如 DGR TR/VR）比 ASCII 矩阵可靠；join=true 拼接多 record（150N 间隔）跨 contig 比较。")]    public string DotPlot(
        [Description("第一条序列的 FASTA/FASTQ 文件路径")] string fileA,
        [Description("第二条序列文件（省略则自比较）")] string? fileB = null,
        [Description("滑动窗口大小（默认 100）")] int windowSize = 100,
        [Description("步长（默认 50）")] int stepSize = 50,
        [Description("输出格式: ascii, data, pairs（top 相似窗口对列表）")] string format = "ascii",
        [Description("输出宽度（默认 60）")] int width = 60,
        [Description("format=pairs 时返回的对数（默认 10）")] int topN = 10,
        [Description("format=pairs 时的相似度下限（默认 0.5；diverged 重复对 ~0.7-0.8，随机 DNA ~0.25-0.4）")] double minSimilarity = 0.5,
        [Description("拼接多 record（150N 间隔）跨 contig 比较")] bool join = false)
        => McpOutput.Truncate(DotPlotAnalyzer.Analyze(fileA, fileB, windowSize, stepSize, format, width, topN, minSimilarity, join));

    [McpServerTool]
    [Description("LZ 字典分析。使用 LZ78/LZ77 分解发现序列重复元素词汇。")]
    public string Lz(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("模式: lz78（短语字典）, lz77（回溯匹配）")] string mode = "lz78",
        [Description("显示前 N 个结果（默认 20）")] int topN = 20,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(LzAnalyzer.Analyze(filePath, mode, topN, start, end, cds: cds));

    [McpServerTool]
    [Description("小波变换多分辨率分析。检测不同尺度下的序列结构（等GC区、外显子边界等）。")]
    public string Wavelet(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("分解层数（默认 4）")] int levels = 4,
        [Description("小波类型: haar, db4")] string wavelet = "haar",
        [Description("编码: raw, gc, hydrophobicity")] string encoding = "gc",
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(WaveletAnalyzer.Analyze(filePath, levels, wavelet, encoding, start, end, cds: cds));

    [McpServerTool]
    [Description("排列熵分析。度量基因组局部复杂度，对绝对值偏移不敏感。")]
    public string PermEntropy(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("最大阶数（默认 7）")] int maxOrder = 7,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(PermEntropyAnalyzer.Analyze(filePath, maxOrder, start, end, cds: cds));

    [McpServerTool]
    [Description("频谱熵与 1/f 噪声分析。区分周期性、随机性和结构化序列区域。")]
    public string SpectralEntropy(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("编码: raw, gc, hydrophobicity")] string encoding = "gc",
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(SpectralEntropyAnalyzer.Analyze(filePath, encoding, start, end, cds: cds));

    // ── Bio-specific tools ──

    [McpServerTool]
    [Description("生成互补链或反向互补链。")]
    public string Complement(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("是否反向互补（默认 true）")] bool reverse = true,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(ComplementAnalyzer.Analyze(filePath, reverse, start, end, cds: cds));

    [McpServerTool]
    [Description("将 DNA/RNA 序列翻译为蛋白质。支持单框和六框翻译。")]
    public string Translate(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("阅读框（1/2/3）")] int frame = 1,
        [Description("翻译全部 6 框")] bool allFrames = false,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false,
        [Description("NCBI 遗传密码表号（0=自动）")] int table = 0,
        [Description("自定义变长密码子表文件路径（每行 CODON AA，最长前缀匹配消费——假设检验用，如四联体码）")] string? codeFile = null)
        => McpOutput.Truncate(TranslateAnalyzer.Analyze(filePath, frame - 1, allFrames, start, end, cds: cds, table: table, codeFile: codeFile));

    [McpServerTool]
    [Description("查找开放阅读框（ORF）。扫描全部 6 个阅读框，寻找起始密码子到终止密码子之间的区域。")]
    public string Orf(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("最小 ORF 长度（bp，默认 100）")] int minLength = 100,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false,
        [Description("NCBI 遗传密码表（1=标准，2=脊椎动物线粒体）。0=自动")] int table = 0)
        => McpOutput.Truncate(OrfAnalyzer.Analyze(filePath, minLength, start, end, cds: cds, table: table));

    [McpServerTool]
    [Description("密码子使用频率表与 RSCU 偏倚分析。")]
    public string CodonUsage(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("阅读框（1/2/3）")] int frame = 1,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false,
        [Description("NCBI 遗传密码表（1=标准，2=脊椎动物线粒体）。0=自动")] int table = 0)
        => McpOutput.Truncate(CodonUsageAnalyzer.Analyze(filePath, frame - 1, start, end, cds: cds, table: table));

    [McpServerTool]
    [Description("GC 含量滑动窗口剖面。skew=true 输出 GC skew (G-C)/(G+C)（链偏置/复制起点信号）；fourD=true 限定四重简并位点（蛋白选择不可见，纯突变史信号，自动窗口 ≥1kb）。")]
    public string GcProfile(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("窗口大小（0=自动）")] int windowSize = 0,
        [Description("步长（0=自动）")] int step = 0,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false,
        [Description("GC skew (G-C)/(G+C) 替代 GC%")] bool skew = false,
        [Description("skew 限定四重简并第 3 位（预测基因面板，自动窗口 ≥1kb）")] bool fourD = false)
        => McpOutput.Truncate(GcProfileAnalyzer.Analyze(filePath, windowSize, step, start, end, cds: cds, skew: skew, fourD: fourD));

    [McpServerTool]
    [Description("在序列中搜索 IUPAC 模式（支持模糊碱基：N=任意, R=A/G, Y=C/T 等）。mismatch>0 允许约束位合计 ≤K 错配（通配位不计，近似模体发现）。translate=true 时在翻译后的蛋白质中搜索氨基酸模式（不支持 mismatch）。")]
    public string Search(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("IUPAC 搜索模式（如 ATG, ATR, NATG）。translate 时为氨基酸字母（如 M, KEL）")] string pattern,
        [Description("同时搜索反向互补链")] bool includeReverse = false,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("在翻译后的蛋白质中搜索")] bool translate = false,
        [Description("翻译阅读框（1/2/3），translate=true 时使用")] int frame = 1,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false,
        [Description("约束位最大错配数（通配位不计；近似模体发现，如 TCAAA-N9-TTTGA ≤1 错配）")] int mismatch = 0)
        => McpOutput.Truncate(SearchAnalyzer.Analyze(filePath, pattern, includeReverse, start, end, cds, translate, frame - 1, mismatch));

    [McpServerTool]
    [Description("序列哈希指纹。用于去重和快速比对筛选。")]
    public string Fingerprint(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(FingerprintAnalyzer.Analyze(filePath, start, end, cds: cds));

    [McpServerTool]
    [Description("词干-后缀分解。通过 BPE 分词后发现保守基序（stem）和可变区域（suffix）——序列组成性分段/重复模体发现。注意：这是序列统计分段，不是 domain 注释；域注释请用 ProteinAnnot。")]
    public string MorphStem(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("BPE 词汇量（默认 64）")] int vocabSize = 64,
        [Description("最小 stem 出现次数（默认 3）")] int minOccurrence = 3,
        [Description("最小 stem 长度（默认 2）")] int minStemLength = 2,
        [Description("显示前 N 个结果（默认 20）")] int topN = 20,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(MorphStemAnalyzer.Analyze(filePath, vocabSize, minOccurrence, minStemLength, topN, start, end, cds));

    [McpServerTool]
    [Description("序列差异检测。默认用锚点对齐（indel 容忍）——正确处理插入/缺失，适合基因组 indel、同源序列比较。simple=true 回退到逐位置比较（仅适合等长序列、只有替换的场景，indel 会导致后半段全部错位）。translate=true 时比较翻译后的蛋白序列。")]
    public string SeqDiff(
        [Description("第一条序列 FASTA/FASTQ 文件路径")] string fileA,
        [Description("第二条序列文件（省略则自比较）")] string? fileB = null,
        [Description("差异区域上下文碱基数（默认 10，仅 simple 模式）")] int context = 10,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false,
        [Description("比较翻译后的蛋白质序列")] bool translate = false,
        [Description("回退到逐位置比较（不容忍 indel）")] bool simple = false,
        [Description("锚点最小长度（默认 16，仅默认模式）。越小越敏感越慢")] int minAnchor = 16)
        => McpOutput.Truncate(SequenceDiffAnalyzer.Analyze(fileA, fileB, context, start, end, cds, translate, simple, minAnchor));

    [McpServerTool]
    [Description("Smith-Waterman 最优局部比对。用替换矩阵（蛋白 BLOSUM62 / DNA +5/-4）逐列分级评分，适合远程同源判定（约 30-90% 同一性）——seq-diff 的精确锚点在此区间失效。返回比对分数（BLOSUM62+gap 11+1 时含 bit score/E value）、同一性/正分列/gap 比例、两序列对应区间和残基级比对。与 BLAST 分工：BLAST 搜库，本工具离线确认特定两条序列的同源关系。")]
    public string SeqAlign(
        [Description("第一条序列 FASTA/FASTQ 文件路径")] string fileA,
        [Description("第二条序列文件（省略则自比对）")] string? fileB = null,
        [Description("打分矩阵: auto | blosum62 | dna（默认 auto，按序列类型选择）")] string matrix = "auto",
        [Description("Gap open 罚分（0 = 矩阵默认：blosum62 11，dna 5）")] int gapOpen = 0,
        [Description("Gap extend 罚分（0 = 矩阵默认：blosum62 1，dna 2）")] int gapExtend = 0,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("Top-N 非重叠局部比对数（Waterman-Eggert；>1 = 域架构比对）")] int maxHsp = 1)
        => McpOutput.Truncate(AlignAnalyzer.Analyze(fileA, fileB, matrix, gapOpen, gapExtend, start, end, maxHsp));

    [McpServerTool]
    [Description("查询 UniProt 人工审核的功能注释：domain/repeat/motif/链加工/信号肽/跨膜/活性位点/二硫键（Swiss-Prot，域注释有 Pfam/PROSITE 背书）。这是注释查询，不是从头域预测——离线从头发现 domain 需要 profile HMM，超出范围。")]
    public async Task<string> ProteinAnnot(
        [Description("UniProt accession（如 P00766）")] string id)
    {
        if (_services.TryGetValue("uniprot", out var svc) && svc is UniProtService ups)
        {
            var annot = await ups.FetchAnnotationsAsync(id);
            return McpOutput.Truncate(AnnotAnalyzer.Analyze(annot.Record, annot.Features));
        }
        return "Error: uniprot service unavailable";
    }

    [McpServerTool]
    [Description("定位氨基酸在 DNA/RNA 序列中的位置。自动寻找最长 ORF，显示目标氨基酸的密码子坐标和翻译上下文。")]
    public string Locate(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("氨基酸位置（1-based，在最长 ORF 的翻译产物中）")] int aminoAcidPosition,
        [Description("上下文密码子数（默认 5）")] int context = 5,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(LocateAnalyzer.Analyze(filePath, aminoAcidPosition, context, start, end, cds: cds));

    [McpServerTool]
    [Description("一键生成序列综合分析报告。包含组成统计、GC 剖面、指纹、熵、密码子使用、ORF 等概览。")]
    public string Report(
        [Description("FASTA/FASTQ 文件路径")] string filePath,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("自动检测编码区（最长 ORF，裁剪 UTR）")] bool cds = false)
        => McpOutput.Truncate(ReportAnalyzer.Analyze(filePath, start, end, cds));

    [McpServerTool]
    [Description("验证基因突变是否为真正的编码区突变、翻译影响类型。支持两种模式：1) --position/--referenceBase/--alternateBase 直接指定碱基变化；2) --gene/--protein 通过蛋白变化名自动解析（如 TP53 R175H）。")]
    public string ValidateMutation(
        [Description("基因组/转录本 FASTA 文件路径")] string filePath,
        [Description("突变位置（1-based），与 referenceBase+alternateBase 配合使用")] int position = 0,
        [Description("参考碱基")] string? referenceBase = null,
        [Description("替代碱基")] string? alternateBase = null,
        [Description("基因符号（如 TP53），与 proteinChange 配合使用")] string? gene = null,
        [Description("蛋白变化（如 R175H, G12V），与 gene 配合使用")] string? proteinChange = null,
        [Description("自动检测编码区")] bool cds = false,
        [Description("区域起始（1-based，0=全序列）")] int start = 0,
        [Description("区域结束（1-based，0=全序列）")] int end = 0,
        [Description("NCBI 遗传密码表（1=标准，2=脊椎动物线粒体）。0=自动")] int table = 0)
    {
        if (gene is not null && proteinChange is not null)
            return McpOutput.Truncate(MutationAnalyzer.AnalyzeByProtein(filePath, gene, proteinChange, start, end, cds, table));
        if (position > 0 && referenceBase is { Length: 1 } && alternateBase is { Length: 1 })
            return McpOutput.Truncate(MutationAnalyzer.Analyze(filePath, [position], [referenceBase[0]], [alternateBase[0]], start, end, cds, table));
        return "需要提供 (--position + --referenceBase + --alternateBase) 或 (--gene + --proteinChange)。";
    }

    // ── Helpers ──

    private static string SanitizeFilename(string accession)
    {
        var chars = accession.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (Path.GetInvalidFileNameChars().Contains(chars[i])) chars[i] = '_';
        return new string(chars);
    }
}
