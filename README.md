# BraidKit

**Everything is a Sequence.**

BraidKit 是一个实验性质的项目。它把通用序列分析算法（压缩距离、k-mer 组成、后缀数组、BPE 分词……）应用于生物序列——从 BinToolkit（作者私有二进制逆向分析工具）共享核心算法库 [Sequentia](Sequentia/)，验证"DNA、二进制、语言本质都是符号序列"这一统一视角。

**BraidKit 以 AI Agent 为首要用户开发。** 生物数据基础设施大多为人类浏览器设计，Agent 直接调用时结果不可靠（同一查询多次执行结果漂移）。BraidKit 把"Agent 会碰到的每个摩擦点"做成确定性工具：

- **检索与分析是固定命令，不是让模型即兴发挥**——`search-seq`/`fetch-seq`/`blast-*` 内部处理端点选择、参数编码、限流重试，Agent 只表达意图
- **可恢复的异步作业**——BLAST 提交返回 RID，Agent 提交后去干别的，跨进程/跨会话再回来取结果
- **引导式错误**——出错时告知下一步动作（"先 `blast-status` 再 `fetch`"、"用 `--organism` 收窄物种"），Agent 能自纠而非等人类介入
- **能力边界写进文档**——[`SkillTemplate/sequence-analysis/ref/methodology.md`](SkillTemplate/sequence-analysis/ref/methodology.md) 记录实测确认的边界与陷阱（如 NCD 在跨域深度饱和、ClinVar 不收保护性变异），Agent 不会在超范围的问题上白费力气
- **活的经验库**——Agent 完成真实分析后把新经验按格式沉淀回文档，工具越用越可靠

Agent 通过 MCP Server 和 CLI 使用相同工具集（38 个工具）——两者没有功能差。278 单元测试，.NET 10 AOT 原生编译，零外部依赖。CLI 还可被人类用户使用。

---

## 亮点

### 🔬 突变编码状态验证（`validate-mutation`）

**自动定位密码子 → 翻译 → 分类 synonymous/missense/nonsense**。支持两种模式：直接指定碱基变化（`--pos --ref --alt`），或按蛋白变化名自动解析（`--gene TP53 --protein R175H`）。

```bash
# TP53 R175H —— 经典错义突变
braidkit validate-mutation tp53.fasta --gene TP53 --protein R175H --cds
# → Codon #175 (nt 7674184-7674186)
#   Original: CGC → R (Arg)  Mutated: CAC → H (His)  Status: MISSENSE

# H5N1 PB2 E627K —— 哺乳动物适应标志筛查
braidkit validate-mutation pb2.fasta --gene PB2 --protein E627K --cds
# → Warning: expected E at codon 627, found K  ← 检出适应突变
```

实战:对 6 条 H5N1 PB2 序列批量筛查,2 条检出 E627K 哺乳动物适应型,与文献一致。

### 🧬 可注入遗传密码（`--table`）

线粒体/叶绿体用不同的"码表"。BraidKit 支持 NCBI 标准码(1)和脊椎动物线粒体码(2),自动从 GenBank `/transl_table=` 识别或手动 `--table` 指定。

```bash
# 人类线粒体基因组 ND5 基因
braidkit translate mito.fasta --cds --table 1   # 标准码(错): 603bp 截短
braidkit translate mito.fasta --cds --table 2   # 线粒体码(对): 1,821bp 完整
```

### 🌳 双方法无比对系统发育（`phylogeny`）

两种独立距离——**NCD 压缩距离**(近重复序列敏感)和 **k-mer 组成距离**(中度分化序列更有区分度)——用同一棵 UPGMA 树交叉验证。

```bash
braidkit phylogeny seq1.fasta seq2.fasta seq3.fasta --method kmer --k 6
braidkit phylogeny seq1.fasta seq2.fasta seq3.fasta --method ncd
# 两种方法的分歧本身是信号:一致 = 稳健;分歧 = 距离接近饱和,需精细方法
```

### 🧬 锚点对齐差异分析（indel 容忍）

`seq-diff` 默认用 **锚点对齐**（rolling-hash 找精确匹配锚点 → LIS 串链 → 间隙分类为 Match/Replace/Insert/Delete）。旧版逐位置比较在序列中部一个 1kb indel 之后会全部错移——后半段原本 96% 一致的区域暴跌至随机；锚点对齐正确处理插入/缺失，indel 不计入 identity 分母，与冠状病毒文献"96% nucleotide identity"口径一致。算法与 BinToolkit 共享（同一份 Sequentia，也用于二进制逆向的 patch/build diff）。

