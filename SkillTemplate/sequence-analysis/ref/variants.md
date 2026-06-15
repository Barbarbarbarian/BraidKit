# 变异分析工具

## validate-mutation

验证基因突变是否为真正的编码区突变、翻译影响类型。

两种模式：

**模式 A：直接指定碱基变化**
```bash
bin/BraidKit validate-mutation seq.fasta --pos 666 --ref G --alt A --cds
```

**模式 B：通过蛋白变化自动解析（推荐）**
```bash
bin/BraidKit validate-mutation transcript.fasta --gene TP53 --protein R175H --cds
bin/BraidKit validate-mutation transcript.fasta --gene KRAS --protein G12V --cds
bin/BraidKit validate-mutation transcript.fasta --gene BRAF --protein V600E --cds
```

输出分类：`MISSENSE`（错义）、`SYNONYMOUS`（同义）、`NONSENSE`（无义）、`NONCODING`（非编码）。

同义突变用 `=` 表示（如 `S450=`）。

多个突变在同一蛋白上可以依次验证，切换 `--gene`/`--protein` 值即可。

## seq-diff

比较两条序列，显示差异区域。

**默认锚点对齐路径**（indel 容忍）：用 rolling-hash 找精确匹配锚点 → LIS 串链 → 间隙分类为 Match/Replace/Insert/Delete。正确处理插入/缺失——序列中部一个 indel 不会让后半段逐位置比较全部错移。

```bash
bin/BraidKit seq-diff file-a.fasta [-b file-b.fasta] [options]
```

- `--file-b` / `-b`：第二条序列（省略则自比较）
- `--translate` / `-t`：在蛋白级别比较（先翻译后比对）
- `--min-anchor`：锚点最小长度，默认 16（仅默认路径）。越小越敏感越慢
- `--simple`：回退到**逐位置比较**（不容忍 indel）。仅适合等长序列、只有替换的场景；indel 后全部错位
- `--context` / `-c`：差异区域上下文碱基数，默认 10（**仅 `--simple` 路径**）
- 配合 `--cds` 自动裁剪 UTR 后再翻译

```bash
# 默认:锚点对齐(基因组/病毒变体比较的正确选择)
bin/BraidKit seq-diff sarscov2.fasta -b ratg13.fasta --min-anchor 16

# --simple:等长序列只有替换(patch diff 场景)
bin/BraidKit seq-diff ref.fasta -b sample.fasta --simple
```

默认路径输出 Overall identity（`matched/(matched+mismatched)`，不含 indel，与冠状病毒文献口径一致）、Anchors 数、Indel bases、逐段表格。`--simple` 输出位置匹配率（不含 indel 容忍）。

> **能力边界**：小 indel 嵌在大段相似区可能被吸收，不单独报告为 Insert/Delete——找特定 motif 用 `search`。详见 [`methodology.md`](methodology.md) 经验 #2.8。

## locate

定位氨基酸在 DNA/RNA 序列中的位置。

```bash
bin/BraidKit locate seq.fasta --aa 339 --cds
```

- 自动寻找最长 ORF
- 显示目标氨基酸的密码子坐标、翻译上下文
- 输出密码子 nt 范围和两侧各 5 个密码子作为上下文

## search

在序列中搜索 IUPAC 模式。

```bash
bin/BraidKit search seq.fasta "ATG" [--translate] [--include-reverse] [--cds] [--frame 1]
```

- 支持 IUPAC 模糊碱基：N（任意）、R（A/G）、Y（C/T）等
- `--translate` / `-t`：在翻译后的蛋白中搜索氨基酸模式
- `--include-reverse` / `-r`：同时搜索反向互补链

## ClinVar 临床变异解读

验证完编码状态后，查 ClinVar 的临床致病性、评审状态、关联疾病。是 validate-mutation 的天然补充。

命令语法见 [`data-sources.md`](data-sources.md)（`clinvar-search` / `clinvar-fetch`）——它们是 NCBI E-utilities 检索命令，和数据源命令同类。

```bash
# 查 TP53 R175H 的临床解读
bin/BraidKit clinvar-search "TP53 R175H"
# → Pathogenic / reviewed by expert panel / Li-Fraumeni syndrome
```
