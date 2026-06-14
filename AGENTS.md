# BraidKit — AGENTS.md

## Build & Test

```bash
dotnet build                         # 全量
dotnet test                          # 183 xunit 测试
dotnet publish BraidKit.CLI -c Release -o dist  # AOT 原生单文件
```

CLI 入口：`BraidKit.CLI/src/Program.cs`（System.CommandLine）
输出名 `BraidKit`（非 `BraidKit.CLI`）。

## Sequentia 依赖

Sequentia 已是 BraidKit 仓库内的实际文件（不再是符号链接）。
修改 Sequentia 内的代码需去 BinToolkit 仓库改，然后运行 `./sync-sequentia.sh` 同步到 BraidKit，两个仓库分别提交。

## 架构要点

- `BraidKit.Core/` — 分析引擎，纯 BCL 无外部 NuGet 依赖
- `BraidKit.CLI/` — 唯一外部 NuGet: `System.CommandLine`
- `BraidKit.MCP/` — MCP Server（ModelContextProtocol）
- 所有分析器是 `static class`，公共方法返回 `string`（markdown 输出）
- 数据源服务（NCBI/Ensembl/UniProt/cBioPortal）通过 `ServiceFactory.Create(db, http)` 统一构造，CLI 和 MCP 共享
- FASTA 写入通过 `FastaWriter.Write` 共享

## Analyzer 模式

```csharp
public static class XxxAnalyzer
{
    // CLI/MCP 调用的入口（返回格式化字符串）
    public static string Analyze(string filePath, ..., bool cds = false, int table = 0);
}
```

所有读取文件的 analyzer 调用 `SequenceReader.ReadRegion(filePath, start, end, cds, geneticCode?)`。
错误处理：`ErrorResult.ValidateFile` 前置校验 + `try/catch` 返回 `ErrorResult.FromException`，不抛异常。

## Frame 编号

- **CLI 参数**：1-based（用户输 `--frame 1/2/3`）
- **内部代码**：0-based（`0/1/2`）
- 转换在 `Program.cs` 的每个 SetAction 里：`var frame = parseResult.GetValue(frameOpt) - 1`
- MCP 工具同理：`frame - 1` 后传给 analyzer

## 遗传密码（GeneticCode）

`GeneticCode` 类型（`Sequences/GeneticCode.cs`）封装可注入的翻译表：
- `GeneticCode.Standard`（NCBI table 1）、`GeneticCode.VertebrateMitochondrial`（table 2）
- `GeneticCode.FromNcbiTable(int)` 解析 NCBI 表号
- 差分编码：各表 = 标准码 + 少量密码子 override（table 2: TGA→Trp, AGA→Stop, AGG→Stop, ATA→Met）

`TranslationTable.TranslateCodon/Translate` 有可选 `GeneticCode?` 参数（默认 Standard）。

`--table N` CLI/MCP 选项支持：translate / orf / codon-usage / validate-mutation。
GenBank `/transl_table=` 自动识别（GenBankReader）。

## OrfFinder（统一 ORF 检测）

`Analysis/OrfFinder.cs` — 单一 ORF 检测器，替代了原来的 3 套实现（DetectCds/FindOrfs/FindBestOrf）。

```csharp
var orfs = OrfFinder.FindAll(seq, new OrfOptions(
    MinLengthBp: 300, RequireStop: true,
    StrandSearch: Both, GeneticCode: code));
// 返回 List<Orf>：1-based 基因组坐标 + Strand + Frame + LengthBp + Protein + HasStop
```

- 双链扫描 + 反向互补坐标映射在内部完成（调用方无需管 RC）
- `SequenceReader.DetectCds` 是薄包装（委托 OrfFinder，保留 0-based 契约给 MutationAnalyzer）
- `SequenceReader.ReadRegion(cds:true)` 用 OrfFinder 找双链最长 CDS，返回正义链序列

## validate-mutation

`MutationAnalyzer` — 验证突变编码状态。参考论文 PMID: 41278537。
- SNV 模式：`--pos --ref --alt`
- 蛋白变化名模式：`--gene TP53 --protein R175H`（自动解析到 nt 坐标）
- 分类：MISSENSE / SYNONYMOUS / NONSENSE / NONCODING
- 支持 `--table N`（遗传密码表）

## BLAST 在线 API（异步作业模型）

