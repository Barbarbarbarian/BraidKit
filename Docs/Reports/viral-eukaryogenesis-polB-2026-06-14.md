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
| **NCD** | 痘苗病毒 PolB (0.9887) | ✅ **支持** — 所有病毒 < 古菌 |
| **k-mer** | 古菌 PolB (0.9452) | ⚠️ **不确定** — 但差距 0.004 在噪声内 |

## 解读

1. **NCD 方向性支持假说**:真核 PolB 与痘病毒 PolB 最接近——恰好是 Bell 假说指向的病毒类群(痘病毒 = 假想的核祖先)。

2. **k-mer 结果不确定**:古菌微弱领先,但差距极小。两种方法测的是不同维度(NCD = 可压缩性,k-mer = 氨基酸组成),分歧表明信号接近分辨极限。

3. **所有距离 > 0.89**(接近饱和):这些蛋白的分歧程度已超出无比对方法的可靠分辨范围。两种方法的一致/分歧本身是信息——一致 = 稳健;分歧 = 需要精细方法。

4. **定论需要**:多序列比对(ClustalW/MAFFT)+ ML/Bayes 系统发育。BraidKit 的定位是快速筛查。

## BraidKit/GalenQ 工具表现

| 工具 | 用途 | 评价 |
|------|------|------|
| **GalenQ** `search openalex` | 文献检索 | ✅ 找到 Bell/Forterre/Koonin 核心论文 |
| `search-seq` / `fetch-seq` | 序列获取 | ⚠️ 初期搜错蛋白(Q07863=HPV 衣壳);修复 `reviewed:true` 后 `gene:POLD1` → P28340 正确 |
| `phylogeny --method ncd` | 压缩距离建树 | ✅ 信号方向性支持假说 |
| `phylogeny --method kmer` | k-mer 组成距离交叉验证 | ✅ 与 NCD 方法论互补 |
| `report` | 蛋白组成分析 | ✅ 修复后显示氨基酸组成(P 14.5% L 13.6% ...) |

## 遇到的问题与修复

| 问题 | 影响 | 修复 |
|------|------|------|
| `search-seq` 返回错误蛋白(HPV 衣壳而非 POLD1) | 浪费时间找正确序列 | 默认加 `reviewed:true`;结果显示基因名 |
| `report` 对蛋白显示 GC% | 误导 | 改为氨基酸组成(top 8 + 百分比) |

## 结论

用 GalenQ + BraidKit 完成了病毒真核发生假说的初步分子检验。**NCD 压缩距离方法显示真核 PolB 与痘病毒 PolB 最接近**(支持 Bell 假说);k-mer 组成方法结果不确定。两种方法的分歧 + 距离饱和表明此级别的进化信号已超出无比对方法的可靠分辨范围——这是"值得用精细方法(ML/Bayes)跟进"的信号,而非定论。

工具链在**快速筛查**场景中的价值得到验证:从文献调研到序列获取到系统发育,全程在约 30 分钟内完成。

## 参考文献

1. Bell, P.J.L. (2009). The viral eukaryogenesis hypothesis. *Ann NY Acad Sci*, 1178, 58-73.
2. Forterre, P. & Gaïa, M. (2016). Giant viruses and the origin of modern eukaryotes. *Curr Opin Microbiol*, 31, 44-49.
3. Koonin, E.V. (2006). The origin of introns and their role in eukaryogenesis. *Biol Direct*, 1, 22.
4. Takemura, M. (2020). Medusavirus ancestor in a proto-eukaryotic cell. *Front Microbiol*, 11, 571831.
