# 组成分析工具

## kmer

k-mer 频率统计、熵、Zipf 幂律分析。

```bash
bin/BraidKit kmer seq.fasta [--max-n 6] [--translate] [--cds]
```

## gc-profile

GC 含量滑动窗口剖面。

```bash
bin/BraidKit gc-profile seq.fasta [--window 200] [--step 100] [--cds]
```

- 窗口和步长默认自动缩放（根据序列长度）

## complement

生成互补链或反向互补链。

```bash
bin/BraidKit complement seq.fasta [--reverse true] [--cds]
```

- `--reverse false`：仅互补（不反向）
- `--reverse true`：反向互补（默认）

## fingerprint

MD5/SHA256 哈希指纹，用于去重和快速比对。

```bash
bin/BraidKit fingerprint seq.fasta [--cds]
```
