# 病毒真核发生假说的分子检验——DNA 聚合酶 B 无比对系统发育

**日期**: 2026-06-14
**工具**: BraidKit `search-seq` / `fetch-seq` / `phylogeny` / `report`; GalenQ `search`
**数据**: 7 条 Family B DNA polymerase 蛋白序列(UniProt)

---

## 假说

[Philip Bell (2009)](https://nyaspubs.onlinelibrary.wiley.com/doi/10.1111/j.1749-6632.2009.04994.x) 提出:真核细胞核源自一个感染古菌宿主的巨型 DNA 病毒(NCLDV/痘病毒类)的病毒工厂。

**可检验预测**:真核核 DNA 聚合酶 B(PolB)应在系统发育上与病毒 PolB 聚在一起,而非与古菌同类。

## 文献调研(GalenQ)

通过 GalenQ `search openalex "viral eukaryogenesis nucleus origin"` 检索,确认核心文献:

| 论文 | 引用 | 要点 |
|------|------|------|
| Bell 2009, *Ann NY Acad Sci* | 36 | 假说提出:核 = 痘病毒类病毒工厂的后代 |
| Forterre & Gaïa 2016, *Curr Opin Microbiol* | 96 | 巨型病毒与真核起源:病毒工厂/核类比 |
| Koonin 2006, *Biol Direct* | 282 | 内含子入侵触发真核发生(含核形成) |
| Takemura 2020, *Front Microbiol* | — | Medusavirus:编码组蛋白类蛋白的巨型病毒 |

## 数据

7 条 Family B DNA polymerase 蛋白(经 BraidKit `search-seq`/`fetch-seq` 从 UniProt 获取):

| 编号 | 蛋白 | 域 | 长度 |
|------|------|-----|------|
| P28340 | 人 POLD1 (Polδ催化亚基) | **真核** | 1,107 aa |
| P15436 | 酿酒酵母 POL3 (Polδ催化亚基) | **真核** | 1,097 aa |
| Q58295 | *M. jannaschii* PolB1 | **古菌** | 1,634 aa |
| Q5UQR0 | Mimivirus PolB | NCLDV 病毒 | 1,740 aa |
| A0A291ATN4 | Pandoravirus salinus PolB | NCLDV 病毒 | 2,342 aa |
| P06856 | 痘苗病毒 PolB | 痘病毒 | 1,006 aa |
| P04293 | HSV-1 PolB | 疱疹病毒 | 1,235 aa |

## 方法

两种无比对距离的 UPGMA 系统发育交叉验证:
- `phylogeny --method ncd`:NCD 压缩距离(对序列级相似度敏感)
- `phylogeny --method kmer --k 4`:k-mer 组成距离(Jensen-Shannon,对组成偏倚敏感)

## 结果

### NCD 树

```
                              ┌── 人 Polδ
                         ┌────┤
                         │    └── 痘苗病毒 PolB     ← 真核的最近邻居!
                    ┌────┤
                    │    └── HSV-1 PolB
               ┌────┤
               │    └── 古菌 PolB
          ┌────┤
          │    └── Mimivirus PolB
     ─────┤
          └── Pandoravirus PolB
```

真核 PolB 的距离排序(NCD):痘苗病毒(0.9887) < HSV(1.000) < Mimivirus(1.002) < **古菌(1.005)**。所有病毒 PolB 都比古菌更接近真核。

### k-mer 树

```
                    ┌── 人 Polδ
               ┌────┤
               │    └── 酵母 Polδ
          ┌────┤
          │    │    ┌── 古菌 PolB      ← 微弱最近
          │    └────┤
          │         └── Mimivirus PolB
     ─────┤
          │    ┌── Pandoravirus PolB
          └────┤
               └── HSV-1 PolB
```

真核(酵母)的距离排序(k-mer):古菌(0.9452) < Mimivirus(0.9496)——古菌微弱领先,但差距仅 0.004。

### 两种方法的比较

| 方法 | 真核 PolB 最近邻居 | 对假说的判断 |
|------|-------------------|-------------|
| **NCD** | 痘苗病毒 PolB (0.9887) | ≈ **方向性信号** — 所有病毒 < 古菌（饱和区排序，未做统计检验） |
| **k-mer** | 古菌 PolB (0.9452) | ⚠️ **不确定** — 但差距 0.004 在噪声内 |

## 解读

1. **NCD 方向性支持假说**:真核 PolB 与痘病毒 PolB 最接近——恰好是 Bell 假说指向的病毒类群(痘病毒 = 假想的核祖先)。

2. **k-mer 结果不确定**:古菌微弱领先,但差距极小。两种方法测的是不同维度(NCD = 可压缩性,k-mer = 氨基酸组成),分歧表明信号接近分辨极限。

3. **所有距离 > 0.89**(接近饱和):这些蛋白的分歧程度已超出无比对方法的可靠分辨范围。两种方法的一致/分歧本身是信息——一致 = 稳健;分歧 = 需要精细方法。

4. **定论需要**:多序列比对(ClustalW/MAFFT)+ ML/Bayes 系统发育。BraidKit 的定位是快速筛查。

### 氨基酸组成对比（含嗜热混淆对照）

使用 BraidKit `report`（蛋白感知修复后）对 PolB 做氨基酸组成分析。为排除嗜热适应的混淆，除嗜热古菌 *M. jannaschii*（85°C）外，**补充中温古菌 *Haloferax volcanii*（37°C）作对照**。

**关键残基频率对比**:

| 残基 | 真核(人 Polδ) | 古菌(嗜热 85°C) | 古菌(中温 37°C) ★ | 病毒(Mimivirus) | 病毒(痘苗) |
|------|:---:|:---:|:---:|:---:|:---:|
| Ile (I) | 8.2% | **25.0%** | (不在前 8) | 22.4% | 14.4% |
| Glu (E) | 10.0% | **15.4%** | 11.9% | 12.1% | 12.6% |
| Pro (P) | **14.5%** | 9.0% | **15.9%** | 8.3% | 9.1% |
| Gln (Q) | **12.9%** | 5.4% | **10.2%** | 7.6% | 8.1% |

**发现**: 中温古菌 *H. volcanii* 的 PolB 组成**与嗜热古菌完全不同**——没有极端 Ile 富集，反而是高 Pro(15.9%)/高 Gln(10.2%)，**与真核 PolB 极为相似**。这证实：

1. 嗜热古菌的极端 Ile/Glu **确实是热适应，不是古菌谱系特征**。
2. 控制了嗜热混淆后，中温古菌 PolB 的组成**比病毒 PolB 更接近真核**——Pro/Gln 模式高度匹配，而病毒有较高的 Ile。

**对假说的影响**: 最初观察到的"真核组成在病毒范围内、远离古菌"是**嗜热混淆造成的假象**。中温古菌对照排除了这条证据线——组成分析**不构成支持病毒真核发生假说的独立证据**。这是一个有价值的阴性结果：它排除了一个看似支持但实则混淆的观察。

三条线中一条(NCD)方向性支持假说；组成中性（嗜热混淆排除后不构成独立支持）；第三条(k-mer)不确定但也不反驳。

> **修正 (2026-06-14)**: 补充中温古菌 *H. volcanii* (37°C) PolB 对照后，组成证据线从"支持"变为"中性"——中温古菌 PolB 组成与真核高度相似，最初观察到的"远离古菌"是嗜热适应的混淆。更新后的证据评估：NCD 支持；k-mer 不确定；组成 **中性（嗜热混淆排除后不构成独立支持）**。

## BraidKit/GalenQ 工具表现

| 工具 | 用途 | 评价 |
|------|------|------|
| **GalenQ** `search openalex` | 文献检索 | ✅ 找到 Bell/Forterre/Koonin 核心论文 |
| `search-seq` / `fetch-seq` | 序列获取 | ⚠️ 初期搜错蛋白(Q07863=HPV 衣壳);修复 `reviewed:true` 后 `gene:POLD1` → P28340 正确 |
| `phylogeny --method ncd` | 压缩距离建树 | ≈ 方向性信号（饱和区，未做统计检验） |
| `report`(蛋白感知修复后) | 氨基酸组成对比 | ⚠️ 初判"真核组成在病毒范围内"，后经中温古菌对照修正为中性（嗜热混淆） |
| `phylogeny --method kmer` | k-mer 组成距离交叉验证 | ✅ 与 NCD 方法论互补 |
| `report` | 蛋白组成分析 | ✅ 修复后显示氨基酸组成(P 14.5% L 13.6% ...) |

## 遇到的问题与修复

| 问题 | 影响 | 修复 |
|------|------|------|
| `search-seq` 返回错误蛋白(HPV 衣壳而非 POLD1) | 浪费时间找正确序列 | 默认加 `reviewed:true`;结果显示基因名 |
| `report` 对蛋白显示 GC% | 误导 | 改为氨基酸组成(top 8 + 百分比) |

## 结论

用 GalenQ + BraidKit 完成了病毒真核发生假说的初步分子检验。

**证据汇总**:
- NCD 压缩距离:真核 PolB 与痘病毒最近(**方向性信号**——饱和区排序,未做统计检验)
- k-mer 组成距离:真核 PolB 的最近邻居为古菌,但差距仅 0.004(在噪声内)——**不确定**,不构成支持也不反驳
- 氨基酸组成:补充中温古菌对照后**排除嗜热混淆**,组成证据从"支持"修正为**中性**
- BPE 分词:确认组成差异,**无独立新信号**(与组成分析同源)

**这是"值得用精细方法跟进"的信号,而非定论。**

### 工具分辨极限评估

本轮研究过程中使用了 BraidKit 的全部相关工具(NCD/k-mer/组成/BPE/search),逐步揭示了无比对方法在跨域深层进化问题上的**分辨极限**:

| 层面 | 发现 | 原因 |
|------|------|------|
| 距离饱和 | 所有成对距离 > 0.89,内部枝极短 | 这些蛋白分化已超过 ~20 亿年 |
| 组成主导 | k-mer、BPE、PMI 的信号都被全局氨基酸组成差异驱动 | 嗜热古菌的极端 Ile/Glu 富集压倒其他信号 |
| 嗜热混淆 | 最初看似"支持"的组成证据,补中温古菌对照后翻转 | 组成差异源于环境适应,非谱系信号 |
| 拓扑分歧 | NCD 和 k-mer 给出不同拓扑 | 两种方法测的不同维度,在高分化序列上给出不同答案 |

**根本限制**:BraidKit 刻意采用无比对(alignment-free)方法——这是"一切皆序列"跨域哲学的核心(同一套算法适用于 DNA 和二进制)。但对于**跨域深层进化**这类问题,基于序列位点对齐的 ML/Bayes 系统发育有统计功效优势:它能区分"组成差异源于共同祖先"和"组成差异源于环境适应",而无比对方法做不到。

**定论需要**:
1. **多序列比对**(MAFFT/MUSCLE)——对齐催化域保守位点
2. **最大似然系统发育**(IQ-TREE/RAxML)——基于替换模型
3. **更多序列**——细菌外群、更多 NCLDV 家族、第二个中温古菌

这些超出了 BraidKit 的定位(快速无比对筛查)。

### 工具链价值

尽管分辨有限,工具链在**快速筛查**场景中的价值得到验证:从文献调研(GalenQ)到序列获取(fetch-seq)到系统发育(phylogeny)到组成/分词对比(report/bpe),全程在约 30 分钟内完成,产出了一个**方向性信号**(NCD → 痘病毒最近)和多个**有价值的阴性结果**(排除嗜热混淆、确认 BPE 不提供独立信号)。这正是筛查工具的定位——识别值得深挖的模式。

## 参考文献

1. Bell, P.J.L. (2009). The viral eukaryogenesis hypothesis. *Ann NY Acad Sci*, 1178, 58-73.
2. Forterre, P. & Gaïa, M. (2016). Giant viruses and the origin of modern eukaryotes. *Curr Opin Microbiol*, 31, 44-49.
3. Koonin, E.V. (2006). The origin of introns and their role in eukaryogenesis. *Biol Direct*, 1, 22.
4. Takemura, M. (2020). Medusavirus ancestor in a proto-eukaryotic cell. *Front Microbiol*, 11, 571831.
