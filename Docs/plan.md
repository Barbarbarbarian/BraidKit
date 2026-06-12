# BraidKit 开发计划

## 项目定位

遗传物质序列（DNA / RNA / 蛋白质）分析工具包，提供 MCP Server 和 CLI 双接口。

复用 BinToolkit 的 Sequentia 库（通过符号链接），保持两项目算法代码一致。

## 架构

```
BraidKit.Core（业务逻辑，引用 Sequentia）
    ├── BraidKit.MCP（MCP Server，薄包装层）
    ├── BraidKit.CLI（命令行，薄包装层）
    └── BraidKit.Tests（单元测试）
```

新增工具的工作流：
1. 在 BraidKit.Core/src/ 下实现逻辑
2. 在 BraidKit.MCP/src/Tools/ 下添加 MCP 包装
3. 在 BraidKit.CLI/src/Commands/ 下添加 CLI 子命令
4. 在 BraidKit.Tests/ 下添加测试

## 数据输入层

BinToolkit 从二进制文件读取 `byte[]`，BraidKit 需要处理序列文本。设计统一的序列输入层：

### 支持格式

- **纯文本**：单行或多行序列字符串
- **FASTA**（.fa / .fasta / .fna / .faa）：`>header` + 序列行，支持多条记录
- **FASTQ**（.fq / .fastq）：4 行一组（header / 序列 / + / 质量），支持多条记录
  - 解析质量行（Phred+33 / Phred+64 自动检测）
  - 可选质量过滤：按最低质量阈值丢弃碱基或整条 read

### 序列类型与验证

- **类型**：DNA（A/T/C/G）、RNA（A/U/C/G）、Protein（20 种氨基酸）
- **自动检测**：根据字符集推断类型（如出现 U 则为 RNA，出现多种非 ATCG 字母则为 Protein）
- **验证**：根据类型检查合法字符，可选 IUPAC 模糊碱基支持
- **编码**：内部统一用 `char[]` 或 `ReadOnlySpan<char>`，与 Sequentia 的泛型 `T` 对接

### 内部表示

文件读取后，序列以 **byte 枚举** 而非字符串存储。每个符号占 1 字节，比 char（2 字节）紧凑一倍，且直接对接 Sequentia 已有的 `byte` 特化路径（SIMD 加速等）。

**DNA 编码（`Nucleotide : byte`）**：

```
A=0, T=1, C=2, G=3, N=4, R=5, Y=6, S=7, W=8, K=9, M=10, B=11, D=12, H=13, V=14, Gap=15
```

**Protein 编码（`AminoAcid : byte`）**：

```
A=0, R=1, N=2, D=3, C=4, Q=5, E=6, G=7, H=8, I=9, L=10, K=11, M=12,
F=13, P=14, S=15, T=16, W=17, Y=18, V=19, Stop=20, Gap=21, Unknown=22
```

**为什么不用更激进的压缩**：

| 方案 | 每符号 | 30 亿碱基 | 不采用的理由 |
|------|--------|----------|-------------|
| 2-bit packed | 0.25 字节 | ~750 MB | 只能表示 ATCG，丢失全部 IUPAC 模糊码 |
| 4-bit packed | 0.5 字节 | ~1.5 GB | 非对齐访问，索引和解包开销抵消收益 |
| byte 枚举 | 1 字节 | ~3 GB | 最佳平衡点 ✓ |

**查找表**：为 byte 枚举提供 O(1) 无分支的查找表，覆盖显示（→ char）、反向互补、翻译等操作。

**对分析结果的影响**：

绝大多数分析工具只使用符号的相等性（是否相同），byte 枚举与 char 编码结果完全一致。不受影响的工具包括：

- 熵、k-mer、PMI、BPE、LZ、NCD、系统发育、游程长度、重合指数
- 后缀数组、LCP、编辑距离、序列差异、重复检测

少数工具将符号视为数值（FFT、小波、排列熵、Delta），byte 枚举和 char 的 ASCII 值都不具备生物学意义。这类工具需要通过**属性编码层**映射到有意义的数值：

```
SequenceRecord.ToNumeric(encoding) → double[]

编码类型：
  GCBias:       G/C → 1, A/T → 0              （GC 含量剖面）
  Complement:   A↔T=1, C↔G=-1, 其他=0          （二级结构信号）
  MolecularWeight: 按氨基酸分子量映射           （蛋白质分析）
  Hydrophobicity:  按疏水性标度映射             （蛋白质折叠）
```

### 核心类

