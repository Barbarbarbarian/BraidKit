using System.ComponentModel;
using BraidKit.Core.DataSource;
using ModelContextProtocol.Server;

namespace BraidKit.MCP.Tools;

/// <summary>
/// NCBI BLAST tools for AI Agents. BLAST is an async job: <see cref="BlastSubmit"/> returns an RID,
/// <see cref="BlastStatus"/> polls it, <see cref="BlastFetch"/> retrieves the report. The Agent owns
/// the polling cadence (NCBI requires >=60s between polls for a single RID) — these tools are each a
/// single round-trip so the Agent can interleave other work while waiting. The RID is the Agent's
/// state: it can submit, then fetch in a later call (even after context compaction).
/// </summary>
internal class BlastTools
{
    // BLAST endpoints are slow (submit/poll/fetch over minutes). Override the default 100s timeout.
    // SocketsHttpHandler with a pooled-connection lifetime keeps the singleton healthy for the
    // long-lived MCP host.
    private static readonly HttpClient _http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        Timeout = TimeSpan.FromMinutes(5),
    };

    private static IBlastService Service => ServiceFactory.CreateBlastService(_http);

    [McpServerTool]
    [Description("向 NCBI BLAST 提交查询序列，返回 RID（请求 ID）。BLAST 是异步任务：提交后调用 blast_status 轮询，READY 后调用 blast_fetch 取报告。RID 是你的状态句柄，可跨调用/进程复用。")]
    public async Task<string> BlastSubmit(
        [Description("查询序列：纯碱基/氨基酸字母，或带 >header 的 FASTA 文本")] string query,
        [Description("BLAST 程序：blastn / blastp / blastx / tblastn / tblastx")] string program,
        [Description("NCBI 数据库，如 nr / nt / refseq_rna / swissprot")] string database,
        [Description("期望阈值（EXPECT），默认 10")] double expect = 10.0,
        [Description("保留的最大命中数（HITLIST_SIZE），默认 50")] int hitlist = 50,
        [Description("报告中显示的比对数（ALIGNMENTS），默认 50")] int alignments = 50,
        [Description("报告中显示的一行描述数（DESCRIPTIONS），默认 50")] int descriptions = 50,
        [Description("ENTREZ 过滤，如 \"Homo sapiens[Organism]\"，可选")] string? entrezQuery = null)
    {
        if (string.IsNullOrWhiteSpace(query))
            return "查询序列为空。请提供 FASTA 文本或裸序列字母。";
        if (string.IsNullOrWhiteSpace(program) || string.IsNullOrWhiteSpace(database))
            return "程序和数据库都不能为空。";

        try
        {
            var rid = await Service.SubmitAsync(new BlastRequest
            {
                Program = program,
                Database = database,
                Query = query,
                Expect = expect,
                HitlistSize = hitlist,
                Alignments = alignments,
                Descriptions = descriptions,
                EntrezQuery = entrezQuery,
            });

            return string.Join("\n", new[]
            {
                $"已提交 BLAST 任务（{program} vs {database}）。",
                "",
                $"RID: {rid}",
                "",
                "下一步：",
                $"  1. 等待 >=60 秒（NCBI 规定：同一 RID 不得每分钟轮询超过一次）",
                $"  2. 调用 blast_status（参数 rid=\"{rid}\"）查询状态",
                $"  3. 状态为 READY 后调用 blast_fetch（参数 rid=\"{rid}\"）取报告",
            });
        }
        catch (Exception ex)
        {
            return $"BLAST 提交失败: {ex.Message}";
        }
    }

    [McpServerTool(Name = "blast_status")]
    [Description("查询 NCBI BLAST 任务状态。返回 WAITING / READY / UNKNOWN / FAILED 之一。WAITING=仍在计算（>=60 秒后再查）；READY=结果就绪（调用 blast_fetch）；UNKNOWN=RID 未知或过期；FAILED=搜索失败。")]
    public async Task<string> BlastCheckStatus(
        [Description("blast_submit 返回的 RID")] string rid)
    {
        if (string.IsNullOrWhiteSpace(rid))
            return "RID 为空。";

        try
        {
            var status = await Service.GetStatusAsync(rid);
            return status switch
            {
                BlastStatus.Waiting => $"WAITING — 仍在计算。NCBI 规定：同一 RID 至少间隔 60 秒再轮询。稍后再调用 blast_status（rid=\"{rid}\"）。",
                BlastStatus.Ready   => $"READY — 结果就绪。调用 blast_fetch（rid=\"{rid}\"）取报告。",
                BlastStatus.Failed  => $"FAILED — 搜索失败。请用 blast_submit 重新提交。",
                BlastStatus.Unknown => $"UNKNOWN — RID 未知或已过期。新提交的 RID 可能需等 1 分钟传播；否则需用 blast_submit 重新提交。",
                _                   => $"{status}",
            };
        }
        catch (Exception ex)
        {
            return $"BLAST 状态查询失败: {ex.Message}";
        }
    }

    [McpServerTool]
    [Description("下载已完成的 NCBI BLAST 报告（Text 格式原文）。任务必须先达到 READY（用 blast_status 确认）。报告可能很长，超过 512KB 会被截断。")]
    public async Task<string> BlastFetch(
        [Description("blast_submit 返回的 RID，必须为 READY 状态")] string rid)
    {
        if (string.IsNullOrWhiteSpace(rid))
            return "RID 为空。";

        try
        {
            var report = await Service.FetchAsync(rid);
            if (string.IsNullOrWhiteSpace(report))
                return $"RID {rid} 返回空报告。请先用 blast_status 确认状态为 READY。";

            return McpOutput.Truncate(report);
        }
        catch (Exception ex)
        {
            return $"BLAST 结果获取失败: {ex.Message}";
        }
    }
}
