using System.ComponentModel;
using BraidKit.Core.DataSource;
using ModelContextProtocol.Server;

namespace BraidKit.MCP.Tools;

/// <summary>
/// ClinVar tools for AI Agents. ClinVar returns clinical variant interpretations — the natural
/// complement to validate-mutation: after validating the coding effect of a variant, these tools
/// answer "is it clinically pathogenic, and for which diseases?". Migrated from GalenQ and
/// remodelled on ClinVar's real dimensions (no longer force-fit into a literature Article).
/// </summary>
internal class ClinVarTools
{
    // ClinVar hits E-utilities (same endpoint as NcbiService), so ServiceFactory stacks
    // NcbiHttpHandler (retry + NCBI_API_KEY) on top of our SocketsHttpHandler connection pool.
    private static readonly IClinVarService Service = ServiceFactory.CreateClinVarService(
        new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) });

    [McpServerTool]
    [Description("搜索 ClinVar 临床变异解读。查变异的临床致病性、评审状态、关联疾病、基因组坐标。是 validate-mutation 的天然补充——验证完编码状态后，用这个查临床意义。查询示例：TP53 R175H、BRCA1 c.5266dupC、BRCA1[Gene] AND pathogenic。")]
    public async Task<string> ClinVarSearch(
        [Description("ClinVar 查询，如 TP53 R175H、BRCA1 c.5266dupC")] string query,
        [Description("最大返回数，默认 20")] int maxResults = 20,
        [Description("排序键（如 relevance、last_evaluated），可选")] string? sort = null,
        [Description("分页偏移，默认 0")] int offset = 0)
    {
        if (string.IsNullOrWhiteSpace(query))
            return "查询为空。";

        try
        {
            var result = await Service.SearchAsync(new ClinVarRequest
            {
                Query = query,
                MaxResults = maxResults,
                Sort = sort,
                Offset = offset,
            });

            if (result.Records.Count == 0)
                return $"未找到与 '{query}' 相关的 ClinVar 变异。";

            var lines = new List<string> { $"共找到 {result.TotalCount} 个变异，显示前 {result.Records.Count} 个", "" };
            for (int i = 0; i < result.Records.Count; i++)
            {
                var r = result.Records[i];
                lines.Add($"{i + 1}. 变异 {r.VariationId}");
                if (r.Title is not null) lines.Add($"   标题:     {r.Title}");
                if (r.GeneSymbol is not null) lines.Add($"   基因:     {r.GeneSymbol}");
                if (r.ProteinChange is not null) lines.Add($"   蛋白:     {r.ProteinChange}");
                if (r.CdnaChange is not null) lines.Add($"   cDNA:     {r.CdnaChange}");
                if (r.ClinicalSignificance is not null) lines.Add($"   临床意义: {r.ClinicalSignificance}");
                if (r.ReviewStatus is not null) lines.Add($"   评审:     {r.ReviewStatus}");
                if (r.Conditions.Count > 0) lines.Add($"   关联疾病: {string.Join("; ", r.Conditions)}");
                if (r.Chromosome is not null)
                    lines.Add($"   位置:     {r.Assembly ?? "?"}, chr{r.Chromosome}:{r.Start}-{r.Stop}");
                if (r.Url is not null) lines.Add($"   URL:      {r.Url}");
                lines.Add("");
            }
            return McpOutput.Truncate(string.Join("\n", lines));
        }
        catch (Exception ex)
        {
            return $"ClinVar 搜索失败: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("按 ClinVar 变异 ID（UID）取单条变异详情。返回完整的临床解读：致病性评级、评审状态、关联疾病、基因组坐标。")]
    public async Task<string> ClinVarFetch(
        [Description("ClinVar 变异 UID（如 1277778）")] string variationId)
    {
        if (string.IsNullOrWhiteSpace(variationId))
            return "变异 ID 为空。";

        try
        {
            var record = await Service.FetchAsync(variationId);
            if (record is null)
                return $"未找到 ClinVar 变异: {variationId}";

            return record.ToString();
        }
        catch (Exception ex)
        {
            return $"ClinVar 获取失败: {ex.Message}";
        }
    }
}