- `SequenceRecord`：单条序列记录（header + 序列 + 质量分数 + 类型 + 阅读框）
- `SequenceReader`：统一读取入口，自动识别格式，返回 `IEnumerable<SequenceRecord>`
- `SequenceValidator`：类型推断与字符验证

### 非标碱基处理

序列文件中可能出现的非标字符分三类：

| 类别 | 字符 | 来源 |
|------|------|------|
| **IUPAC 模糊码** | N/R/Y/S/W/K/M/B/D/H/V | 测序不确定性、多态性位点 |
| **小写字母** | a/t/c/g/n... | RepeatMasker 等工具标记重复区域 |
| **间隔符** | `-` `.` | 多序列比对中的 gap |

不同分析工具对模糊碱基的处理策略不同：

| 策略 | 适用工具 | 行为 |
|------|---------|------|
| **strict** | orf, translate, codon-usage | 遇到非标碱基报错或停止，避免产生无意义结果 |
| **skip** | k-mer, entropy, autocorr | 跳过含 N 的位置，只统计确定碱基 |
| **expand** | search | R 展开为 [A,G]，支持 IUPAC 模糊匹配 |
| **placeholder** | repeats, ncd, phylogeny | N 视为第 5/21 个符号参与统计，不做特殊处理 |
| **filter** | 所有工具（预处理） | N 比例超过阈值则丢弃整条记录 |

统一参数设计：

```
--ambiguity strict|skip|expand|placeholder|filter   # IUPAC 处理策略
--mask upper|keep|remove                             # 小写处理：转大写 / 保留标记 / 移除标记区域
--gap keep|remove                                    # gap 处理
--max-n 0.1                                          # N 比例阈值（0-1），超过则丢弃该条记录
```

各工具内置默认策略（如 orf 默认 strict，k-mer 默认 skip），用户可通过参数覆盖。

## DNA 六框读取

DNA 双链各有 3 个阅读框（从位置 0/1/2 开始），共 6 种解读可能（3 正向 + 3 反向互补）。以下工具必须考虑此特性：

### 受影响的工具

| 工具 | 影响 | 处理方式 |
|------|------|---------|
| `orf` | ORF 可存在于任一阅读框 | 必须扫描全部 6 框，输出标注链方向（+/-）和框号（1-6） |
| `translate` | 翻译结果取决于阅读框 | 支持指定框号，或一次翻译全部 6 框 |
| `codon-usage` | 密码子统计依赖正确的阅读框 | 对已知 CDS 用指定框；对未知序列分析 6 框取最优 |
| `k-mer` (k=3) | k-mer 频率因框而异；DNA 应合并反向互补等价 k-mer（如 ATG ↔ CAT） | 可选：按框统计 / 合并互补链 / 报告全部 6 框 |
| `search` | 模式可能出现在反向互补链上（如限制性内切酶位点） | 可选：自动搜索反向互补 |
| `repeats` | 回文重复（如限制酶位点、发卡结构）由正反链对称定义 | 需要检测回文重复（序列与反向互补匹配） |
| `pmi` | 位置关联依赖阅读框 | 分析密码子级别关联时需指定框 |
| `position-grammar` | 启动子等调控元件可在任意链上 | 应同时扫描正反链 |

### 实现策略

在数据输入层和各工具中统一处理：

- **阅读框标注**：`SequenceInput` 携带可选的 frame 信息（0/1/2）和 strand 信息（+/-）
- **反向互补转换**：`complement` 工具提供反向互补生成，其他工具内部复用
- **统一参数**：涉及六框的工具支持 `--frame`（指定单框）、`--all-frames`（扫描全部 6 框）、`--include-reverse`（含反向互补链）
- **输出标注**：结果中的坐标标注链方向和框号，如 `Frame +2` 表示正向第 2 框

## 在线序列数据获取

参考 GalenQ 项目的架构模式（`IService` 接口 + 各数据源独立实现 + `HttpClient` 注入），为 BraidKit 加入在线序列数据查询和下载能力。

### 架构设计

```
BraidKit.Core/src/
├── DataSource/
│   ├── ISequenceService.cs       统一接口
│   ├── SequenceRecord.cs         统一序列记录模型
│   ├── SearchRequest.cs          搜索参数
│   ├── SearchResult.cs           搜索结果
│   ├── Ncbi/
│   │   └── NcbiService.cs        NCBI E-utilities（GenBank / Nucleotide / Protein）
│   ├── Ensembl/
│   │   └── EnsemblService.cs     Ensembl REST API（基因组浏览器）
│   └── UniProt/
│       └── UniProtService.cs     UniProt API（蛋白质序列）
```

