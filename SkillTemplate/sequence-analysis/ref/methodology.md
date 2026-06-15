# 方法论：能力边界与工具选型

> **这是一个"活的"经验库**：记录实战中使用 BraidKit 学到的、文档里没写的经验。
> 主要由 AI Agent 在完成真实分析后贡献。每条经验带来源、日期、可信度；
> 更新时不覆盖原条目，而是追加 `[修正]` 记录。
>
> **贡献方式见文末「如何贡献经验」**。读完本文件，你应该知道：
> (1) 面对一个问题怎么选对工具；(2) 哪些问题超出 BraidKit 范围，别白费力气；
> (3) 哪些领域陷阱会让看似合理的结果失效。

---

## 一、工具选型决策树

```
你的问题是什么？
│
├─ "这条序列是什么 / 像谁?"（按序列查相似）
│  └─ blast-submit → blast-status → blast-fetch
│     · 异步作业，RID 是状态句柄，跨会话可复用
│     · 近缘用 blastn/blastp；远缘探索用 tblastn
│
├─ "这两条序列差在哪?"（两两比较）
│  ├─ 有 indel 可能（基因组、病毒变体）→ seq-diff（默认 anchor 路径）
│  ├─ 等长、只有替换（同序列不同 build）→ seq-diff --simple
│  └─ 想看蛋白层面 → seq-diff --translate
│
├─ "这个突变编码状态是什么?"（单点变异）
│  └─ validate-mutation（--gene/--protein 或 --pos/--ref/--alt）
│     · 之后再 clinvar-search 查临床致病性（仅人类变异）
│
├─ "这几条序列的进化关系?"（系统发育）
│  ├─ 近缘（种内~属级）→ phylogeny --method ncd
│  ├─ 中度分化（科~目级）→ phylogeny --method kmer
│  └─ 跨域/深层进化（数十亿年）→ ⚠️ 超出范围，需外部 MSA + ML（见经验 #2.1）
│
├─ "这条序列的组成特征?" → report（一键）/ kmer / gc-profile
│
└─ "查文献 / 查变异临床解读"
   ├─ 文献 → GalenQ（外部工具）
   └─ 人类变异临床 → clinvar-search / clinvar-fetch
```

### 选型关键判据：分化深度

BraidKit 的无比对方法（NCD/kmer）对**分化深度**极敏感——这是最重要的选型维度：

| 分化深度 | 典型场景 | 推荐方法 | 可信度 |
|----------|---------|---------|--------|
| 种内 | 同物种不同个体、病毒变体 | NCD、anchor seq-diff | ✅ 高 |
| 近缘（属~科） | 同科异属、近缘病毒 | NCD + kmer 交叉验证 | ✅ 中-高 |
| 中度（目~纲） | 跨目、跨纲 | kmer（NCD 开始饱和）| ⚠️ 中 |
| 深层（门~界） | 跨域、数十亿年 | **无可靠方法**——用外部 ML/Bayes | ❌ 超范围 |

---

## 二、能力边界（实测确认的硬边界）

> 在边界外用 BraidKit 会得到**看似合理但不可信**的结果——工具不会报错，但答案没意义。

### 经验 #2.1 — NCD/kmer 在跨域深度饱和

- **来源**: `Docs/Reports/viral-eukaryogenesis-polB-2026-06-14.md`（7 条 PolB 蛋白，3 域对比）
- **日期**: 2026-06-14
- **可信度**: 高（两次独立实战确认：PolB 报告 + m7G capping enzyme 测试）
- **场景**: 比较的序列分化超过 ~20 亿年（真核 vs 古菌 vs 病毒）

**现象**: 所有两两距离挤到 0.95+，内部枝长接近 0，拓扑无信号。NCD 和 kmer 给出**不同拓扑**——这是饱和的标志。

**判断方法**: 如果距离矩阵里 max-min < 0.1，且两种方法（NCD vs kmer）拓扑不一致 → **信号已饱和，结论不可信**。

**正确做法**: 用基于位点对齐的 ML/Bayes 系统发育（MAFFT + IQ-TREE），不是 BraidKit 的定位。

---

### 经验 #2.2 — `phylogeny` 需要 ≥3 条序列

- **来源**: CLI `--help` 输出 + SARS-CoV-2 实战
- **日期**: 2026-06-14
- **可信度**: 确定（API 硬约束）

UPGMA 建树至少要 3 个叶子。两条序列只能用 `ncd` 看距离，不能建树。

---

### 经验 #2.3 — BLAST 异步作业受 NCBI 队列约束

- **来源**: viral eukaryogenesis 实战（RID 排队 >12 分钟未完成）
- **日期**: 2026-06-14
- **可信度**: 高（多次提交观察）

**现象**: blastp vs `nr`（1.25 亿序列）排队可能超 10 分钟；vs `swissprot`（精选库）快得多但仍可能数分钟。