NCBI BLAST 是**异步作业**：提交返回 RID → 轮询状态 → 就绪取报告。和现有同步数据源（search-seq/fetch-seq）本质不同，因此**独立于 `ISequenceService`**。

- 接口 `IBlastService`（`DataSource/IBlastService.cs`）：`SubmitAsync → RID`、`GetStatusAsync → BlastStatus`、`FetchAsync → Text 报告原文`
- 实现单一端点 `https://blast.ncbi.nlm.nih.gov/Blast.cgi`，由 `CMD=Put|Get` 驱动
- 构造通过 `ServiceFactory.CreateBlastService(http)`（**不**在 `KnownDatabases` / `Create(db,...)` switch 里——BLAST 不是"按 ID 取序列"）
- HttpClient 生命周期同其他服务（CLI per-call、MCP singleton）

**关键设计：无状态 + RID 是调用方状态**。`BlastService` 不缓存 RID、不做服务端节流、不做轮询。这是刻意的——让 AI Agent 拿到 RID 后能去干别的事，过一会（甚至换进程/跨上下文压缩）再来 status/fetch。

**NCBI 规约（写进 BlastService 注释）**：
- 每次请求自动带 `TOOL=BraidKit`；`EMAIL` 由 `BRAIDKIT_BLAST_EMAIL` 环境变量注入
- 同一 RID 轮询间隔 ≥60 秒——**调用方责任**，CLI/MCP 都在输出里提示
- 软配额 ~100 次/24h/IP

**错误语义对 Agent 友好**：`blast-status` 对 WAITING/READY/UNKNOWN/FAILED 都返回字符串（不抛异常），让 Agent 条件判断；真异常（网络/5xx）走 try/catch 返回 `"失败: ..."`。

**`blast-fetch` HTML 防护**：对一个未 READY/已过期/无效的 RID 直接 fetch 时，NCBI 返回 HTML 状态页而非 Text 报告。`FetchAsync` 用 `IsHtmlErrorResponse` 检测响应是否以 `<!DOCTYPE` 开头，是则抛 `InvalidOperationException` 提示"先 blast-status 检查"——不把一整页 HTML 当报告吐给调用方。（实战发现：blast-status 可能滞后于真实状态，所以 fetch 端做内容自检，而非依赖先查 status。）

**测试**（`BlastServiceTests`，纯结构零网络）：URL 拼接（含 URL 编码）、RID 正则、Status 解析、HTML 错误页检测。`BlastService.BuildSubmitUrl/BuildFetchUrl/ParseRid/ParseStatus/IsHtmlErrorResponse` 是 `public static` 测试缝（仓库无 `InternalsVisibleTo`）。

**MCP 注意**：方法名 `BlastCheckStatus`（避免与 `BlastStatus` enum 冲突），用 `[McpServerTool(Name = "blast_status")]` 覆盖暴露名。

## ClinVar 临床变异解读

ClinVar 返回变异的**临床解读**（致病性/评审状态/关联疾病/基因组坐标），是 `validate-mutation`（验证编码状态）的天然补充。数据维度全是**变异**而非序列/文献，所以独立于 `ISequenceService`。

- 接口 `IClinVarService`（`DataSource/IClinVarService.cs`）：`SearchAsync → ClinVarSearchResult`、`FetchAsync(id) → ClinVarRecord?`（同步，非异步作业，比 BLAST 简单）
- 实现 `ClinVarService` 走 NCBI E-utilities（esearch + esummary，`db=clinvar`）——和 `NcbiService` 同一套传输层，但专门解析 ClinVar 的变体中心 schema
- 构造通过 `ServiceFactory.CreateClinVarService(http)`（独立 Factory 方法，仿 BLAST，不塞进 `KnownDatabases`/`ISequenceService` switch）

**数据模型 `ClinVarRecord`**（不是 `SeqRecord`/文献 Article）：`VariationId`/`Title`/`GeneSymbol`/`ProteinChange`/`CdnaChange`/`ClinicalSignificance`/`ReviewStatus`/`LastEvaluated`/`Conditions`/`Chromosome`/`Start`/`Stop`/`Assembly`/`Accession`/`Url`。

**解析要点**（`ClinVarService.ParseRecord`）：分类回退 `germline_classification → clinical_impact_classification → oncogenicity_classification`（一个变异只有其中之一）；坐标优先 `display_start/display_stop`（精确，exome-friendly），回退 `start/stop`；疾病从 `classification.trait_set[].trait_name` 收集。