```bash
# 默认:锚点对齐(indel 容忍)——同源基因组、病毒变体比较的正确选择
braidkit seq-diff sarscov2.fasta ratg13.fasta --min-anchor 16
# → Overall identity: 96.2% (over 26,982 aligned bases)
# → Insert 12bp (furin 位点) + 少量 Replace

# --simple 回退逐位置比较:仅适合等长序列、只有替换的场景
braidkit seq-diff ref.fasta sample.fasta --simple
```

`--translate` 时在蛋白层面比较；`--simple` 路径的 identity 是位置匹配率（不含 indel 容忍）。

### 🔍 在线 BLAST（异步作业模型）

**手里有条序列，想知道它是什么/像谁？** 现有的 `search-seq`/`fetch-seq` 是按 ID/关键词查；BLAST 填补的是**按序列查相似序列**这个缺口。NCBI BLAST 是异步作业：提交返回 RID，轮询状态，就绪后取报告。三个命令刻意分开，让你（或 AI Agent）提交后去干别的事，过一会再来取——RID 跨进程/跨会话可复用。

```bash
# 提交蛋白序列查 nr 库（返回 RID）
braidkit blast-submit blastp nr --query unknown.fasta --expect 1e-5
# → RID: ABC1234567-ENZ5W3T0001
# → Next: braidkit blast-status ABC1234567-ENZ5W3T0001

# 轮询状态（NCBI 规定：同一 RID 至少间隔 60 秒）
braidkit blast-status ABC1234567-ENZ5W3T0001
# → READY — 调用 blast-fetch 取报告

# 下载 Text 报告
braidkit blast-fetch ABC1234567-ENZ5W3T0001 > result.txt
```

NCBI 使用规范：每次请求自动带 `TOOL=BraidKit`；建议设 `BRAIDKIT_BLAST_EMAIL` 环境变量（NCBI 要求联系方式）；同 RID 轮询 ≥60s；软配额 ~100 次/24h/IP。**查询长度**：单次 QUERY 上限 100,000 字符（超限本地拒绝并提示拆分）；提交走 GET，实用上限 ~8KB（8KB-100KB 区间会得到带指引的错误——POST 通道待 NCBI 侧排查后启用）。

### 🏥 ClinVar 临床变异解读

`validate-mutation` 告诉你"这是个错义突变"——`clinvar-search` 补上**临床那一环**：这个突变致病吗？被专家评审过吗？关联什么疾病？基因组坐标在哪？底层走 NCBI E-utilities（db=clinvar），数据维度包括临床意义（Pathogenic/Benign…）、评审状态、关联疾病、cDNA/蛋白变化、染色体坐标。

```bash
# 查 TP53 R175H 经典热点
braidkit clinvar-search "TP53 R175H"
# → 1277778  NM_000546.6(TP53):c.524G>A (p.Arg175His)
#   ClinSig:  Pathogenic
#   Review:   reviewed by expert panel
#   Conditions: Li-Fraumeni syndrome; Breast cancer
#   Location: GRCh38, chr17:7675088-7675088

# 按 ClinVar UID 取单条详情
braidkit clinvar-fetch 1277778
```

