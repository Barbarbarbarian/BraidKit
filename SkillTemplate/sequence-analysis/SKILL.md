---
name: "sequence-analysis"
description: "基因序列分析（DNA/RNA/蛋白质）—— 统计、翻译、变异检测、系统发育"
metadata:
  openclaw:
    emoji: "🧬"
    os: [__OS__]
read_when:
  - User wants to analyze a genetic sequence (DNA, RNA, or protein)
  - User needs to compare sequences or find differences
  - User needs to translate DNA/RNA to protein or find ORFs
  - User wants to assess a mutation's coding status or protein impact
  - User wants to build a phylogenetic tree or compute sequence distances
  - User wants to analyze codon usage, GC content, or sequence complexity
  - User has a cancer mutation (gene + protein change) and wants to verify it
---

# Sequence Analysis

> **BraidKit 以 AI Agent 为首要用户开发**——你就是它的目标调用者：异步作业（BLAST RID）让你提交后去干别的，引导式错误告诉你下一步，能力边界文档防止你在超范围问题上白费力气。
>
> **CLI 工具路径：** 本 Skill 目录下的 `bin/BraidKit`。
> 所有 `braidkit` 命令均通过 `bin/BraidKit` 执行。
>
> **分析引擎：** 本地运行，不依赖网络（联网命令仅限数据检索类：`search-seq` / `fetch-seq` / `annot` / `blast-*` / `clinvar-*`）。
> **MCP Server：** `bin/BraidKit-MCP` 可作为 AI Agent 的 tool-use 接口。
>
> **输入格式：** FASTA（`.fa`, `.fasta`, `.fna`, `.faa`）、FASTQ（`.fq`, `.fastq`）、GenBank（`.gb`, `.gbk`）。
> **输出格式：** 终端可读的 markdown 文本（含表格/结构化数据）。
>
> **这是一个"活的" skill：** `ref/methodology.md` 是由 AI Agent 在实战分析后持续更新的经验库（能力边界、工具选型、领域陷阱）。完成一次真实分析后，把学到的经验按该文件文末格式贡献进去。

> **⚠️ 用工具前先读 [`ref/methodology.md`](ref/methodology.md) 的能力边界章节**——不是所有序列问题 BraidKit 都能可靠回答（例如跨域深层进化，NCD/kmer 距离会饱和）。那里也记录了实战陷阱（嗜热组成混淆、indel 后坐标不可比等）和工具选型决策树。

## 快速参考

```bash
# 一键报告：序列组成 + GC + 指纹 + 熵 + 密码子 + ORF
bin/BraidKit report  sequence.fasta --cds

# 翻译：DNA→蛋白质
bin/BraidKit translate  sequence.fasta --frame 2 --cds

# 突变验证（输入蛋白变化，自动解析）
bin/BraidKit validate-mutation  transcript.fasta --gene TP53 --protein R175H --cds

# 序列比对
bin/BraidKit seq-diff  a.fasta -b b.fasta --translate --cds

# 系统发育
bin/BraidKit ncd  seq1.fasta seq2.fasta seq3.fasta
```

## 工具总览

| 类别 | 命令 | 功能 |
|------|------|------|
| **组成** | `kmer`, `gc-profile`, `complement`, `fingerprint`, `entropy`, `perm-entropy` | 碱基频率、GC、反向互补、哈希指纹、香农熵、排列熵 |
| **翻译** | `translate`, `orf`, `codon-usage` | DNA→蛋白质、阅读框、密码子偏倚 |
| **变异** | `validate-mutation`, `seq-diff`, `locate`, `search`, `clinvar-search`, `clinvar-fetch` | 突变验证、差异(indel容忍)、坐标映射、模式搜索、临床解读 |
| **比对** | `seq-align` | Smith-Waterman 局部比对（`A B` 或 `A -b B`，BLOSUM62/DNA）|
| **周期性** | `autocorr`, `spectral-entropy`, `wavelet`, `dot-plot` | 重复周期、频谱、多分辨率分析、点图 |
| **模式发现** | `pmi`, `bpe`, `lz`, `repeats`, `repeat-array`, `run-length`, `position-grammar`, `morph-stem` | 互信息、分词、字典、串联重复、规律重复阵列、游程、位置语法、词干形态 |
| **系统发育** | `ncd`, `phylogeny` | 压缩距离、UPGMA 树 |
| **综合分析** | `report` | 一键报告（8 行/序列） |
| **数据检索** | `search-seq`, `fetch-seq`, `annot` | NCBI/Ensembl/UniProt/cBioPortal 检索；annot 从 GenBank 自动定位 UniProt 注释 |
| **BLAST** | `blast-submit`, `blast-status`, `blast-fetch` | NCBI BLAST 异步作业（按序列查相似）|

