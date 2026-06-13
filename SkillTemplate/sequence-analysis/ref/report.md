# 综合分析

## report

一键生成序列综合分析报告。

```bash
bin/BraidKit report seq.fasta [--cds]
```

输出（8 行/序列）：

1. **类型 + 长度** — DNA/RNA/Protein + 碱基数
2. **组成** — A/T/G/C/N 计数 + GC%
3. **GC 剖面** — 滑动窗口 min/avg/max + 标准差
4. **指纹** — MD5 + SHA256 哈希
5. **熵** — Shannon 熵 + 条件熵曲线 H(1)~H(4|3)
6. **密码子使用** — top 5 氨基酸的偏好密码子
7. **ORF** — 最长 ORF（frame + 长度 + 起始5肽）
8. **多序列聚合统计** — 总记录数、总长度、DNA/RNA/Protein 分布