**迁移自 GalenQ 并重新建模**：GalenQ 把 ClinVar 强行塞进文献 `Article` 模型（`Journal="Pathogenic"`、`Pmid=变异UID` 等语义扭曲）。BraidKit 这边用专门的 `ClinVarRecord`，字段就是 ClinVar 真实维度。底层 esearch/esummary 调用契约不变（NCBI 标准 E-utilities，db=clinvar）。

**429 限流处理**：抛 `InvalidOperationException` 带明确提示（3 req/s 无 API key，建议设 NCBI API key 提升到 10 req/s）。CLI/MCP 的 try/catch 会把这个异常转成用户可读消息。

**测试**（`ClinVarServiceTests`，**mock HTTP 集成测试**——BraidKit 第一个）：内嵌 `MockHttpHandler` 按 esearch/esummary URL 分流响应，喂 TP53 R175H 真实样本。这是刻意打破"纯结构测试"约定的例外——ClinVar 99% 的价值在 JSON 嵌套解析正确性上，纯结构覆盖不到。其他数据源（NcbiService/EnsemblService）仍未测试。


## NCD 与系统发育

`PhylogenyAnalyzer` 支持两种距离度量（`--method ncd|kmer`）：
- **NCD**：Sequentia `Ncd.cs`，Deflate 压缩。对近缘序列更敏感。
- **k-mer 组成距离**：`KmerComposition.DistanceMatrix`（Sequentia），Jensen-Shannon / Cosine。对中度分化更有区分度。
- 两者交叉验证：一致 = 稳健；分歧 = 距离接近饱和，需精细方法。

## seq-diff（锚点对齐差异分析）

`SequenceDiffAnalyzer.Analyze` 双路径，默认 indel 容忍：
- **默认（anchor 路径）**：`AnchorDiff.Compare<byte>`（Sequentia `Core/AnchorDiff.cs`）。rolling-hash 找精确匹配锚点 → LIS 串链 → 间隙分类为 Match/Replace/Insert/Delete。正确处理插入/缺失——序列中部一个 indel 不会让后半段错移。**identity 口径**：`matched / (matched + mismatched)`，不含 indel 长度（与冠状病毒文献"96% nucleotide identity"一致）。还报告 `IndelBytes`（inserted + deleted）。
- **`simple=true`（回退路径）**：`SequenceDiff.FindDifferences`（Sequentia），逐位置比较。等长序列、只有替换时精确且更快；但 indel 后全部错位。适合 patch diff 场景。

CLI/MCP 参数：`--simple`（回退）、`--min-anchor`（默认 16，越小越敏感越慢，仅默认路径）、`--context`（仅 simple 路径）、`--translate`（蛋白层面比较，两路径都有）。

**算法来自 BinToolkit 反哺**：AnchorDiff 最初为二进制 patch/build diff 设计，泛型 `Compare<T> where T : IEquatable<T>`，字母表无关——同一份代码同时服务二进制（byte）和生物（byte 编码的核苷酸/氨基酸）。BraidKit 的 `byte[]` 序列（`SequenceRecord.Sequence`，`NucleotideHelper`/`AminoAcidHelper` 编码）直接喂给 `Compare<byte>`，编码映射在 AnchorDiff 内部统一。

## search 命令

支持三种输入：
- DNA 直接搜索（IUPAC 通配符 N/R/Y 等）
- `--translate`：DNA→蛋白翻译后搜索（DNA 输入）
- `--translate`：**蛋白直接搜索**（Protein 输入，用 AminoAcidHelper 解析模式）

## 蛋白感知

- `report`：Protein 输入显示氨基酸组成（top 8 + 百分比），非 GC%
- `search`：Protein 输入直接搜索，不跳过
- `phylogeny`：NCD/k-mer 对蛋白序列有效（字母表无关）

## UniProt 搜索

默认 `reviewed:true`（仅 Swiss-Prot 人工审核条目），大幅减少错误命中。
结果显示基因名（gene:POLD1 → P28340, POLD1, Homo sapiens）。

## 测试

- xunit，单项目 `BraidKit.Tests/`
- 183 测试，全部 fast（无真实网络依赖；ClinVar 用 mock HTTP，其余纯结构）
- 覆盖所有分析器 + 数据源 + IO + Sequentia 算法

## Gitignore 注意事项

```gitignore
Samples/
```

Sequentia 已移出 gitignore（仓库内的实际文件）。
