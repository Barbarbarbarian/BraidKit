# 系统发育工具

## ncd

归一化压缩距离矩阵（Normalized Compression Distance）。

```bash
bin/BraidKit ncd seq1.fasta seq2.fasta [seq3.fasta ...]
```

- 至少需要 2 条序列
- 使用 Brotli 压缩（替代原有 gzip），对 30kb 基因组分辨率从 ~1.0 提升至 0.69-0.99
- 输出：对称距离矩阵
- 0.0 = 完全相同，~0.7 = 近缘，~0.99 = 远缘

## phylogeny

基于 NCD 距离矩阵构建 UPGMA 系统发育树。

```bash
bin/BraidKit phylogeny seq1.fasta seq2.fasta seq3.fasta [seq4.fasta ...]
```

- 至少需要 3 条序列
- 输出 Newick 格式树 + 距离矩阵 + 排序后的成对距离
- 适用于快速探索性分析，不需序列比对

### 限制

NCD 对 > 30kb 的基因组分辨率有限。对于精确的系统发育分析，请使用基于比对的方法（如最大似然法、贝叶斯推断）。
