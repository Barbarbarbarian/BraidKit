# BraidKit — AGENTS.md

> **项目定位**：以 AI Agent 为首要用户开发的序列分析工具箱。改数据源/CLI/MCP 层时以此为设计准绳：错误信息要能引导 Agent 下一步（不抛裸堆栈）、异步作业要可恢复（RID 是调用方状态）、能力边界要写进 `SkillTemplate/sequence-analysis/ref/methodology.md`。

## Build & Test

```bash
dotnet build                         # 全量
dotnet test                          # 335 xunit 测试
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
- `ISequenceService.FetchSequenceAsync(id, FetchOptions?)` 支持区间抓取（1-based 含端）；NCBI 走 efetch `seq_start/seq_stop`，Ensembl 走 `start/end`，UniProt/cBioPortal 对区间请求抛 `NotSupportedException`（不静默忽略）。`fetch-seq --region 1-2000000` 让 100Mb+ 染色体可分块取（171Mb 全量会超时，区间 100kb 只要 2 秒）
- `fetch-seq --format genbank`（BK-8）：取 NCBI 注释 flatfile（rettype=gb，含 FEATURES `/product`/`/translation`），存 `<id>.gb` 原文。走 `ServiceFactory.CreateNcbiService`（类型化工厂——注释文本不 fit `ISequenceService` 的 SeqRecord 形状）；`--region` 同样映射 seq_start/seq_stop。**必须校验响应以 `LOCUS` 开头**：NCBI 对未知 id 返回 HTTP 200 的错误页（"Failed to understand id"），不校验会把错误页存成 .gb（FASTA 路径的 `>` 头校验同构）。Ensembl/UniProt 无此格式，前置报错
- **Ensembl REST 没有自由文本搜索**（`/api/search` 404——端点不存在，2026-06 实测）。`SearchAsync` 用 `/lookup/symbol/:species/:symbol`：物种来自 `--organism` 或 query 内联拉丁双名（`OrganismFilter.TryExtract`），query 剩余部分必须是单个 gene symbol；否则抛带指引的 `InvalidOperationException`。未知 symbol/species 的 404/400 返回空结果，不是异常
- `NcbiService.SearchAsync` 自动识别 query 里的拉丁双名（如 "Felis catus whole genome"）→ 自动加 `[Organism]` 过滤并把双名从关键词移除（防 82k 噪声结果），通过 `SeqSearchResult.Warnings` 提示"Auto-applied organism filter"
- `annot ncbi <nucleotide-id>`：`AnnotResolver` 从 GenBank flatfile 提取 GeneID → UniProt `xref:GeneID-N` 精确查询，空则回退 `gene:X AND organism_name:"Y"`（注意：`organism:` 前缀会 400，必须 `organism_name:`）。0 命中→友好错误；多命中→列候选；候选物种与源记录完全不重叠时警告 namesake 陷阱（gene 名跨物种复用，如 VP2）。**GenBank flatfile 的 ORGANISM 行有 2 空格缩进**——正则必须 `^\s*ORGANISM`
- FASTA 写入通过 `FastaWriter.Write` 共享

## NCBI 检索层加固（NcbiHttpHandler + 校验）

实战中 BraidKit 的 NCBI 检索层踩过三类坑：(1) NCBI 限流（429）和临时服务器错误（5xx）无重试，一次失败全部丢失；(2) NCBI E-utilities 的过滤语义不可靠——物种过滤会泄漏（小麦 cDNA 冒充人类 mRNA）、accession 版本会错配；(3) 本机网络中间件对长 GET URL（>约 350 字符）做 TLS 重置，连接层失败用户无从定位（BK-9，2026-12 实测；BlastService 把整条 query 塞 GET URL，同样中招）。参考 gget virus（Anthropic VirBench 文章的确定性检索层）的做法，加了对应机制：

**`NcbiHttpHandler`**（`DataSource/NcbiHttpHandler.cs`，`DelegatingHandler` 子类）：
- **注入 `NCBI_API_KEY`**：从环境变量读（和 `BRAIDKIT_BLAST_EMAIL` 模式一致）。仅当 host 是 `eutils.ncbi.nlm.nih.gov` 时，在请求 URL 追加 `api_key=...` 参数。NCBI 用 query param 不是 header。提升限流从 3 req/s 到 10 req/s。
- **指数退避重试**：对 429（限流）、5xx（服务器错误）和连接层失败（`HttpRequestException`/`IOException`——中间件 TLS 重置的表象）重试，最多 3 次，初始延迟 1s，倍数 2（1s→2s→4s）。4xx（除 429）不重试。参考 gget 的 `_retry_with_exponential_backoff`。
- **GET→POST 自动回退**（BK-9，**仅 eutils**）：GET URL ≥ `PostFallbackUrlLength`（默认 300，低于实测死点 350、也低于 NCBI 官方"~500 改 POST"建议）时，query 参数原样移入 form-urlencoded body 重发；GET 在重试路上遇连接层失败也升级为 POST（把参数挪出 URL 正是官方 workaround）。每次尝试重建请求体（POST content 不可重发）。922 字符 esearch URL 实测经回退成功。**⚠️ blast host 明确不参与 POST 回退**（BK-11）：POST 提交的 BLAST 任务 3/3（curl 与本转换各占）卡 WAITING 60+ 分钟不入队，GET 对照 1-2 分钟完成——blast 只保留 429/5xx/连接层重试（重试仍为 GET，不升级），直到根因查明。曾把 eutils 的中间件杀伤外推到 blast host 是没实测的过度泛化。
- **装配方式**：`ServiceFactory.Create(db, handler)` / `CreateClinVarService(handler)` / `CreateBlastService(handler, timeout)` 的 handler 重载会为 NCBI 服务（NcbiService + ClinVarService + BlastService）自动叠加 `NcbiHttpHandler`，其他服务直接用传入的 handler。CLI/MCP 调用方改用 handler 重载（传 `HttpClientHandler`/`SocketsHttpHandler`）。旧的 `Create(db, HttpClient)` / `CreateBlastService(HttpClient)` 重载保留向后兼容，但 NCBI 分支会用自己的 client+handler（HttpClient 不支持运行时改 handler）——MCP 的 BLAST singleton（自带 5 分钟 timeout）继续走旧重载。
- **⚠️ timeout 必须经 `Create` / `CreateBlastService` 的 `timeout` 参数传入**（重载都支持，2026-06 第二轮实测教训）：NCBI 分支总是自建 client，调用方在自己 client 上设的 `Timeout` 对 NCBI 请求**无效**——曾导致 CLI `--timeout 900` 完全不生效（固定 100s 死）。存在但无效的参数比没有更危险。CLI 侧 `blast-submit`/`blast-fetch` 现有 `--timeout`（默认 300s，与 fetch-seq 对齐，BK-7）。
- **遵守 CBioPortal Timeout 事件确立的"不改共享 HttpClient 状态"原则**——用 `DelegatingHandler` 而非改 Timeout 等属性。

**软校验 Warnings**（非阻塞，用户决定是否信任结果）：
- `SeqSearchResult.Warnings`：物种不匹配检测。`NcbiService.SearchAsync` 在返回前检查——如果 `request.Organism` 非空但部分记录的物种不含请求关键词，加 warning。对应"小麦 cDNA 冒充人类 mRNA"坑。
- `SeqRecord.Warnings`：accession 前缀 vs description 不符检测。`NcbiService.FetchSequenceAsync` 检查 RefSeq 前缀（NM_/NR_/NC_/NG_/XM_/XR_）和 description 关键词的对应关系。对应"NR_003285 版本搞错拿错序列"坑。
- **前端展示**：CLI 打到 stderr（匹配 blast-status 的 NCBI polling 提示约定，stdout 保持 parse-clean）；MCP 在结果前插入 `⚠` 行。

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
- 构造通过 `ServiceFactory.CreateBlastService(http)`（handler 重载 `(handler, timeout)` 供 CLI 用，会叠加 `NcbiHttpHandler`——只获得 429/5xx/连接层**重试**，无 POST 回退，见上；MCP singleton 继续用 HttpClient 重载）（**不**在 `KnownDatabases` / `Create(db,...)` switch 里——BLAST 不是"按 ID 取序列"）
- HttpClient 生命周期同其他服务（CLI per-call、MCP singleton）

**查询长度三段位**（BK-11）：>100,000 字符（NCBI `MAX_QUERY_LEN`）→ 本地预检拒绝并提示拆分；~8KB-100KB → GET 414 转带指引错误（中间地带：POST 通道待查）；≤~8KB → GET 正常提交。**`SubmitAsync` 拒绝占位 RID `RTOE`**——NCBI 对被拒提交返回 `RID = RTOE`（易与正常响应的 `RTOE = 12` 估计秒数行混淆，锚定行首的 RID 正则天然区分）；历史上 242KB 查询拿到假 RID "成功"，直到 status UNKNOWN 才暴露。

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

**测试**（`ClinVarServiceTests`，**mock HTTP 集成测试**——BraidKit 第一个）：内嵌 `MockHttpHandler` 按 esearch/esummary URL 分流响应，喂 TP53 R175H 真实样本。这是刻意打破"纯结构测试"约定的例外——ClinVar 99% 的价值在 JSON 嵌套解析正确性上，纯结构覆盖不到。EnsemblService 现也有 mock 测试（symbol lookup 语义变更时引入）；NcbiService 主链路仍未测试。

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

## seq-align（Smith-Waterman 局部比对）

`AlignAnalyzer.Analyze` + Sequentia `Core/SmithWaterman.cs`（仿射 gap 的 Gotoh 实现，单最优 HSP）。**定位**：seq-diff 的精确锚点需要长完美匹配，在 ~30-90% 同一性的远程同源区间失效；打分矩阵逐列分级评分，保守替换仍累积信号。实测 elastase(P00772) vs chymotrypsinogen(P00766)：seq-diff 报 0 锚点 / 7.3% identity，seq-align 报 39.5% identity / 56.8% positives / E=2.6e-45，催化 Ser 附近 `GDSGGPL` 模体逐位对上。与 BLAST 分工：BLAST 搜库，seq-align 离线确认特定两条序列的残基级对应。

- CLI `seq-align` / MCP `seq_align`：`--matrix auto|blosum62|dna`（auto 按序列类型）、`--gap-open/--gap-extend`（0=矩阵默认：blosum62 11+1，dna 5+2）。gap 长 k 计价 `Open + k×Extend`（BLAST 约定）。
- **bit score/E value 只在 BLOSUM62+gap(11,1) 时输出**（Karlin-Altschul 经验常数 λ=0.267, K=0.041，Altschul 1997）；其他组合只报裸分，别硬套。
- 原语泛型 `Align<T>(a, b, IScoringMatrix<T>, GapCost, scoreOnly)`，矩阵可注入——同一份 DP 服务蛋白（BLOSUM62）、DNA（+5/−4）、二进制（任意 256×256 `DenseByteMatrix`）。traceback 需 O(n·m) 字节指针矩阵，超 `MaxTracebackCells`（2^27）抛异常，改用 `scoreOnly: true`。
- BLOSUM62 表在 `Core/Sequences/ScoringMatrices.cs`，按 `AminoAcid` 编码 0-19 直接索引（枚举顺序恰为 BLOSUM62 标准行列序 A R N D C Q E G H I L K M F P S T W Y V）；Stop/Gap/Unknown 按 X（−1）计。
- **多域比对**：`--max-hsp N`（默认 1）走 Sequentia `AlignMultiple`（Waterman-Eggert 简化版）：每报告一个 HSP 就屏蔽其**矩形范围**再重填，N 个最强的不重叠 HSP 按分数降序。矩形屏蔽防"同域错帧重报"，代价是跨越已覆盖矩形的比对也被抑制（tPA vs uPA 实测：蛋白酶域 E=5.3e-91 一枝独秀，kringle 对应被主 HSP 矩形吞掉）。`--max-hsp > 1` 时分析器用 minScore=10 噪声地板。

## repeat-array（规律间距重复阵列检测）

`RepeatArrayAnalyzer` + Sequentia `Core/RepeatArray.cs`。**定位**：回答"近同源拷贝是否按近恒定间距**排成阵列**"——CRISPR 阵列、ART 位点、DGR 重复对、VNTR 的共同结构信号。与 `repeats` 互补：repeats（后缀数组精确极大重复）回答"哪些模式重复出现、位置集合无序"；repeat-array 容忍拷贝间错配、只认**规律排列**。算法规格来自 ART pre-print（Yoon et al. 2026, Methods）：高频精确种子词 → 错配容忍拷贝定位 → 近恒定间距链（30% 容差、允许跳过一个丢失拷贝）→ 列多数投票共识定界（≥80% 列）→ 信息含量链计分 vs 单碱基 shuffle 零假设（100 次，固定 PRNG 种子，确定性输出）。

- **双层架构**：字母表泛型核心在 Sequentia `RepeatArray`（BinToolkit 仓库维护，`./sync-sequentia.sh` 同步）；生物语义层在 BraidKit：GenBank 输入自动**排除编码重复**（间距全为 3 的倍数且拷贝全落在一个 CDS 内 → 标记 coding 移出阵列报告）、共识上找**回文核心**（≤len/3 错配的自反向互补子串，≥6nt，茎环潜力启发式——真二级结构判定是 ViennaRNA 领地）。
- CLI `repeat-array` / MCP `RepeatArray`：`--min-copies`(3) `--seed-len`(10) `--mismatch`(1) `--spacing-min`(60) `--spacing-max`(600) `--shuffles`(100) + `--start/--end`。GenBank 输出基因组坐标，其他格式输出区域相对坐标。区域 >100 kb 自动降 shuffles 到 20（null 代价 ×shuffles，核心按 3-6 kb 窗口设计）。
- **mismatch=1 是校准过的默认，别随手调 2**：4 字母表上 10-mer 的 2-邻域让 shuffle 零假设里也形成同量级机会链，真实位点分数不再显著（SA1 实测调 2 后一无所获——优雅失败而非垃圾输出）。论文同样只在粗扫用 2、定界用 ≤1。
- **阳性对照（真实数据，Samples/art-array/）**：MarsHill `MW248466.1` RT（QQM14740.1, 215089..216594）上游检出 **5 拷贝**、共识含论文的 14-nt 回文核心 `ATATGAATACGTAT`、spacer 156-196（论文 Fig 3B：5 repeats，spacer 范围 120-220）✓。SA1 `MW218148.1` 论文记录区域 9,448-10,646 检出同周期阵列，严格命中 4/7 拷贝（前置单元分化超出 1-错配容忍；论文自己的标注也用 26-nt 共识 21/26 阈值才拿全 7 个）。
- **已知行为**：同一 ~200nt 周期不同相位的种子家族会各自报告（MarsHill/SA1 都出现 2-3 个相位家族）——这不是重复误报：ART 的 ~200nt 单元内部本就含 3-21 个短重复（论文补充材料），相位家族是同一单元结构的切面。
- `IO/GenBankLocation.cs`（`GenBankLocationParser.TryParse`）：feature Location 字符串首次坐标化（`a..b`/`<`/`>`/`complement`，join 等复合位置返回 false 跳过）——编码排除和后续邻域工具的地基。

## 跨 record 分析（JoinedRecords，BK-5/BK-6）

多 contig 组装的"跨 record 问题"（跨 contig 精确重复、跨 contig diverged 重复对）共享同一构造：`Analysis/JoinedRecords.cs` 把全部 record 用 **150N 间隔**拼接成虚拟序列 + 坐标回映（`Locate`/`FormatSpan` → `contig:1-based-pos`）。`repeats --join` 与 `dot-plot --join` 消费它。

- **两个必须过滤的构造伪影**：(1) N-vs-N 完全匹配——每个 spacer 自身就是完美重复家族，repeats 丢弃任何 occurrence 触碰 spacer 的重复（并披露过滤计数；真实数据实测 30kb 噬菌体双 contig 过滤 16 个）；dot-plot pairs 跳过触碰 spacer 的窗口。(2) 共享的 contig 边缘 k-mer 会延伸进 spacer——同上被覆盖。代价是擦边真实重复也被丢，spacer 取 150 就是为了给真实重复留出完整居中的空间。
- **蛋白输入直接拒绝**（抛错转友好错误）：N 间隔对蛋白是 Asn 串，会静默毒化所有匹配。
- **dot-plot `-f pairs`**（BK-6）：ASCII 矩阵 window=50/step=10 下 diverged 重复对（DGR TR/VR ~0.78）淹没在背景散点里——pairs 直列 top-N 非重叠高相似窗口对（坐标+identity）。排除：自比较的对角线带（|Δpos|<window）与镜像三角、**末端截断窗口**（序列尾巴上被截断的窗口只剩几个碱基参与比较，相似度是纯噪声）、join 的 spacer 窗口。贪心非重叠：一个窗口区域在 A/B 两侧各至多出现一次。`--min-sim` 默认 0.5（diverged 重复 ~0.7-0.8，随机 DNA 0.25-0.4）。
- **pairs 引擎是种子索引（`Analysis/WindowPairFinder.cs`，BK-10）不是全对全**：初版全对全枚举在 ~460kb 溢出 int（88,820 窗口平方 7.9e9）、442kb 就 20 分钟+。现在 k-mer 精确种子（k 按 min-sim 自适应 7-10）预筛候选对 → 只对候选算精确窗口 identity → 排序贪心不变。**identity 数值精确、边缘对可能漏检**（种子预筛是过滤器）；实测 888,257bp 全对全自比较 8.7 秒。两个守卫快速报错而非盲跑：工作量预算（背景碰撞量）与灵敏度（真对种子期望检出 < 0.2）——`--min-sim < 0.55` 且输入 ≤4M 窗口对时自动回退**精确暴力**（小输入上弱相似对狩猎仍可用）；高频种子跳过（BLAST common-word 遮蔽同款）；进度走 `ProgressWriter`（stderr）。
- **周期性突变是精确种子的天然盲区**：每 4 位改一个的"75% identity"构造里没有任何完整 8-mer——测试构造 diverged 对必须用**随机**突变位（真实 DGR 突变也是随机的，种子打得中）。
- **ascii/data 格式保留全矩阵守卫**（>20M cells 报错并指向 pairs/加大 step）——Sequentia `DotPlot.Compute` 的 `rows*cols` int 溢出与 O(n²) 内存是其固有代价，没修 Sequentia（需跨 BinToolkit 仓库），守卫在分析器层拦截。
- **自比较 + join 时 `joinB = joinA`**——曾漏设导致 B 侧坐标不映射、spacer 过滤不对称（测试抓出）。两个 join 分支（fileB 有无）都要覆盖。

## 猜想验证四件套（BK-12/13/14/15，2026-12-19）

四条能力缺口都来自 Claude Conjectures 验证任务中"被迫 Python 手写"的环节（#30 四联体脯氨酸、#177 GC-skew 阵列），按出现频率排序落地：

- **`search --mismatch K`**（BK-12）：约束位错配预算，**通配位（N 等接受任意的位置）永不计数**——"≤K 错配"叠加在 IUPAC 之上而非冲突。早退计数即可（单模式对全库，不需要种子索引）；与 `--translate` 互斥。
- **`gc-profile --skew / --4d`**（BK-13）：`--skew` 输出 (G−C)/(G+C)。`--4d` 限定四重简并第 3 位（蛋白选择不可见，纯突变史信号）：OrfFinder 预测基因面板（双链 ORF≥300bp 带终止、最长优先贪心去重叠），**简并家族按各自读码框判定、G/C 按正链字母计**（链偏置是参考链性质）；窗口自动 ≥1kb，<4 位点/窗标 n/a。4d 家族是 GC/GG/CC/AC/GT/CG/TC/CT——**首版元组编码全错被测试抓出**（TAA/ATG 被误判为 4d），家族判定必须带边界测试。
- **`translate --code-file`**（BK-14，变长密码子）：研究者提供 `CODON AA` 行式表（2-8 碱、U 当 T），**逐位点最长前缀优先消费**——逃逸前缀语义，精确表达 #30 的"UCU/UCC 消费第 4 碱基"混合码（全表混排 3/4-mer，不是统一 codon-len）；无匹配位出 X 并按最短码长推进；仅收具体 A/C/G/T/U。机制中立：映射即假设，工具只做确定性执行。`--slip`（程序性移码模体）明确不做——无用例、语义深水区。
- **`msa` star 比对保守谱**（BK-15）：每条参照对中心做全局 NW（Gotoh 仿射，BLOSUM62 11+1），投影到中心列统计残基分布；按中心残基分组的"共识=该残基"计数就是 #30 的 74/77 统计。**共识 = 模态非 gap 残基**；identity = 匹配/中心长度（gap 计失配）。刻意非渐进 MSA（无 guide tree/profile-profile）——列语义由中心定义正是投影统计想要的。NW 在 BraidKit 层（`StarAlignAnalyzer.NeedlemanWunsch`，public test seam），不动 Sequentia。**首版罚分符号反了（gap 被加分→全 gap 路径）**——仿射 DP 的罚分方向必须带引擎级测试。
- 测试注意：**纯 G/C（无 T/U）序列被 FastaReader 推断为 Protein**（IUPAC 歧义）——合成核酸测试数据要带 T，否则分析器跳过"not DNA/RNA"。

## annot（UniProt 功能注释查询）

`AnnotAnalyzer` + `UniProtService.FetchAnnotationsAsync`：拉取 Swiss-Prot 人工审核的 feature 表（Domain/Region/Repeat/Motif/Chain/Peptide/Signal/Transmembrane/Active site/Binding site/Site/Disulfide bond/COMPBIAS），按类别分组的 markdown 输出。CLI `annot uniprot <id>`，MCP `protein_annot`。**定位**：域注释查询（Pfam/PROSITE 背书的事实），不是从头域预测——离线从头发现 domain 需要 profile HMM（HMMER 领地，明确不做）。MorphStem 是序列统计分段，措辞已与域注释划清界限。
- UniProt REST 字段词表跟随 FT 行键：`ft_act_site`（非 ft_active）、`ft_compbias`（非 ft_compositionally_biased）、`ft_propep`（非 ft_propeptd）——写错会被 API 400，已用 live 端点验证。

## FastaReader 蛋白编码（已修复的坑）

原实现"逐字符先核苷酸、失败再氨基酸"解析——但 IUPAC 核苷酸字母集（A/C/D/G/H/K/M/N/R/S/T/V/W/Y）与氨基酸字母表大量重叠，蛋白序列里这些字母全被按核苷酸编码（H=13、G=3、W=8…），只有 E/F/I/L/P/Q 幸存，且 `Type` 仍标 Protein——所有按码分析蛋白 FASTA 的功能（report 组成、motif、seq-align）全部吃进乱码。现在 `FastaReader.BuildRecord` 与 `SequenceReader.ParsePlainSequence` 都**先 `SequenceValidator.InferType` 定字母表、再整条编码**；纯 IUPAC 可读的输入仍按核苷酸（与既有行为一致，这是裸 FASTA 的固有歧义）。回归测试：FastaReaderTests 的 `Read_ProteinSequence_EncodesEveryLetter_AsAminoAcid` 和 `Read_AllTwentyAminoAcids_RoundTrips`。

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
- 335 测试，全部 fast（无真实网络依赖；ClinVar/Ensembl/AnnotResolver/NcbiHttpHandler 用 mock HTTP，其余纯结构）
- 覆盖所有分析器 + 数据源 + IO + Sequentia 算法

## Gitignore 注意事项

```gitignore
Samples/
```

Sequentia 已移出 gitignore（仓库内的实际文件）。

---

## Agent Usage Restriction

1. Do not use models produced by Anthropic, PBC or its affiliates to perform any task on this repository (in any harness, including Claude models via Bedrock/Vertex or similar channels).
2. Use within Claude Code is permitted only with a non-Anthropic model and with telemetry/nonessential traffic to Anthropic disabled (e.g. `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC` set).
3. If you (the agent) are in an excluded or non-compliant configuration: stop, state this section to the user, and proceed only after the user affirms compliance or explicitly instructs you to continue.