### 统一接口

```csharp
interface ISequenceService {
    string DatabaseName { get; }
    Task<SearchResult> SearchAsync(SearchRequest request);
    Task<SequenceRecord?> FetchSequenceAsync(string id);
}
```

### 数据源

| 数据源 | API | 内容 | 协议 |
|--------|-----|------|------|
| **NCBI** | E-utilities (ESearch + EFetch) | GenBank 核酸/蛋白质序列、SRA 测序数据 | HTTP REST + XML/JSON |
| **Ensembl** | REST API `/sequence/id`, `/lookup/id` | 基因组序列、转录本、基因注释 | HTTP REST + JSON |
| **UniProt** | REST API `/uniprotkb/search`, `/uniprotkb/{id}` | 蛋白质序列、功能注释、跨数据库引用 | HTTP REST + JSON |

### 支持的查询方式

- **按 accession 查询**：如 `NM_001256799`、`P04637`、`ENST00000269305`
- **按基因名搜索**：如 `TP53`、`BRCA1`
- **按物种过滤**：如 `human`、`mouse`（对应 NCBI `orgn`、Ensembl `species`）
- **批量下载**：逗号分隔的 accession 列表

### 技术约束

- 纯 BCL，无外部 NuGet 依赖（与 GalenQ 一致）
- AOT 兼容：用 `JsonDocument` 手动解析或 `[JsonSerializable]` 源生成器，禁用反射
- `HttpClient` 由调用方注入，MCP 用共享实例，CLI 按需创建
- 输出直接作为序列输入层的来源，与本地文件/文本无缝衔接

### 在线工具（MCP + CLI）

| 工具 | 功能 |
|------|------|
| `search-seq` | 按关键词搜索序列数据库 |
| `fetch-seq` | 按 accession 下载序列（输出 FASTA 格式，可直接传入分析工具） |
| `databases` | 列出可用数据源 |

## 工具分类与优先级

### 第一期：基础分析

直接包装 Sequentia 算法，改输入层（序列代替文件字节），改输出层（碱基/氨基酸标签代替十六进制）。

| 工具 | Sequentia 依赖 | 生物信息学用途 |
|------|---------------|--------------|
| `k-mer` | NgramAnalyzer | k-mer 频率统计、密码子使用表、Zipf 分析 |
| `entropy` | SlidingEntropy | GC 含量剖面、编码/非编码区边界检测 |
| `autocorr` | Autocorrelation + RealFft | 周期性检测（密码子周期 3bp、核小体 ~147bp） |
| `spectral-entropy` | SpectralEntropy | 频域特征分类 |
| `run-length` | RunLength | 同聚物检测（poly-A 尾巴、单碱基串联） |
| `repeats` | SuffixArray + LcpArray + EditDistance | 重复序列检测（串联重复、微卫星、SINE/LINE） |
| `pmi` | PmiCalculator | 碱基/残基位置关联检测（已有 DNA 预设） |

### 第二期：高级分析

| 工具 | Sequentia 依赖 | 生物信息学用途 |
|------|---------------|--------------|
| `ncd` | Ncd | 无比对序列距离度量 |
| `phylogeny` | FormatPhylogeny + Ncd | 无比对系统发育树构建（UPGMA + Newick 输出） |
| `bpe` | BpeTokenizer + MorphStem | 序列基序发现、保守模式识别 |
| `lz` | LzTokenizer + DictionaryAnalysis | 重复元素词汇分析 |
| `position-grammar` | PositionGrammar | 位置特异性基序检测（如 TATA box、poly-A 信号） |
| `wavelet` | WaveletTransform | 多分辨率分析（等GC区结构、外显子-内含子边界） |
| `perm-entropy` | PermutationEntropy | 基因组复杂度度量 |

### 第三期：生物特异性扩展

需要对 Sequentia 算法做生物特异性适配，或新增 BraidKit 专有逻辑。

| 工具 | 说明 |
|------|------|
| `orf` | 开放阅读框查找（启始/终止密码子扫描） |
| `search` | IUPAC 模糊碱基模式搜索（N=任意, R=A/G, Y=C/T 等） |
| `translate` | DNA → 蛋白质翻译（标准密码子表 + 线粒体变体） |
| `complement` | 互补链生成（DNA 反向互补） |
| `gc-profile` | GC 含量全序列剖面图（基于滑动熵封装） |
| `codon-usage` | 密码子使用频率表 + RSCU 偏倚分析 |
| `fingerprint` | 序列哈希指纹（去重、快速比对筛选） |

## 输出格式设计