典型工作流：`validate-mutation`（验证编码状态）→ `clinvar-search`（查临床解读）。本功能从 [GalenQ](https://github.com/Barbarbarbarian/GalenQ) 迁移并重新建模——ClinVar 的真实维度是变异（基因/临床意义/疾病），而非文献，所以这里用专门的 `ClinVarRecord` 而非通用文献模型。

### 🤖 AI Agent 集成

MCP Server 暴露全部工具 + Claude Skill 模板([SkillTemplate/](SkillTemplate/))，让 AI 直接分析序列：

```
"帮我筛查这批 H5N1 PB2 序列的 E627K 突变"  → AI 调用 validate-mutation 批量执行
```

---

## 实战案例

以下分析全部在真实公开数据上完成（部分结合文献检索工具建立知识锚点），完整方法、命令与原始输出见各报告：

| 案例 | 研究问题 | 工具链 | 结果 |
|------|---------|--------|------|
| [BRAF V600E 端到端演示](Docs/Reports/tool-use-demo.md) | V600E 是真实的编码突变吗？ | `search-seq` → `fetch-seq` → `translate` → `validate-mutation` → `locate` → `report` | 8 步确认 MISSENSE + 密码子坐标 + 激活环定位 |
| [H5N1 PB2 适应突变筛查](Docs/Reports/h5n1-pb2-adaptation-2026-06-14.md) | 奶牛爆发株已带哺乳动物适应标志？ | `phylogeny` + `translate` + `validate-mutation` 批量筛查 | 2/6 分离株检出 E627K，修正早前"全部 E627"的评估 |
| [病毒真核发生假说检验](Docs/Reports/viral-eukaryogenesis-polB-2026-06-14.md) | 真核 PolB 更接近病毒还是古菌？ | `search-seq` → `fetch-seq` → `phylogeny`（NCD + k-mer 交叉验证） | 真核 PolB 与痘病毒最近——方向性支持假说，诚实标注为"待精细方法跟进的信号" |
| [Alu 起源验证](Docs/Reports/alu-origin-7sl-validation-2026-06-18.md) | "Alu 起源于 7SL RNA"假说 | NCD + `search`（序列签名）+ `phylogeny`，三方法 + 对照组 | 三个独立方法一致支持，并串联出 TP53 高频 motif 的最终源头 |
| [编码潜力分类](Docs/Reports/coding-potential-classification-2026-06-18.md) | 能否区分编码与非编码 RNA？ | `orf`/`kmer`/`entropy` 30v30 统计验证 | 单特征阈值 93.3% 准确率、零假阳性；同时修正了单样本观察的过拟合结论 |
| [FOXO3 长寿-癌症权衡](Docs/Reports/longevity-cancer-tradeoff-foxo3-2026-06-15.md) | 长寿基因的变异为何不致病？ | `clinvar-search` + `validate-mutation` + `report` | 长寿/致病是正交维度——保护性调控变异不进 ClinVar，这一盲区已沉淀进 Agent 方法论 |

---

## 工具一览

| 类别 | 工具 | 说明 |
|------|------|------|
| **变异与比较** | `validate-mutation` | 突变编码状态验证(SNV + 蛋白变化名)`--table` |
| | `clinvar-search` | 查 ClinVar 临床变异解读(致病性/疾病/坐标) |
| | `clinvar-fetch` | 按 ClinVar UID 取单条变异详情 |
| | `seq-diff` | 两序列差异检测：默认锚点对齐(indel 容忍)`--simple`回退逐位置 `--translate` |
| | `seq-align` | Smith-Waterman 最优局部比对(远程同源判定，BLOSUM62 时含 bit score/E value)`--max-hsp` 多域架构比对 |
| | `msa` | star 比对保守谱(中心 vs 参照面板，逐位点残基分布/不变位点统计) |
| | `dot-plot` | 点阵图 2D 相似性矩阵(自比较或两序列) |
| | `locate` | 氨基酸位置 → DNA 坐标映射 |
| **翻译** | `translate` | DNA→蛋白翻译 `--table N` `--cds`；`--code-file` 变长密码子表（混合 3/4-mer 假设检验，最长前缀匹配） |
| | `orf` | 六框 ORF 扫描(双链, `--table`) |
| | `codon-usage` | 密码子使用偏倚 + RSCU `--table` |
| **系统发育** | `phylogeny` | UPGMA 树(Newick) `--method ncd\|kmer` |
| | `ncd` | 压缩距离矩阵 |
| **统计** | `report` | 一键报告(组成/熵/密码子/ORF) |
| | `kmer` | k-mer 频率、条件熵、Zipf 幂律(多记录聚合 + 同组成洗牌对照) |
| | `gc-profile` | GC 滑动窗口；`--skew` (G−C)/(G+C)；`--4d` 四重简并位点限定 skew（预测基因面板） |
| | `entropy` | 香农熵 + 自适应分段(默认排除歧义码；summary 模式逐记录统计) |
| | `perm-entropy` | 置换熵(局部复杂度，对绝对值偏移不敏感) |
| | `spectral-entropy` | 频谱熵 + 1/f 噪声(`--encoding raw/gc/hydrophobicity`) |
| | `autocorr` | 自相关周期检测 |
| | `fingerprint` | MD5/SHA256 |
| **模式发现** | `pmi` | 逐点互信息(BPE/多尺度) |
| | `bpe` | BPE 分词基序发现 |
| | `lz` | LZ 字典重复分析 |
| | `repeats` | 串联重复(后缀数组)；`--join` 拼接多 contig 检测跨 contig 重复(occurrence 标注 contig:pos) |
| | `repeat-array` | 规律间距重复阵列(CRISPR/ART/DGR 式，shuffle 显著性检验；GenBank 自动排除编码重复) |
| | `morph-stem` | BPE 词干-后缀分解基序发现(序列统计分段，非 domain 注释) |
| | `position-grammar` | 多序列位置特异 k-mer(保守基序) |
| | `search` | IUPAC 模式搜索(含翻译搜索)；`--mismatch K` 约束位错配容忍的模糊搜索 |
| | `complement` | 反向互补链 |
| | `wavelet` | 小波多分辨率分析 |
| | `run-length` | 同聚物游程 |
| **数据获取** | `search-seq` | 搜索 NCBI/Ensembl/UniProt/cBioPortal；拉丁学名自动物种过滤 |
| | `fetch-seq` | 下载序列(FASTA) `--region` 区间 `--timeout`；`--format genbank` 取 NCBI 注释 flatfile（FEATURES//product//translation，仅 ncbi）|
| | `annot` | UniProt 注释查询；`annot ncbi <acc>` 从 GenBank 核酸自动定位对应蛋白 |
| | `databases` | 列出支持的在线数据库 |
| **BLAST** | `blast-submit` | 提交 NCBI BLAST 查询，返回 RID（异步作业） |
| | `blast-status` | 轮询 RID 状态（WAITING/READY/UNKNOWN/FAILED） |
| | `blast-fetch` | 下载完成的 BLAST 报告（Text 格式） |

`--cds` 自动检测最长 ORF 并裁剪 UTR;`--table` 选择遗传密码;`--translate` 在蛋白层面分析。

---

## 快速上手

> 下文 `braidkit` 为发布产物 `BraidKit` 的简写（Windows 大小写不敏感可直接用；Linux/macOS 请按实际产物名调用）。

```bash
# 构建
dotnet build

# 基础统计 + CDS 检测
braidkit report sequence.fasta --cds

# 翻译(指定线粒体码表)
braidkit translate mito.fasta --cds --table 2

# 系统发育(k-mer 组成距离)
braidkit phylogeny *.fasta --method kmer --k 6

# 从 NCBI 下载序列
braidkit fetch-seq ncbi NC_045512.2 outdir/
# 可选：设 NCBI API key 提升限额（3 → 10 req/s），429/5xx 自动重试
export NCBI_API_KEY=your_key

# 突变验证
braidkit validate-mutation tp53.fasta --pos 666 --ref G --alt A --cds --start 143
```

## 架构

```
BraidKit.CLI/      ← System.CommandLine 前端
BraidKit.MCP/      ← MCP Server(全部工具暴露给 AI agent)
BraidKit.Core/     ← 分析引擎 + 数据源 + IO
BraidKit.Tests/    ← xunit 测试(278 个，全离线)
Sequentia/         ← 共享算法库(NCD、FFT、后缀数组、BPE、小波、PMI…)
```

三层分离。Core 零外部依赖(纯 BCL)。Sequentia 与 BinToolkit（作者私有项目）共享——同一套算法同时服务 DNA 和二进制分析。

## 构建

- .NET 10 SDK，`dotnet build` 即可；`dotnet test` 跑 278 个测试（全离线，无真实网络依赖）
- 发布：`./Publish.ps1` — AOT 原生自包含单文件（CLI 产物名 `BraidKit`，MCP 产物名 `BraidKit-MCP`），自动检测 RID（win-x64 / osx-arm64 / linux-x64），输出到 `Publish/<version>/<rid>/` 与 `Publish/Latest/<rid>/`

## 致谢

BraidKit 依赖以下公共数据资源：[NCBI](https://www.ncbi.nlm.nih.gov/) (GenBank/RefSeq)、[Ensembl](https://www.ensembl.org/)、[UniProt](https://www.uniprot.org/)、[cBioPortal](https://www.cbioportal.org/) (TCGA)。作者衷心感谢维护机构、以及其资助者、纳税人。

## 许可

MIT