**最佳实践**:
- 提交后（拿到 RID）**去干别的**——这是异步设计的意义。AI Agent 应利用这段空窗做其他分析。
- 同一 RID 轮询间隔 **≥60 秒**（NCBI 硬规，更频繁可能触发限流）。
- RID **跨会话/跨进程可复用**——它是纯字符串状态，不依赖进程。
- 大库（nr）慢时换 `swissprot`（小而精）或 `refseq_protein`。

---

### 经验 #2.4 — `blast-status` 可能滞后于真实状态

- **来源**: viral eukaryogenesis 实战 + blast-fetch HTML 防护修复（commit `5e5e348`）
- **日期**: 2026-06-14
- **可信度**: 高（已修进代码：`BlastService.IsHtmlErrorResponse`）

**现象**: `blast-status` 报 WAITING 但实际已完成，或反向。这是 TOCTOU 问题——status 和 fetch 是两次独立 HTTP 调用，中间状态可能变。

**对策**: 不要只依赖 status。`blast-fetch` 现在内置 HTML 错误页检测——如果 NCBI 返回 HTML（未 READY 标志），会抛 `InvalidOperationException` 提示"先 blast-status 检查"，而不是把一页 HTML 当报告吐出。

---

### 经验 #2.5 — `validate-mutation` 的基因符号映射是人类中心的

- **来源**: 架构分析（无单次实战触发）
- **日期**: 2026-06-14
- **可信度**: 中（架构推断，未经非人类物种实战验证）

`--gene TP53 --protein R175H` 背后有"基因符号 → 人类转录本 → CDS 坐标"的解析。**非人类物种**的基因符号、转录本 accession、坐标都不同，可能解析失败或映射到错误转录本。

**对策**: 非人类变异分析用 `--pos/--ref/--alt` 模式（直接给坐标），自行确认参考序列和坐标正确。

---

### 经验 #2.6 — ClinVar 仅有人类变异数据

- **来源**: clinvar-search 实战 + UniProt/NCBI 检索观察
- **日期**: 2026-06-14
- **可信度**: 确定（数据库覆盖事实）

`clinvar-search` 返回人类临床变异解读。非人类物种（兽医、植物病理）几乎无数据。**算法层**（AnchorDiff、kmer）对任何物种有效，**数据层**是人类中心的。

---

### 经验 #2.7 — ClinVar 的"保护性变异盲区"

- **来源**: longevity-cancer tradeoff 实战（FOXO3 长寿变异查询）
- **日期**: 2026-06-15
- **可信度**: 高（实证：FOXO3 在 ClinVar 126 条变异，0 Pathogenic、0 关联疾病）

**现象**: 用 `clinvar-search` 查"长寿基因"（如 FOXO3）会得到误导性的"这个基因没有临床意义"的假象——126 条变异全是 Uncertain/Likely benign，无一条关联疾病。但 FOXO3 是公认的长寿基因（rs2802292 在百岁老人 GWAS 中反复验证）。

**根因**: ClinVar 收录的是**致病性（pathogenicity）**变异——破坏蛋白、导致疾病的突变。长寿/保护性变异（如 FOXO3 rs2802292，一个内含子调控 SNP）是**功能性微调**（影响表达水平，不改变蛋白结构），既不"致病"也不是经典外显子 missense，因此**不在 ClinVar 的收录范围**。

**对策**: 不要用 ClinVar 研究"保护性/有益"表型（长寿、抗病、增强体质）。ClinVar 答得好"这个变异致不致病"，答不了"这个变异有没有保护作用"。保护性变异应查 GWAS Catalog 或专门表型数据库。

---

### 经验 #2.8 — 小 indel 可能被 anchor-diff 吸收

- **来源**: SARS-CoV-2 vs RaTG13 furin site 实战
- **日期**: 2026-06-14
- **可信度**: 高（实测：12bp furin 插入未单独报告为 Insert）

**现象**: 当小 indel（如 12bp）嵌在大段相似区域里，它可能被周边 Replace 段吸收，不单独报告为 Insert/Delete。

**对策**: 找特定已知 motif 的插入/缺失，用 `search` 直接定位 motif，比依赖 diff 报告更可靠。

---

## 三、领域陷阱（实战教训）

### 经验 #3.1 — 嗜热生物的氨基酸组成是热适应混淆

- **来源**: `viral-eukaryogenesis-polB-2026-06-14.md`（修正记录）
- **日期**: 2026-06-14
- **可信度**: 高（有对照实验验证）

**陷阱**: 嗜热古菌/细菌的蛋白极端富集 Ile/Glu（如 M. jannaschii PolB 的 Ile 25%），初看"组成远离真核、接近某些病毒"。但这是**热适应，不是谱系信号**。

**对策**: 跨物种氨基酸组成比较时，**必须补一个中温（~37°C）近缘物种作对照**。若中温对照组成与真核相似，说明"远离"是环境适应假象。

---

### 经验 #3.2 — 绝对坐标在 indel 累积后不可比