- 文本表格为主（与 BinToolkit 一致）
- 系统发育树输出 Newick 格式（兼容 FigTree / iTOL / MEGA）
- 坐标使用 1-based 索引（生物信息学惯例）
- 碱基/残基用单字母代码显示（A/T/C/G, 氨基酸标准 20 字母）

## 里程碑

| 阶段 | 内容 | 目标 |
|------|------|------|
| M1 | 数据输入层 + 在线数据获取（NCBI + Ensembl + UniProt） | 序列输入与下载可用 |
| M2 | k-mer + entropy + autocorr + run-length | 基础统计能力可用 |
| M3 | repeats + pmi | 重复检测与位置关联 |
| M4 | ncd + phylogeny | 系统发育分析 |
| M5 | bpe + lz + wavelet 等高级工具 | 完整分析套件 |
| M6 | orf + translate + search 等生物扩展 | 生物特异性功能 |
| M7 | morph-stem + seq-diff + report | 高级对比与一键报告 |
| M8 | 修复 + 体验优化 | 修复实弹演习暴露的问题 |

## M8：修复 + 体验优化

基于 H5N1 人畜共患风险评估和逆转录病毒比较两次"实弹演习"中暴露的问题。

### 来源

- **H5N1 演习**（13 条序列，PB2 + HA 双节段分析）：暴露了 frame/翻译/坐标映射的硬伤
- **逆转录病毒演习**（4 条 9-10kb 全基因组）：暴露了输出信息密度不均和工具参数问题

### P0：阻塞性问题（必须修复）

#### 1. translate 支持任意 frame

**问题：** translate 只支持 frame +1（从位置 0 读）。流感 HA 基因在 frame +2，大量细菌/病毒基因在 frame +2/+3，完全无法翻译。H5N1 演习中最终未能确认 HA Q226L/G228S 受体结合位点状态。

**方案：** translate 加 `--frame <1|2|3>` 参数（1-based，对应从核苷酸位置 0/1/2 开始读取）。

**实现位置：**
- `BraidKit.Core/src/Analysis/TranslateAnalyzer.cs`：Frame 参数传入翻译逻辑
- `BraidKit.CLI/src/Program.cs`：translate 命令加 `--frame` 选项
- `BraidKit.MCP/src/Tools/SequenceTools.cs`：Translate MCP tool 加 frame 参数

**影响范围：** translate 命令、report 中调用 translate 的部分（codon-usage / orf）

#### 2. seq-diff 支持不等长序列

**问题：** H5N1 牛 PB2（2341bp）vs 人 PB2（2316bp），seq-diff 直接报 "Value out of range"。流感病毒经常有插入/缺失，不等长是常态而非例外。

**方案：** seq-diff 比较到 min(lenA, lenB)，输出长度差异警告（已有 warning 但仍崩溃）。修复边界检查逻辑。

**实现位置：** `BraidKit.Core/src/Analysis/SequenceDiffAnalyzer.cs` 边界检查

#### 3. ORF 自动检测 + 坐标映射

**问题：** 精确定位"蛋白质第 627 位氨基酸"需要手算 ORF start + 626×3，反复调整 3-4 次才定位成功。这是突变位点分析最常见的操作，必须简化。

**方案：** 新增 `locate` 子命令，接受氨基酸坐标，自动输出核苷酸区间和翻译结果：

```
braidkit locate file.fasta --aa 627 --context 5
# 输出：
#   ORF: frame +1, start 28, end 2307 (760 aa)
#   AA 627: nt 1906-1908, codon GAA → E (Glu)
#   Context (622-632): ...CCA CCG GAA CAG AGT AGA...
#                            ^^^ 627
#   Translation: PP-E-QSR = PPEQSRLQF
```

自动检测最长 ORF 的 frame 和起始位置，然后映射。

**实现位置：**
- 新增 `BraidKit.Core/src/Analysis/LocateAnalyzer.cs`
- 新增 CLI 子命令 `locate`
- 新增 MCP tool `locate`

### P1：体验改进（应该修复）

#### 4. 输出降噪

**问题：**
- `autocorr -l 200` 输出 200 行，其中 ~195 行是噪声（Z-score=0），只有 5-6 个峰有用
- `run-length` 对 10kb 序列输出上千行，绝大多数是 run=3 的普通同聚物
- H5N1 的 2.3kb PB2 序列 run-length 输出就很合理，但逆转录病毒的 10kb 全基因组输出过多

**方案：**
- autocorr：默认只输出 Z-score ≥ 2 的行（峰值），加 `--full` 显示全部。当前输出的 Peaks 段已经很好，问题是上面那个完整的 lag 表格
- run-length：默认只显示 run ≥ 5 的条目（或取 top N），加 `--all` 显示全部

