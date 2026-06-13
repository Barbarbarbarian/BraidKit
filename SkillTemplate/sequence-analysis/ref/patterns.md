# 模式发现工具

## pmi

逐点互信息分析。检测碱基/氨基酸之间的位置关联。

```bash
bin/BraidKit pmi seq.fasta [--window 10] [--mode single] [--top 20] [--cds]
```

- `--mode` / `-m`：`single`（单尺度）、`multi`（多尺度 DNA）、`bpe`（BPE 分词后 PMI）
- `--window` / `-w`：窗口大小，默认 10
- `--top` / `-n`：显示前 N 对，默认 20
- `--bpe-vocab` / `-v`：BPE 词汇量（`--mode bpe` 时使用）

## bpe

BPE 分词基序发现。通过迭代合并高频碱基/氨基酸对发现保守基序。

```bash
bin/BraidKit bpe seq.fasta [--vocab-size 64] [--top 20] [--cds]
```

- `--vocab-size` / `-v`：目标词汇量，默认 64
- `--top` / `-n`：显示前 N 个 token，默认 20

## lz

LZ 字典分析。发现序列重复元素词汇。

```bash
bin/BraidKit lz seq.fasta [--mode lz78] [--top 20] [--cds]
```

- `--mode` / `-m`：`lz78`（短语字典）、`lz77`（回溯匹配）

## repeats

串联重复检测（微卫星、小卫星等）。

```bash
bin/BraidKit repeats seq.fasta [--min-length 10] [--top 20] [--cds]
```

- `--min-length` / `-l`：最小重复长度，默认 10
- `--top` / `-n`：显示前 N 个结果，默认 20

## run-length

游程长度分析（同聚物检测）。

```bash
bin/BraidKit run-length seq.fasta [--cds]
```

- 输出：总 runs、平均长度、最大长度、前 30 条最长 runs
