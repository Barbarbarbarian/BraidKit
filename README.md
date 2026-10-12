# BraidKit

**Everything is a sequence.** BraidKit 把通用序列分析算法（压缩距离、k-mer 组成、后缀数组、BPE 分词……）应用于生物序列——从 [BinToolkit](https://github.com/Barbarbarbarian/BinToolkit)（二进制逆向分析工具）共享核心算法库 [Sequentia](Sequentia/)，验证"DNA、二进制、语言本质都是符号序列"这一统一视角。

**BraidKit 以 AI Agent 为首要用户开发。** 生物数据基础设施大多为人类浏览器设计，Agent 直接调用时结果不可靠（同一查询多次执行结果漂移）。BraidKit 把"Agent 会碰到的每个摩擦点"做成确定性工具：

- **检索与分析是固定命令，不是让模型即兴发挥**——`search-seq`/`fetch-seq`/`blast-*` 内部处理端点选择、参数编码、限流重试，Agent 只表达意图
- **可恢复的异步作业**——BLAST 提交返回 RID，Agent 提交后去干别的，跨进程/跨会话再回来取结果
- **引导式错误**——出错时告知下一步动作（"先 `blast-status` 再 `fetch`"、"用 `--organism` 收窄物种"），Agent 能自纠而非等人类介入
- **能力边界写进文档**——[`SkillTemplate/sequence-analysis/ref/methodology.md`](SkillTemplate/sequence-analysis/ref/methodology.md) 记录实测确认的边界与陷阱（如 NCD 在跨域深度饱和、ClinVar 不收保护性变异），Agent 不会在超范围的问题上白费力气
- **活的经验库**——Agent 完成真实分析后把新经验按格式沉淀回文档，工具越用越可靠

人类研究者通过 CLI 使用同一套引擎与全部命令；Agent 通过 MCP Server 调用相同能力——两者没有功能差。266 单元测试，.NET 10 AOT 原生编译，零外部依赖。

---

## 亮点

### 🔬 突变编码状态验证（`validate-mutation`）

**自动定位密码子 → 翻译 → 分类 synonymous/missense/nonsense**。支持两种模式：直接指定碱基变化（`--pos --ref --alt`），或按蛋白变化名自动解析（`--gene TP53 --protein R175H`）。

```bash
# TP53 R175H —— 经典错义突变
braidkit validate-mutation tp53.fasta --gene TP53 --protein R175H --cds
# → Codon #175  CGC→CAC  R(Arg)→H(His)  MISSENSE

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

`seq-diff` 默认用 **锚点对齐**（rolling-hash 找精确匹配锚点 → LIS 串链 → 间隙分类为 Match/Replace/Insert/Delete）。旧版逐位置比较在序列中部一个 1kb indel 之后会全部错移——后半段原本 96% 一致的区域暴跌至随机；锚点对齐正确处理插入/缺失，indel 不计入 identity 分母，与冠状病毒文献"96% nucleotide identity"口径一致。算法共享自 [BinToolkit](https://github.com/Barbarbarbarian/BinToolkit)（同一份 Sequentia，也用于二进制逆向的 patch/build diff）。

```bash
# 默认:锚点对齐(indel 容忍)——同源基因组、病毒变体比较的正确选择
braidkit seq-diff sarscov2.fasta ratg13.fasta --min-anchor 16
# → Overall identity: 96.2% (over aligned regions)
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

NCBI 使用规范：每次请求自动带 `TOOL=BraidKit`；建议设 `BRAIDKIT_BLAST_EMAIL` 环境变量（NCBI 要求联系方式）；同 RID 轮询 ≥60s；软配额 ~100 次/24h/IP。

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

## 工具一览

| 类别 | 工具 | 说明 |
|------|------|------|
| **变异** | `validate-mutation` | 突变编码状态验证(SNV + 蛋白变化名)`--table` |
| | `clinvar-search` | 查 ClinVar 临床变异解读(致病性/疾病/坐标) |
| | `clinvar-fetch` | 按 ClinVar UID 取单条变异详情 |
| | `seq-diff` | 两序列差异检测：默认锚点对齐(indel 容忍)`--simple`回退逐位置 `--translate` |
| | `locate` | 氨基酸位置 → DNA 坐标映射 |
| **翻译** | `translate` | DNA→蛋白翻译 `--table 1\|2` `--cds` |
| | `orf` | 六框 ORF 扫描(双链, `--table`) |
| | `codon-usage` | 密码子使用偏倚 + RSCU `--table` |
| **系统发育** | `phylogeny` | UPGMA 树(Newick) `--method ncd\|kmer` |
| | `ncd` | 压缩距离矩阵 |
| **统计** | `report` | 一键报告(组成/熵/密码子/ORF) |
| | `kmer` | k-mer 频率、条件熵、Zipf 幂律 |
| | `gc-profile` | GC 滑动窗口 |
| | `entropy` | 香农熵 + 频谱熵 + 1/f 噪声 |
| | `autocorr` | 自相关周期检测 |
| | `fingerprint` | MD5/SHA256 |
| **模式发现** | `pmi` | 逐点互信息(BPE/多尺度) |
| | `bpe` | BPE 分词基序发现 |
| | `lz` | LZ 字典重复分析 |
| | `repeats` | 串联重复(后缀数组) |
| | `search` | IUPAC 模式搜索(含翻译搜索) |
| | `complement` | 反向互补链 |
| | `wavelet` | 小波多分辨率分析 |
| | `run-length` | 同聚物游程 |
| **数据获取** | `search-seq` | 搜索 NCBI/Ensembl/UniProt/cBioPortal；拉丁学名自动物种过滤 |
| | `fetch-seq` | 下载序列(FASTA) `--region` 区间 `--timeout`（大染色体可分块取）|
| | `annot` | UniProt 注释查询；`annot ncbi <acc>` 从 GenBank 核酸自动定位对应蛋白 |
| **BLAST** | `blast-submit` | 提交 NCBI BLAST 查询，返回 RID（异步作业） |
| | `blast-status` | 轮询 RID 状态（WAITING/READY/UNKNOWN/FAILED） |
| | `blast-fetch` | 下载完成的 BLAST 报告（Text 格式） |

`--cds` 自动检测最长 ORF 并裁剪 UTR;`--table` 选择遗传密码;`--translate` 在蛋白层面分析。

---

## 快速上手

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
Sequentia/         ← 共享算法库(NCD、FFT、后缀数组、BPE、小波、PMI…)
```

三层分离。Core 零外部依赖(纯 BCL)。Sequentia 与 [BinToolkit](https://github.com/Barbarbarbarian/BinToolkit) 共享——同一套算法同时服务 DNA 和二进制分析。

## 构建

- .NET 10 SDK
- macOS ARM64 / Linux x64
- `dotnet build` 即可

## 致谢

BraidKit 依赖以下公共数据资源：[NCBI](https://www.ncbi.nlm.nih.gov/) (GenBank/RefSeq)、[Ensembl](https://www.ensembl.org/)、[UniProt](https://www.uniprot.org/)、[cBioPortal](https://www.cbioportal.org/) (TCGA)。这些数据库才是真正的知识提供者。

## 许可

MIT
