# 数据检索工具

## search-seq

搜索在线序列数据库。

```bash
# NCBI GenBank 搜索基因（拉丁双名自动识别为物种过滤）
bin/BraidKit search-seq ncbi "BRCA1" --organism human --max 10

# cBioPortal 搜索肿瘤突变
bin/BraidKit search-seq cbioportal "TP53" --organism brca --max 10

# UniProt 搜索蛋白质
bin/BraidKit search-seq uniprot "P04637" --max 5

# Ensembl —— 仅支持基因符号查找（REST 无自由文本搜索），必须带物种
bin/BraidKit search-seq ensembl "BRCA2" --organism human --max 10
```

输出：匹配记录的 accession、名称、长度、数据库链接。

> **能力边界**：`search-seq ensembl` 只做**物种 + 基因符号**精确查找（Ensembl REST 没有自由文本搜索端点）。自由文本/关键词搜索用 ncbi 或 uniprot。

> UniProt 搜索默认仅返回 Swiss-Prot 审核条目（`reviewed:true`），减少错误命中。搜不到时在 query 里加 `reviewed:false`。

## fetch-seq

按 accession ID 下载序列，保存为 FASTA 文件。支持区间抓取与超时控制。

```bash
bin/BraidKit fetch-seq ncbi NM_000546  ./output
bin/BraidKit fetch-seq ncbi NC_045512  ./output
bin/BraidKit fetch-seq uniprot P04637  ./output

# 大染色体:用 --region 分块取(1-based 含端),否则可能超时
bin/BraidKit fetch-seq ncbi CM001379.3 ./output --region 1-2000000
# 超时可调(默认 300 秒)
bin/BraidKit fetch-seq ncbi CM001379.3 ./output --region 1-8000000 --timeout 600
```

输出：`<accession>.fasta` 文件（区间抓取时文件名与 header 带 `:start-stop` 标记）。

> 仅 ncbi/ensembl 支持区间；uniprot 对 --region 报错（不静默忽略）。

## databases

列出所有可用数据库。

```bash
bin/BraidKit databases
```

当前支持：`ncbi`、`ensembl`、`uniprot`、`cbioportal`。

### 各数据库说明

| 数据库 | 说明 |
|--------|------|
| `ncbi` | NCBI GenBank — 核酸与蛋白质序列 |
| `ensembl` | Ensembl — 基因组序列、转录本、基因注释 |
| `uniprot` | UniProt — 蛋白质序列、功能注释 |
| `cbioportal` | cBioPortal — 肿瘤基因组突变数据（TCGA） |

---

## BLAST 在线搜索（异步作业）

NCBI BLAST 按序列查相似序列——填补 search-seq（按 ID/关键词查）覆盖不到的"手里有条序列，想知道它像谁"场景。BLAST 是**异步作业**：提交返回 RID → 轮询状态 → 就绪后取报告。三个命令刻意分开，让你（或 AI Agent）提交后去干别的，过一会再来取——**RID 跨会话/跨进程可复用**（纯字符串状态）。

> **能力边界提示**：BLAST 受 NCBI 公共队列约束。blastp vs `nr`（1.25 亿序列）排队可能 >10 分钟；`swissprot`/`refseq_protein` 快得多。详见 [`methodology.md`](methodology.md) 经验 #2.3。

### blast-submit

提交查询，返回 RID。

```bash
bin/BraidKit blast-submit <program> <database> --query <file|seq> [options]
```

- `program`：blastn / blastp / blastx / tblastn / tblastx
- `database`：NCBI 库，如 nr / nt / swissprot / refseq_rna / refseq_protein
- `--query` / `-q`：FASTA 文件路径 **或** 裸序列字母（`File.Exists` 判断）
- `--expect` / `-e`：期望阈值，默认 10
- `--hitlist` / `-l`：保留的最大命中数（HITLIST_SIZE），默认 50
- `--alignments`：报告中显示的比对数，默认 50
- `--descriptions`：报告中显示的一行描述数，默认 50
- `--entrez-query`：ENTREZ 过滤，如 `"Homo sapiens[Organism]"`

```bash
# 蛋白序列查 nr 库
bin/BraidKit blast-submit blastp nr --query unknown.fasta --expect 1e-5
# → RID: ABC1234567-ENZ5W3T0001
```

### blast-status

轮询 RID 状态。

```bash
bin/BraidKit blast-status <rid>
```

输出 `WAITING` / `READY` / `UNKNOWN` / `FAILED` 之一（stdout），并在 stderr 提示"≥60s 后再查"。READY 时提示下一步 blast-fetch 命令。

> NCBI 硬规：同一 RID 轮询间隔 ≥60 秒，更频繁可能触发限流。

### blast-fetch

下载完成的报告（Text 格式原文）。

```bash
bin/BraidKit blast-fetch <rid>
```

- 必须先 `blast-status` 确认为 READY
- 若 RID 未就绪/已过期，抛 `InvalidOperationException`（不再透传 HTML 错误页）

```bash
# 保存报告
bin/BraidKit blast-fetch ABC1234567-ENZ5W3T0001 > result.txt
```

---

## annot — UniProt 注释查询

查 UniProt 精审注释（结构域、基序、结合位点、二硫键）。

```bash
# 直接查 UniProt 蛋白
bin/BraidKit annot uniprot P04864

# 从 GenBank 核酸 accession 自动定位对应蛋白（三级解析链）
bin/BraidKit annot ncbi NM_000546.6
```

`annot ncbi` 的解析链：
1. **GeneID xref**：从 GenBank 记录提取 GeneID，精确查 UniProt 交叉引用
2. **基因名回退**：gene + organism_name 文本检索
3. **肽段兜底**：取概念翻译的中间 50aa 做 UniProt Peptide Search（服务可用时）——能救 VP1/VP2 这类跨数据库命名不一致

命中处理：唯一命中直接输出注释；多命中列候选；零命中给可操作错误。

---

## ClinVar 临床变异解读

查 ClinVar 的临床变异解读（致病性、评审状态、关联疾病、基因组坐标）。是 `validate-mutation` 的天然补充——验证完编码状态后，用这个查临床意义。仅人类变异数据。

> **能力边界**：仅人类变异。非人类物种几乎无数据。详见 [`methodology.md`](methodology.md) 经验 #2.6。

### clinvar-search

```bash
bin/BraidKit clinvar-search "<query>" [--max 20] [--sort <key>] [--offset 0]
```

- `query`：自由文本，如 `"TP53 R175H"`、`"BRCA1 c.5266dupC"`、`"BRCA1[Gene] AND pathogenic"`
- `--max` / `-m`：最大返回数，默认 20
- `--sort` / `-s`：排序键（relevance / last_evaluated 等）
- `--offset`：分页偏移，默认 0

返回每条变异的：VariationId、Title、Gene、Protein/cDNA change、ClinicalSignificance、ReviewStatus、Conditions、染色体坐标。

### clinvar-fetch

```bash
bin/BraidKit clinvar-fetch <variation-id>
```

按 ClinVar UID（如 1277778）取单条完整详情。
