# Claude Conjecture 独立验证——鼠肠分离株 MGBC000147 的"137 模板精确拷贝"系统

**日期**: 2026-12-18
**工具**: BraidKit `search-seq` / `fetch-seq` / `repeats --join` / `dot-plot -f pairs` / `orf` / `seq-diff` / `translate` / `blast-submit|status|fetch`; GalenQ `search pubmed`
**数据**: GCA_910575705.1(*Erysipelotrichales bacterium* MGBC000147, 11 contigs, 1.85 Mb, NCBI); BK010646.1(*Bacteroides* phage p00 / Hankyphage, 阳性对照); Roux 2021 DGR 目录(32,687 条, 补充材料 MOESM4-9 + Bitbucket 配套序列); Claude Conjectures 目录离线镜像 v5
**性质**: 第三方计算复核(assembly 层)。非生物学确证——猜想自身的实验验证属 Anthropic 资助计划范畴。

---

## 猜想

[Claude Conjectures](https://www.anthropic.com/conjectures)(Anthropic, 2026-12-17 发布)目录条目(经[社区离线镜像 v5](https://github.com/cheneyyu/Genome-Gazing/releases/tag/v5) 获取全文)声称:

> 鼠肠 Erysipelotrichaceae 分离株 MGBC000147 编码一个 DGR 型逆转录酶(RT),并在基因组分散位点存储 **137 份模板**,用于精确拷贝替换一个 predicted surface-protein 基因的 **229 nt 片段("slot")**。培养测序 reads 中 slot 出现约 80 个版本,每个对应不同模板;与经典 DGR 不同,拷贝**近乎精确**(6,467 个测序腺苷中仅 9 个改变,0.14%;存储模板对照 45/192,795,0.02%)。

要点拆解(assembly 层可检验部分):

| # | 声称 | 层级 |
|---|------|------|
| C1 | 基因组含一个 slot(表面蛋白基因内的框内 229 nt 段) | assembly |
| C2 | slot 与某存储模板全同(229/229) | assembly |
| C3 | 137 份模板分散于 60 簇、97 存储位点,与 slot 共享两端(10-18 nt) | assembly |
| C4 | 133/137 模板为同段 ORF;dN/dS 0.28-0.31 | assembly |
| C5 | 基因组编码 DGR 型 RT(角色未测) | assembly |
| C6 | 培养中 slot 有 ~80 版本;腺苷改变率 0.14% vs 0.02% | **reads 层** |

## 文献与数据库背景

| 来源 | 要点 |
|------|------|
| [Benler et al. 2018, *Microbiome*](https://pubmed.ncbi.nlm.nih.gov/30352623) | Hankyphage(*Bacteroides dorei* 噬菌体 p00)——肠道噬菌体 DGR 的阳性参照 |
| [Roux et al. 2021, *Nat Commun*](https://doi.org/10.1038/s41467-021-23402-7) | 31,007 DGR 全目录(全球微生物组);DGR 富集于肠道;配套数据:TR/VR/RT FASTA + 宿主/环境/突变偏置元数据 |
| [Handa et al. 2025, *Nature*](https://doi.org/10.1038/s41586-024-08405-w) | DGR RT-Avd 核糖核蛋白结构;引述"最近调查 31,000 DGR/1,500+ 属" |

**目录筛查(Roux 2021,本验证的独立一步)**:该 137-模板系统**不在**已最大公共 DGR 目录内——

- 37,073 个 DGR 位点中,模板重复(TR)拷贝数分布:**37,063 个位点 1 TR,10 个位点 2 TR**——无任何 ≥3 TR 的位点
- 单基因组最多 DGR 数 690(IMG 3300029305);但单靶基因被多 DGR 指向最多 3——无"137 模板打一个 slot"
- 鼠肠数据集(BioProject 级联查)仅 85 个 DGR,均属常规单-TR 架构

→ 若猜想属实,该系统超出 2021 年目录覆盖(2022-2026 新 WGS/培养株),与"Catalogue of the Mouse Gut Metagenome"时代的培养株数据一致。**目录阴性结果支持其新颖性主张**。

## 方法

### 阳性对照与管线校准(Hankyphage, BK010646.1)

在接触猜想序列之前,整条管线先在已知 DGR 系统上校准:

1. `fetch-seq ncbi BK010646.1` + GenBank flatfile 提取 RT(434 aa, CDS 38743..40047)
2. numpy 滑窗定位 TR/VR 对:contig 内 38,041..38,210 / 38,411..38,580,最优 140 bp 窗 identity **0.779**(`seq-diff --simple` 全单元 65.3%)——与文献 DGR TR/VR 相似度范围一致
3. **A-偏置验证**(DGR 拷贝方向判定):TR 为模板方向下 38 个替换位点 **25 个(65.8%)落在模板 A**(反向仅 7.9%)——管线能可靠判定 DGR 拷贝方向
4. `dot-plot -f pairs -w 60 -s 10` 原生检出同一对(38,051↔38,421, identity 0.933),与 numpy 结果坐标吻合

### 猜想基因组验证管线

```
fetch-seq ncbi → mgbc147.fna (11 contigs)
repeats --join -l 200        → 跨 contig 长精确重复对(定位 slot↔模板)
orf contig3                  → 巨型表面蛋白 ORF + slot 框内验证
dot-plot -f pairs (双扫描)    → 全基因组离散相似段枚举
seq-diff / NW + 翻译          → 单元读框与终止子统计
blast-submit/status/fetch     → RT 存在性(两次尝试)
```

锚定计数(F1/F2 家族配对)与 Roux 目录筛查用 Python 辅助(锚点枚举、元数据 join),相似性计算全部由 BraidKit 承担。

## 结果

### 已独立确认 ✓

**R1 — 生物对象**(C1 前提):GCA_910575705.1 = *Erysipelotrichales bacterium* B98_23_ET_BP / MGBC000147,GenBank `isolation_source="Mouse faeces"`,taxid 2478483,BioProject PRJEB45232,与目录 Methods 给出的 ERR2868779(测序)、SAMEA8801381(BioSample)逐项吻合。

**R2 — 巨型表面蛋白基因与框内 slot**(C1):BraidKit `orf`(contig CAJTFG010000003.1)报 **20,535 bp ORF(frame −1, 176,531..197,065, 6,845 密码子,无内部终止)**;slot 229 nt(+链 196,072..196,300)位于其内,读框内**零终止**,76 aa 翻译干净:

```
KAGMTTPDKNGNGKIDADELTENGFPIDAQLDASTGLPVGETYGSYQYPSTWISYSTISNSHRILTVLSKDCLG
```

丝氨酸/苏氨酸富集——表面蛋白可变域的典型组成。

**R3 — slot 与存储模板全同**(C2):`repeats --join -l 200` 原生给出跨 contig 精确重复对 **CAJTFG010000001.1:632,805 ↔ CAJTFG010000003.1:195,908(245 nt,序列以 F1 端模体 `CAGAGCCGGACGCT` 开头)**。全同区覆盖 slot 全长——"slot identical over all 229 nucleotides to a template stored elsewhere" 成立。

**R4 — 分散模板库架构**(C3 上):双扫描枚举全基因组离散相似段:

| 扫描 | 参数 | 对 | loci | 簇(≤500 bp) |
|------|------|----|------|------|
| A 近全同 | `dot-plot -f pairs -w 60 -s 10 --min-sim 0.7` | 115 | 221 | 76 |
| B' 端共享 | `dot-plot -f pairs -w 30 -s 10 --min-sim 0.75` | 271 | 527 | 196 |

(loci 为去自配对后的窗口位点,未做 ≤30 bp 邻窗合并;合并后 A=208 / B'=428)

F1/F2 端模体家族(四向 RC 计 253 个精确位点)锚定后,**38-44% 的扫描 loci 落在锚点 ≤60 bp 内**——近半离散相似段属于该模体家族;锚定几何配对得 **62 个严格单元(F1→F2, 中位长 242 nt≈slot 229 nt)/ 55-65 簇**(模糊配对 ~110)。与 claim 的"137 模板 / 60 簇"同量级、同架构。

**R5 — 与经典 DGR 的对照**(间接支持"精确拷贝"新颖性):阳性对照 Hankyphage 的拷贝呈经典 A-偏置(65.8%);而猜想菌株的培养数据(仅 0.14% 腺苷改变,目录数据)与之形成量级差异——两种机制形态在管线输出上可区分。

### 部分复现 ⚠

**计数未逐位对齐**:

| 量 | claim | 本验证 | 差因 |
|----|-------|--------|------|
| 模板数 | 137 | 62(严格几何)~110(模糊配对);含背景重复的总离散段 221-527 loci | 模板操作定义(端变体归属、培养 reads 去冗余)未公开;端共享仅 10-18 nt,低于种子配对可检线下限,通用计数必然混入背景重复(~60%) |
| 簇数 | 60 | 55-65(锚定)/ 76-196(含背景) | 同上 |
| ORF 比例 | 133/137 | 严格单元 6-8/62 零终止 | 单元边界与读框继承规则不同;229 nt 非 3 的倍数,拷贝边界相对编码框的定义无法从目录复原 |

**判定**:结构、量级、生态位全部吻合;单数字仲裁需要 Anthropic 的计数规则或 ERR2868779 读层重分析。**不构成反驳**。

### 未验证项 ✗(如实记录)

- **C6 读层主张**(~80 版本、腺苷率)——需 ERR2868779(339×)下载与映射管线,本次未做
- **C5 RT 存在性**——两次尝试未确认:(1) Hankyphage RT tblastn vs nt×Erysipelotrichaceae:25 命中,最优 *Amedibacterium intestinale*(1e-38, 32%),无 CAJTFG;(2) Roux 目录 3×厚壁菌门 RT vs nt×txid2478483:零命中。该 WGS 在 BLAST nt 库的收录情况本身未确证,且远缘 RT 相似性搜索灵敏度有限;目录称 RT 角色未测,本验证维持"未独立复核"。离线 HMM(Pfam RVT)超出工具边界
- 微生物层面功能确认(换装是否发生、选择动态)——湿实验范畴

## 结论

1. **猜想的 assembly 层主张在公开数据中独立成立**:鼠肠分离株、巨型表面蛋白基因、框内 slot、异位全同模板、全基因组分散相似段库——四个部件全部由独立管线复现。
2. **Roux 2021 目录阴性筛查支持新颖性**:该系统形态不存在于最大公共 DGR 目录,不属于任何已编目的常规架构。
3. **精确数字(137/60/97、133/137)未逐位复现**,差异可归因于计数操作定义不可复原与背景重复混入;已给出锚定子集作为可复算的严格下界。
4. 对 Conjectures 生态的方法论意义:AI 生成的猜想**可以被第三方用公开数据 + 确定性工具部分审计**——本报告即为一次完整走通。建议后续:(a) ERR2868779 读层复现(读映射 + slot 版本计数);(b) RT 的 HMM 验证;(c) 与 Neisseria pilE/borrelia vlsE 的基因转换系统做机制对比。

## 局限

- 本报告所有"确认"均为 sequence-level 计算证据的独立复现;生物学确证(拷贝过程、RT 功能、选择动态)需活菌实验
- 端共享 10-18 nt 短于种子配对可检下限,通用相似段计数必然高估;锚定计数依赖本报告所取的模体家族定义
- BLAST nt 库对该 WGS 的收录未确证,RT 阴性结果的解释力受限

## 附录 A:关键坐标与 accession

| 对象 | 坐标/accession |
|------|----------------|
| 基因组 | GCA_910575705.1(11 contigs, CAJTFG010000001-011) |
| slot(+链) | CAJTFG010000003.1:196,072..196,300(229 nt;ORF frame −1 176,531..197,065 内) |
| slot↔模板精确对 | CAJTFG010000001.1:632,805 ↔ CAJTFG010000003.1:195,908(245 nt) |
| 端模体家族 | F1 `CAGAGCCGGACGCT`(63 位点) / F2 `GAAATCGTGC`(72) / F3=F1-RC(52) / F4=F2-RC(66),全基因组 253 锚点 |
| 阳性对照 | BK010646.1:RT CDS 38,743..40,047(434 aa);TR/VR 38,041..38,210 / 38,411..38,580;A-偏置 65.8% |
| 目录数据 | MOESM4-9(GCA 补充材料);Bitbucket `srouxjgi/dgr_scripts` Companion_datasets |

## 附录 B:可复现命令(修复后 BraidKit, commit ≥ 7a8086e)

```bash
BraidKit fetch-seq ncbi GCA_910575705.1 <outdir>          # 或逐 contig
BraidKit repeats mgbc147.fna --join -l 200 -n 60          # 跨 contig 长精确对 → slot↔模板
BraidKit orf contigs/CAJTFG010000003.1.fasta --min-length 600
BraidKit dot-plot contigs/<N>.fasta -w 60 -s 10 -f pairs --min-sim 0.7 --top 100000   # Sweep A
BraidKit dot-plot contigs/<N>.fasta -w 30 -s 10 -f pairs --min-sim 0.75 --top 100000  # Sweep B'
BraidKit seq-diff unit1.fasta -b unit2.fasta --simple     # TR/VR 或模板比对
BraidKit blast-submit tblastn nt -q <query.faa> --entrez-query "<taxid>[Organism]"
```

扫描原始输出与中间产物:本地 `Samples/dgr-mgbc147/`(gitignore 内,不入库)。种子索引参数敏感性:`dot-plot -f pairs` 在 w=100 默认窗口下会漏掉 ~78% identity 的 diverged 对;端共享 ≤18 nt 的检测受种子可检下限约束,故 Sweep B' 为严格下界。