各工具详细语法见 `ref/` 目录。

## 工作流

### 1. 突变编码状态验证（肿瘤基因）

```bash
# Step 1: 查真实肿瘤突变（可选）
bin/BraidKit search-seq cbioportal "TP53" --organism brca --max 5

# Step 2: 下载参考转录本
bin/BraidKit fetch-seq ncbi NM_000546  ./data

# Step 3: 验证突变
bin/BraidKit validate-mutation  ./data/NM_000546.fasta --gene TP53 --protein R175H --cds
# → MISSENSE (Arg→His) ✅
```

### 2. 流感病毒大流行风险评估

```bash
# 检查 PB2 E627K（关键哺乳动物适应标志）
bin/BraidKit locate  h5n1_pb2.fasta --aa 627 --cds

# 检查 HA 受体结合位点
bin/BraidKit locate  h5n1_ha.fasta --aa 220 --cds

# 多序列蛋白级比较
bin/BraidKit seq-diff  h5n1_a.fasta -b h5n1_b.fasta --translate --cds
```

### 3. 病毒变异株进化分析

```bash
# 下载原始毒株 + 变异株
bin/BraidKit fetch-seq ncbi NC_045512  ./data

# 翻译 S 蛋白比较
bin/BraidKit seq-diff  delta.fasta -b wuhan.fasta --start 21563 --end 25384 --translate --cds

# 计算 NCD 系统发育
bin/BraidKit ncd  reference.fasta delta.fasta omicron.fasta
```

### 4. 细菌耐药性突变验证

```bash
# 验证利福平耐药突变
bin/BraidKit validate-mutation  rpoB.fasta --gene rpoB --protein S450L --cds

# 验证异烟肼耐药突变
bin/BraidKit validate-mutation  katG.fasta --gene katG --protein S315T --cds
```

## 核心约定

### Frame 编号

- **CLI 参数输入：** 1-based（`--frame 1/2/3`）
- **内部计算：** 0-based（`0/1/2`，对应核苷酸偏移量）
- **输出显示：** 1-based（`Frame +1/+2/+3`）

### CDS 自动检测（`--cds`）

- 扫描全部 3 个正向阅读框
- 选**最长 ATG→Stop ORF**
- 最低长度：300bp（100aa × 3bp）
- 仅对 DNA/RNA 序列生效
- 使用硬编码碱基值：`A=0, T=1, G=3`

### 环境变量

| 变量 | 默认值 | 作用 |
|------|--------|------|
| `BRAIDKIT_CDS` | 关闭 | 设为 `1` 全局开启 CDS 检测 |
| `BRAIDKIT_FRAME` | 1 | 设默认阅读框（1/2/3） |

### MCP Server

BraidKit-MCP 注册了全部工具的 MCP 接口。
支持 MCP 协议的 AI Agent 可直接连接调用。

```python
# Agent 通过 MCP 调用示例
# 连接: bin/BraidKit-MCP
# 工具: ValidateMutation(filePath, gene="TP53", proteinChange="R175H", cds=true)
# 返回: { status: "MISSENSE", codon: "CGC→CAC", change: "R→H" }
```

## 参考文档

各工具的详细语法见本目录下的 `ref/`：

| 文件 | 内容 |
|------|------|
| `ref/composition.md` | kmer, gc-profile, complement, fingerprint |
| `ref/translation.md` | translate, orf, codon-usage |
| `ref/variants.md` | validate-mutation, seq-diff, locate, search |
| `ref/periodicity.md` | autocorr, spectral-entropy, wavelet |
| `ref/patterns.md` | pmi, bpe, lz, repeats, run-length |
| `ref/phylogeny.md` | ncd, phylogeny |
| `ref/report.md` | report |
| `ref/data-sources.md` | search-seq, fetch-seq |
| `ref/methodology.md` | **能力边界、工具选型决策树、领域陷阱、实战经验（活的文档）** |
| `ref/options.md` | 通用参数（--cds, --frame, --start/--end） |