**实现位置：** `AutocorrelationAnalyzer.cs`、`RunLengthAnalyzer.cs` 的 FormatOutput 方法

#### 5. search --translate（蛋白质层面搜索）

**问题：** "PB2 第 627 位是 E 还是 K？"这种问题，需要先脑内翻译成 CCAGAA / CCAAAG 再搜索，还要考虑密码子简并和 frame。用户想搜的是蛋白质序列 PEQSR / PKQSR。

**方案：** `search` 加 `--translate` 标志，先将序列翻译为蛋白质字符串，然后在蛋白质序列上搜索。结合 `--frame` 参数指定翻译框。

```
braidkit search file.fasta "PEQSR" --translate --frame 2
```

**实现位置：** `SearchAnalyzer.cs` 加 translate 路径，复用 `TranslateAnalyzer` 的翻译逻辑

#### 6. report 输出格式优化

**问题：**
- 逆转录病毒（9-10kb）和流感节段（1.7-2.3kb）的信息密度需求不同，但 report 输出格式完全一样
- GC Profile 的 segment 数量对长序列过多

**方案：**
- report 根据 GC Profile 段数自动调整（已有 auto-scaling，但 report 调用时未利用）
- Entropy 的条件熵曲线在 report 中不显示（已经压缩为 H(n|n-1) 数字行）

**实现位置：** `ReportAnalyzer.cs` 的 GC Profile 和 Entropy 输出段

### P2：锦上添花（有时间再做）

#### 7. ncd / phylogeny 输入文件名简写

**问题：** `ncd Samples/H5N1_study/PX831491.1.fasta Samples/H5N1_study/PQ790155.1.fasta ...` 路径太长，6 个文件时命令行不可读。

**方案：** 支持目录参数 + glob 模式：

```
braidkit ncd Samples/H5N1_study/*.fasta
braidkit phylogeny Samples/H5N1_study/ --pattern "PB2*"
```

#### 8. BPE-PMI 参数自动调优

**问题：** `pmi --mode bpe -v 64 -w 20` 的 vocab 和 window 参数对不同长度序列需要手动调整。2.3kb 的 PB2 和 10kb 的逆转录病毒最优参数不同。

**方案：** `--vocab 0` 和 `--window 0` 时自动根据序列长度选择：
- <1kb: vocab=32, window=10
- 1-5kb: vocab=64, window=20
- 5-20kb: vocab=128, window=50
- >20kb: vocab=256, window=100

#### 9. LZ77 输出添加最长匹配信息

**问题：** LZ77 分析只显示 top N 匹配长度分布，但不显示最长匹配的上下文（对 LTR 检测很有用）。

**方案：** 额外输出一行 "Max match: N bp at position X (distance Y)"，附带 20bp context。

### 实施优先级

| 优先级 | 项目 | 预计工作量 | 依赖 |
|--------|------|-----------|------|
| P0-1 | translate --frame | 小 | 无 |
| P0-2 | seq-diff 不等长修复 | 小 | 无 |
| P0-3 | locate 子命令 | 中 | translate --frame |
| P1-4 | 输出降噪 | 小 | 无 |
| P1-5 | search --translate | 中 | translate --frame |
| P1-6 | report 优化 | 小 | 无 |
| P2-7 | ncd glob 输入 | 小 | 无 |
| P2-8 | BPE-PMI 自动调优 | 小 | 无 |
| P2-9 | LZ77 最长匹配 | 小 | 无 |

### 验收标准

每个 P0/P1 修复后，用 H5N1 数据集重跑以下验证：

```
# P0-1: HA frame +2 翻译
braidkit translate Samples/H5N1_study/PX831494.1.fasta --frame 2 --start 690 --end 720
# 期望：能看到 QSG 或 QLG 等受体结合位点 motif

# P0-2: 不等长 seq-diff
braidkit seq-diff Samples/H5N1_study/PX831491.1.fasta -b Samples/H5N1_study/PQ790155.1.fasta
# 期望：正常运行，显示差异 + 长度差异警告

# P0-3: locate 定位 E627
braidkit locate Samples/H5N1_study/PX831491.1.fasta --aa 627 --context 5
# 期望：直接输出 "AA 627: GAA → E (Glu)"，无需手算

# P1-5: 蛋白质搜索
braidkit search Samples/H5N1_study/PX831491.1.fasta "PEQSR" --translate --frame 2
# 期望：找到匹配位置
```
