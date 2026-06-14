# 突变编码状态验证报告

**报告日期**: 2026-06-14（重跑验证，对齐 OrfFinder 重写 + 全部修复后的代码）
**工具版本**: BraidKit main @ `aca6fa1`（139 测试全绿）
**分析工具**: BraidKit `validate-mutation`

## 背景

**论文**: "To be or not to be a protein coding mutation, that's the question!"
**PMID**: 41278537
**期刊**: NAR Genomics and Bioinformatics (2025)

### 论文核心论点

大量已知的基因突变——多年来被认为属于蛋白编码区的错义或同义突变——最近被发现实际上位于非编码区。错误的根本原因在于：**变异被注释到了经典参考转录本，而实际表达的是替代转录本。**

### BraidKit 的解决方案: `validate-mutation`

不需要 RNA-seq 数据，只需快速验证一个突变在不同"转录本假设"下的编码状态：

```
输入:  基因组FASTA + 突变位置 + 参考/替代碱基 + 可选区域范围

流程:
  1. 在给定区域内检测最长 ORF（OrfFinder，双链扫描）
  2. 判断突变是否落在该 ORF 内
  3. 如果在: 翻译原密码子和突变密码子 → 分类

输出:  NONCODING / SYNONYMOUS / MISSENSE / NONSENSE
```

核心价值：**用户主动切换区域参数（`--start`/`--end`），观察同一突变在不同区域假设下的注释变化**。

## 实测结果（2026-06-14 重跑）

### 测试1: TP53 R175H —— 已知错义突变

```
命令:
  validate-mutation NM_000546.6.fasta --pos 666 --ref G --alt A --cds --start 143

结果:
  CDS: frame +1, nt 143-1324 (1182bp, 393aa)
  Codon #175 (nt 665-667)  CGC→CAC  R(Arg)→H(His)  MISSENSE ✅
```

TP53 的 R175H 是最经典的错义突变之一，发生在 DNA 结合域。工具正确分类。

### 测试2: TP53 5' UTR 突变 —— 非编码区

```
命令:
  validate-mutation NM_000546.6.fasta --pos 100 --ref C --alt T --cds

结果:
  CDS: frame +2, nt 143-1324 (1182bp, 393aa)
  Status: NONCODING — outside CDS (143-1324) ✅
```

位置 100 在 5'UTR（CDS 从 nt 143 开始），正确标注为 NONCODING。
注：若指定 `--start 143`，位置 100 会在分析区域之外，工具正确报 `ERROR — position out of range`（改进后的范围校验）。

### 测试3: SARS-CoV-2 D614G —— 转录本依赖性的演示

```
命令 A (全基因组范围):
  validate-mutation NC_045512.2.fasta --pos 23403 --ref A --alt G --cds

  结果: CDS: frame +2, nt 266-13483 (13218bp, 4405aa)
        NONCODING — outside CDS ✅
  （相对于 ORF1a 转录本，D614G 的位置在 Spike 蛋白，确实不在 ORF1a 内）

命令 B (指定 S 蛋白范围):
  validate-mutation NC_045512.2.fasta --pos 23403 --ref A --alt G --cds \
    --start 21563 --end 25384

  结果: CDS: frame +1, nt 21563-25384 (3822bp, 1273aa)
        Original: GAT → D (Asp)
        Mutated:  GGT → G (Gly)
        MISSENSE ✅
  （GAT→GGT, Asp→Gly, 正确识别）
```

这正是论文讨论的核心问题：**同一个突变，用不同的转录本注释，得到完全不同的分类。**

### 测试4: 同义突变 —— 精确保守

```
命令:
  validate-mutation NM_000546.6.fasta --pos 667 --ref C --alt T --cds --start 143

结果:
  CDS: frame +1, nt 143-1324 (1182bp, 393aa)
  Codon #175 (nt 665-667)  CGC→CGT  R(Arg)→R(Arg)  SYNONYMOUS ✅
```

位置 667 是密码子 175 (nt 665-667) 的第 3 个碱基。CGC→CGT 都是精氨酸密码子（第三位简并），正确识别为同义突变。

## 与论文方法的比较

| | 论文方法 | BraidKit `validate-mutation` |
|---|---|---|
| 需要的数据 | DNA-seq + RNA-seq | 仅基因组/转录本 FASTA |
| 判断依据 | 实际表达的转录本 | 最长 ORF + 用户指定的区域 |
| 优势 | 真实的生物学证据 | 快速、无额外实验成本 |
| 局限 | 需要肿瘤组织 RNA-seq | 不能自动选择正确转录本 |
| 适用场景 | 深入研究 | 初步筛查、质控、交叉验证 |

## 代码改进后的变化

本次重跑使用 OrfFinder 重写后的代码。与原报告（2026-06-13）对比：

| 项目 | 原报告 | 本次重跑 | 变化原因 |
|------|--------|---------|---------|
| CDS 末端坐标 | nt ...-1323 | nt ...-**1324** | M4 修正：CDS 末端 off-by-one |
| CDS aa 计数 | 未显示（隐含含终止子） | **393aa**（不含终止子） | P1.3 修正：终止密码子不再计残基 |
| D614G 标注 | Asp→**Glu**(GAT→GAG) | Asp→**Gly**(GAT→GGT) | 标注修正：D614G 的 G 是 Gly |
| 测试4 密码子 | #176 (nt 668-670) | **#175** (nt 665-667) | 原报告记录有误：pos 667 实为密码子 175 第 3 位 |
| 测试2 --start 143 | NONCODING | **ERROR** (范围外) | 改进：pos < start 时报 ERROR 而非 NONCODING |

所有分类结果（MISSENSE / SYNONYMOUS / NONCODING）**与原报告一致**，确认代码重构未改变功能。

## 工具限制

1. **只检测最长 ORF** — 自动模式只取最长 CDS，会错过可变剪接的编码区
2. **只支持 SNV** — 暂不支持 indel 的移码检测
3. **单碱基输入** — 不支持 VCF 或多突变批量输入

## 下一步改进方向

**P0**: VCF 批量输入（支持 ClinVar/TCGA 的 VCF 直接导入）
**P1**: Indel 检测（区分 frameshift、in-frame 插入/缺失）
**P2**: 参考转录本数据库查询（根据突变位置自动获取 RefSeq/Ensembl 中的所有已知转录本）

## 结论

`validate-mutation` 在 OrfFinder 重写 + 多项修正后，**4 个验证用例全部通过**，分类结果与原报告一致。代码修正改善了坐标精度（CDS 末端 +1）、残基计数（不含终止子）、和输入校验（范围检查），但未改变任何分类结论。
