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

比较两条序列，显示差异区域及上下文。

```bash
bin/BraidKit seq-diff file-a.fasta [-b file-b.fasta] [--context 10] [--cds] [--translate]
```

- `--file-b` / `-b`：第二条序列（省略则自比较）
- `--context` / `-c`：差异区域上下文碱基数，默认 10
- `--translate` / `-t`：在蛋白级别比较（先翻译后比对）
- 配合 `--cds` 自动裁剪 UTR 后再翻译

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
