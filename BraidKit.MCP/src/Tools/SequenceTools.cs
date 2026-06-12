using System.ComponentModel;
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

    [McpServerTool]
    [Description("搜索序列数据库（NCBI GenBank / Ensembl / UniProt），返回序列元信息。")]
    public async Task<string> SearchSequence(
        [Description("数据库名称: ncbi（核酸+蛋白质）, ensembl（基因组）, uniprot（蛋白质）")]
        string database,
        [Description("搜索关键词，如基因名 'TP53'、accession 'NM_001256799'")]
        string query,
        [Description("返回结果最大数量（默认 20）")]
        int maxResults = 20,
        [Description("物种过滤，如 'human'、'mouse'")]
        string? organism = null)
    {
        if (!_services.TryGetValue(database.ToLowerInvariant(), out var service))
            return $"不支持的数据库: {database}。支持: {string.Join(", ", _services.Keys)}";

        var result = await service.SearchAsync(new SeqSearchRequest
        {
            Query = query,
            Database = database,
            MaxResults = maxResults,
            Organism = organism,
        });

        if (result.Records.Count == 0)
            return $"未找到与 '{query}' 相关的序列。";

        var lines = new List<string>
        {
            $"共找到 {result.TotalCount} 条结果，显示前 {result.Records.Count} 条",
            "",
        };

        for (int i = 0; i < result.Records.Count; i++)
        {
            var r = result.Records[i];
            lines.Add($"{i + 1}. {r.Accession}");
            if (r.Name is not null)
                lines.Add($"   名称: {r.Name}");
            if (r.Organism is not null)
                lines.Add($"   物种: {r.Organism}");
            if (r.SequenceType is not null)
                lines.Add($"   类型: {r.SequenceType}");
            lines.Add($"   长度: {r.Length:N0} bp/aa");
            if (r.Url is not null)
                lines.Add($"   URL:  {r.Url}");
            lines.Add("");
        }

        return string.Join("\n", lines);
    }

    [McpServerTool]
    [Description("按 accession 编号下载序列，保存为 FASTA 文件。")]
    public async Task<string> FetchSequence(
        [Description("数据库名称: ncbi, ensembl, uniprot")]
        string database,
        [Description("序列 accession 编号，如 'NM_001256799'、'P04637'、'ENST00000269305'")]
        string id,
        [Description("保存目录路径，FASTA 文件自动以 accession 命名")]
        string outputDir)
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

            var lines = new List<string>
            {
                $"已保存: {path} ({record.Sequence.Length:N0} bp/aa)",
                $"Accession: {record.Accession}",
                $"Database:  {record.Database}",
            };
            if (record.Organism is not null) lines.Add($"Organism:  {record.Organism}");
            if (record.Url is not null) lines.Add($"URL:       {record.Url}");

            return string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            return $"获取序列失败: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("列出可用的序列数据库及其说明。")]
    public string Databases()
    {
        return string.Join("\n",
            "可用数据库:",
            "",
            "  ncbi     NCBI GenBank — 核酸与蛋白质序列（支持 E-utilities 搜索和下载）",
            "  ensembl  Ensembl — 基因组序列、转录本、基因注释",
            "  uniprot  UniProt — 蛋白质序列、功能注释、跨数据库引用");
    }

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
        {
            if (Path.GetInvalidFileNameChars().Contains(chars[i]))
                chars[i] = '_';
        }
        return new string(chars);
    }
}
