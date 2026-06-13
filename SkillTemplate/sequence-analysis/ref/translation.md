# 翻译工具

## translate

将 DNA/RNA 翻译为蛋白质。

```bash
bin/BraidKit translate seq.fasta [--frame 1] [--all-frames] [--cds]
```

- 默认 frame 1（1-based），可选 1/2/3
- `--all-frames` / `-a`：输出全部 6 个阅读框（3 正链 + 3 反链）
- 输出格式：每行一个密码子 + 对应的氨基酸

## orf

六框开放阅读框扫描。

```bash
bin/BraidKit orf seq.fasta [--min-length 100] [--cds]
```

- `--min-length` / `-l`：最小 ORF 长度（bp），默认 100
- 输出：所有 ≥ min-length 的 ORF，按长度排序

## codon-usage

密码子使用频率表与 RSCU 偏倚分析。

```bash
bin/BraidKit codon-usage seq.fasta [--frame 1] [--cds]
```

- 输出每氨基酸的密码子偏好、频率百分比、RSCU 值
- RSCU > 1 = 偏好，< 1 = 避免