- **来源**: SARS-CoV-2 furin site 定位实战
- **日期**: 2026-06-14
- **可信度**: 高（实测：SARS-CoV-2 nt 23603 在 RaTG13 对应到完全不同区域）

**陷阱**: 两条序列间若有 indel，**绝对 nt 坐标会错移**。SARS-CoV-2 的 nt 23603 在 RaTG13 里对应到完全不同区域，因为前面累积的 indel 让坐标偏移。

**对策**: 跨序列坐标比较**必须先做对齐**（anchor-diff 的链就是坐标映射）。不要直接取"同坐标"片段对比，除非确认该区域前无 indel。

---

### 经验 #3.3 — `search-seq` 默认只搜 UniProt reviewed 条目

- **来源**: search-seq 实战 + 代码（`UniProtService` 默认 `reviewed:true`）
- **日期**: 2026-06-14
- **可信度**: 确定（代码确认）

UniProt 搜索默认加 `reviewed:true`（仅 Swiss-Prot 人工审核），减少错误命中，但也可能漏掉未审核有效条目。搜不到时在 query 显式加 `reviewed:false`。

---

### 经验 #3.4 — NCBI E-utilities 速率限制（3 req/s，无 API key）

- **来源**: ClinVar 集成 + 429 处理代码
- **日期**: 2026-06-14
- **可信度**: 确定（NCBI 文档）

`search-seq`/`fetch-seq`/`clinvar-search`/BLAST 轮询都走 NCBI E-utilities。无 API key 限速 3 req/s，超限触发 429。ClinVar 已对 429 抛清晰异常（提示设 NCBI API key 提升到 10 req/s）。批量操作注意节流。

---

## 四、推荐工作流（实战验证）

### 变异分析闭环（人类）
```
validate-mutation（验证编码状态）→ clinvar-search（查临床致病性）
```
例：`validate-mutation ... --protein R175H` → MISSENSE → `clinvar-search "TP53 R175H"` → Pathogenic / Li-Fraumeni。
- 来源：ClinVar 集成实战，2026-06-14

### 病毒变体比较（近缘）
```
fetch-seq 取序列 → seq-diff（anchor，看 indel）+ search（定位已知 motif）→ phylogeny（NCD，验证整体相似度）
```
例：SARS-CoV-2 vs RaTG13，seq-diff 给 95.94% identity，search 定位 furin motif。
- 来源：SARS-CoV-2 furin 实战，2026-06-14

### 深层进化问题（⚠️ 超范围）
```
BraidKit 只做：数据获取（fetch-seq）+ 初步筛查（"某类生物有没有某酶"）
交给外部工具：MSA（MAFFT）→ ML 系统发育（IQ-TREE）
```
BraidKit 的价值在**快速筛查**——识别值得深挖的模式，不给出定论。
- 来源：viral-eukaryogenesis-polB 报告，2026-06-14

---

## 如何贡献经验

> 这个文件主要由 AI Agent 在完成真实分析后更新。下面是贡献格式——**严格遵循，让条目可被后续 Agent 解析和更新**。

### 新增一条经验

在对应章节（二/三/四）末尾追加，用这个模板：

```markdown
### 经验 #<章节>.<序号> — <一句话标题>

- **来源**: `Docs/Reports/<报告名>.md` 或 "CLI 实战" 或 "代码分析"
- **日期**: YYYY-MM-DD
- **可信度**: 确定 / 高 / 中 / 低（一句话理由）
- **场景**: <什么情况下适用>

**现象/陷阱/对策**: <详细描述>
```

序号规则：`#<章节>.<该章节内递增>`，如经验 #2.8 是"能力边界"章节的第 8 条。

### 更新一条经验（不覆盖原文）

在原条目末尾追加 `[修正]` 块，**不删除原内容**：

```markdown
> **[修正 YYYY-MM-DD]** <来源>: <原结论哪里不对>。更新结论：<新结论>。
> 原因：<为什么改>。
```

参考 `viral-eukaryogenesis-polB-2026-06-14.md` 末尾的修正记录格式。

### 可信度标注约定

| 标签 | 含义 |
|------|------|
| **确定** | API 硬约束、数据库事实、代码确认 |
| **高** | 多次实战或对照实验验证 |
| **中** | 单次实战或架构推断，未经独立验证 |
| **低** | 初步观察，可能偶然 |

### 何时贡献

- 发现工具在某个场景**给出了误导性结果**（即使没报错）→ 能力边界或陷阱
- 发现某个**选型决策**比文档建议的更好 → 决策树或推荐工作流
- **推翻或修正**了已有经验 → 追加修正块
- 学到一个**领域特定的注意事项**（如嗜热混淆）→ 领域陷阱

### 何时不贡献

- 单条命令的语法/参数说明 → 属于其他 ref/ 文档，不属于 methodology
- 未经测试的猜测 → 先做实战，有数据再贡献
- 只适用于某个特定序列的偶然现象 → 要能抽象成可复用的经验
