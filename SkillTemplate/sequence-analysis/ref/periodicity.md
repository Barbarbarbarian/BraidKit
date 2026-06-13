# 周期性分析工具

## autocorr

自相关与周期性检测。用于检测密码子周期（3bp）、核小体重复（~147bp）、噬菌体重复等。

```bash
bin/BraidKit autocorr seq.fasta [--max-lag 50] [--encoding raw] [--cds]
```

- `--max-lag` / `-l`：最大滞后值，默认 50
- `--encoding` / `-e`：编码方式：`raw`（原始值）、`gc`（GC bias）
- 输出：仅显示 lag 0 + Z-score ≥ 2 的峰值

## spectral-entropy

频谱熵与 1/f 噪声分析。区分周期性、随机性和结构化序列区域。

```bash
bin/BraidKit spectral-entropy seq.fasta [--encoding gc] [--cds]
```

- `--encoding` / `-e`：`raw`、`gc`、`hydrophobicity`

## wavelet

小波变换多分辨率分析。检测不同尺度下的序列结构（等 GC 区、外显子边界等）。

```bash
bin/BraidKit wavelet seq.fasta [--levels 4] [--wavelet haar] [--encoding gc] [--cds]
```

- `--levels` / `-l`：分解层数，默认 4
- `--wavelet` / `-w`：`haar`、`db4`
- `--encoding` / `-e`：`raw`、`gc`、`hydrophobicity`
