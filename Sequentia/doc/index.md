# Sequentia 库文档

Sequentia 是一个通用的、免训练、单序列可运行的符号序列分析库。`Sequentia.Core` 提供基础算法原语，工作在 `ReadOnlySpan<T>` 上（`T : IEquatable<T>`），不依赖文件 I/O 或外部库。

## 当前模块

## Core 层

| 类 | 文件 | 功能 |
|---|---|---|
| [SuffixArray](#suffixarray) | `Core/SuffixArray.cs` | 后缀数组构造（前缀倍增 + 计数排序） |
| [LcpArray](#lcparray) | `Core/LcpArray.cs` | LCP 数组（Kasai 算法） |
| [EditDistance](#editdistance) | `Core/EditDistance.cs` | 有界 Levenshtein 编辑距离 |
| [DisjointSet](#disjointset) | `Core/DisjointSet.cs` | 并查集（路径压缩 + 按秩合并） |
| [SequenceDiff](#sequencediff) | `Core/SequenceDiff.cs` | 序列差异检测与分组 |
| [AnchorDiff](#anchordiff) | `Core/AnchorDiff.cs` | 锚点对齐差异分析（indel 容忍） |
| [RealFft](#realfft) | `Core/RealFft.cs` | 实 FFT/IFFT/功率谱/频谱熵 |
| [LzTokenizer](#lztokenizer) | `Core/LzTokenizer.cs` | LZ78/LZW/LZ77 字典解析 |
| [WaveletTransform](#wavelettransform) | `Core/WaveletTransform.cs` | 离散小波变换（Haar + Daubechies-4） |
| [Cepstrum](#cepstrum) | `Core/Cepstrum.cs` | 倒谱分析（周期检测） |

## Analysis 层

| 类 | 文件 | 功能 |
|---|---|---|
| [BpeTokenizer](#bpetokenizer) | `Analysis/BpeTokenizer.cs` | BPE 分词 |
| [NgramAnalyzer](#ngramanalyzer) | `Analysis/NgramAnalyzer.cs` | n-gram / Zipf / 条件熵曲线 |
| [PmiCalculator](#pmicalculator) | `Analysis/PmiCalculator.cs` | 逐点互信息（单 W + 多尺度） |
| [Autocorrelation](#autocorrelation) | `Analysis/Autocorrelation.cs` | 自相关（Wiener-Khinchin FFT 加速） |
| [SlidingEntropy](#slidingentropy) | `Analysis/SlidingEntropy.cs` | 滑动熵值 + 变化点检测 |
| [SpectralEntropy](#spectralentropy) | `Analysis/SpectralEntropy.cs` | 频谱熵 + 1/f 噪声检测 |
| [RunLength](#runlength) | `Analysis/RunLength.cs` | 游程编码分析 |
| [DeltaAnalysis](#deltaanalysis) | `Analysis/DeltaAnalysis.cs` | 差分序列分析 |
| [IndexOfCoincidence](#indexofcoincidence) | `Analysis/IndexOfCoincidence.cs` | 符合指数 |
| [PermutationEntropy](#permutationentropy) | `Analysis/PermutationEntropy.cs` | 排列熵 |
| [Ncd](#ncd) | `Analysis/Ncd.cs` | 归一化压缩距离 |
| [KmerComposition](#kmercomposition) | `Analysis/KmerComposition.cs` | k-mer 组成距离（免比对系统发育） |
| [FormatPhylogeny](#formatphylogeny) | `Analysis/FormatPhylogeny.cs` | UPGMA 聚类 + Newick 输出 |
| [DictionaryAnalysis](#dictionaryanalysis) | `Analysis/DictionaryAnalysis.cs` | LZ 字典统计分析 |
| [MorphStem](#morphstem) | `Analysis/MorphStem.cs` | 词干/词缀自动发现 |
| [PositionGrammar](#positiongrammar) | `Analysis/PositionGrammar.cs` | token 位置偏好分析 |

---

## SuffixArray

### `SuffixArray.Build(ReadOnlySpan<byte>) → int[]`

字节特化版本。用 `stackalloc int[256]` 计数排序实现初始排序，O(n) 全流程。

```csharp
byte[] data = [0x55, 0x8B, 0xEC, 0x55, 0x8B];
int[] sa = SuffixArray.Build(data);
// 按字典序排列所有后缀:
//   后缀            起始位置  排序后
//   [55, 8B]          i=3  →  sa[0]=3
//   [55, 8B, EC, ...] i=0  →  sa[1]=0
//   [8B]              i=4  →  sa[2]=4
//   [8B, EC, ...]     i=1  →  sa[3]=1
//   [EC, ...]         i=2  →  sa[4]=2
// sa = [3, 0, 4, 1, 2]
```

### `SuffixArray.Build<T>(ReadOnlySpan<T>) → int[]`

泛型版本。对唯一值排序后分配 rank，经前缀倍增完成构造。

```csharp
char[] text = "banana".ToCharArray();
int[] sa = SuffixArray.Build<char>(text);
// 后缀: 0=banana  1=anana  2=nana  3=ana  4=na  5=a
// 按字典序: a(5) < ana(3) < anana(1) < banana(0) < na(4) < nana(2)
// sa = [5, 3, 1, 0, 4, 2]
```

**算法**：前缀倍增 (prefix doubling)。每轮按双关键字 (rank[i], rank[i+k]) 做 LSD 计数排序，然后重标号。当 rank 全部唯一时提前退出。

---

## LcpArray

### `LcpArray.Build<T>(ReadOnlySpan<T> data, ReadOnlySpan<int> sa) → int[]`

Kasai 算法。输入原始数据和已排序的后缀数组，输出 LCP 数组，其中 `lcp[i]` = 后缀 `sa[i-1]` 和 `sa[i]` 的公共前缀长度。

```csharp
byte[] data = [1, 2, 1, 2];
int[] sa = SuffixArray.Build(data);
int[] lcp = LcpArray.Build<byte>(data, sa);
// lcp[0]=0, lcp[1]=2, lcp[2]=0, lcp[3]=1
```

**算法**：利用 `inv[sa[i]]=i` 的逆映射，从原始顺序遍历，增量维护当前公共前缀长度 h，每次最多增加 n 次。

---

## EditDistance

### `EditDistance.Bounded<T>(ReadOnlySpan<T>, ReadOnlySpan<T>, int maxDist) → int`

有界 Levenshtein 距离。使用两行 `stackalloc` DP，当当前行最小值超过 `maxDist` 时**提前终止**。返回 `> maxDist` 表示超出界。

```csharp
byte[] a = [1, 2, 3];
byte[] b = [1, 9, 3];
int d = EditDistance.Bounded<byte>(a, b, 5); // d = 1
```

**优化**：
- 长度差超过 `maxDist` → 立即返回
- 每轮检查当前行最小值 → 提前终止

### `EditDistance.Levenshtein<T>(ReadOnlySpan<T>, ReadOnlySpan<T>) → int`

无界版本。等价于 `Bounded(a, b, int.MaxValue)`。

---

## DisjointSet

### `new DisjointSet(int n)` → 并查集

Union-Find 数据结构。支持：

```csharp
DisjointSet ds = new DisjointSet(100);
ds.Union(0, 1);  // 合并 0 和 1
ds.Union(1, 2);  // 合并后 {0,1,2} 在同一集合
int root = ds.Find(2); // 找到根
List<List<int>> groups = ds.GetGroups(); // 获取所有不相交集合的分组列表
```

**优化**：路径压缩 (find 时扁平化树) + 按秩合并 (union 时小树挂大树)。

**典型用途**：`find-repeats` 的模糊聚类——编辑距离相近的候选 repeats 被 union 到同一簇。

---

## SequenceDiff

### `SequenceDiff.FindDifferences<T>(ReadOnlySpan<T>, ReadOnlySpan<T>) → List<DiffRange>`

逐元素比较两个 span，返回**分组的差异范围**（连续的差异被合并为一条 `DiffRange`）。

```csharp
byte[] a = [1, 2, 3, 4, 5];
byte[] b = [1, 9, 8, 7, 5];
List<DiffRange> diffs = SequenceDiff.FindDifferences<byte>(a, b);
// diffs = [{ Start=1, End=3, Length=3 }]
```

### `DiffRange` 记录类型

| 属性 | 类型 | 说明 |
|------|------|------|
| `Start` | `long` | 差异区间起始偏移 |
| `End` | `long` | 差异区间结束偏移 |
| `Length` | `long` | `End - Start + 1` |

---

## AnchorDiff

### `AnchorDiff.Compare<T>(ReadOnlySpan<T>, ReadOnlySpan<T>, int minAnchorLength = 16) → AnchorDiffResult`

**indel 容忍**的序列差异分析。基于锚点对齐：

1. **找锚点**：对 B 的每个 k-窗口（默认 k=16）计算多项式 rolling-hash，建立 `hash → B 中位置` 的索引；在 A 上滑动同尺寸窗口，命中后**逐字节验证**（排除 hash 碰撞），再向左右**贪心扩展**为完整锚点。
2. **锚点链**：对锚点按 A、B 双轴严格递增且不重叠求**最长链**（O(n²) over 锚点数，锚点数 ≪ 序列长度）。
3. **间隙分类**：相邻锚点间的间隙按 A/B 长度分为 `Match` / `Replace` / `Insert` / `Delete`；混合长度间隙拆为 Replace（公共前缀，含 mismatch 计数）+ Insert/Delete（长度差尾段）。

与 `SequenceDiff` 的关键区别：逐位置比较会被中段一个 indel 把后半段所有位点的匹配率打垮（~25%）；`AnchorDiff` 把已对齐区域和未对齐区域分开，identity 只在 aligned 区域内统计，indel 单独报告。适用于**基因组对比**（如 SARS-CoV-2 vs RaTG13 的 96% identity）、**不同版本二进制对比**（新增/删除函数或段）、**恶意软件变体对比**（packer 插入 stub）。

```csharp
byte[] a = Genome(1000, seed: 3);
byte[] b = Insert(a, at: 500, extra: Genome(20, seed: 99)); // 中段插 20bp
var r = AnchorDiff.Compare<byte>(a, b);
// r.OverallIdentity ≈ 1.0    // identity 只在 aligned 区域统计，indel 不计分母
// r.IndelBytes   == 20       // 一个 Insert 段
// r.AlignedLength == 1000    // 全部 A 都对齐到 B
```

### `AnchorDiffResult` 记录类型

| 属性 | 类型 | 说明 |
|------|------|------|
| `ALength` / `BLength` | `long` | 两序列原始长度 |
| `OverallIdentity` | `double` | `matched / (matched + mismatched)`，**不含** indel；与冠状病毒文献报告口径一致 |
| `AlignedLength` | `long` | 所有 Match + Replace 段长度之和（identity 的分母） |
| `IndelBytes` | `long` | 所有 Insert + Delete 段长度之和 |
| `AnchorCount` | `int` | 对齐骨架中的锚点数 |
| `Segments` | `List<DiffSegment>` | 有序差异段列表（从序列头到尾） |

### `DiffSegment` 记录类型

| 属性 | 类型 | 说明 |
|------|------|------|
| `Type` | `DiffType` | `Match` / `Replace` / `Insert` / `Delete` |
| `AStart` / `AEnd` | `long` | 在 A 中的范围（Insert 时 `AStart==AEnd` 为插入点） |
| `BStart` / `BEnd` | `long` | 在 B 中的范围（Delete 时 `BStart==BEnd` 为删除点） |
| `Length` | `int` | 段长度 |
| `Mismatches` | `int` | 仅 Replace：不匹配的字节数 |
| `Identity` | `double` | 仅 Match/Replace：匹配率 |

### Overall Identity 口径

```
Overall identity = matched / (matched + mismatched)
```

- 分子 = 所有 Match 段长度 + Replace 段中匹配的字节数
- 分母 = 所有 Match 段长度 + 所有 Replace 段长度
- **不含** Insert/Delete（这些是未对齐区域，不计入分母）

用户可结合 `IndelBytes` 自行判断含/不含 indel 的 identity。

---

## RealFft

### `RealFft.Forward(ReadOnlySpan<double>) → Complex[]`

Cooley-Tukey 实 FFT。输入实值序列，输出半复频谱（仅正频率）。长度自动零填充至 2 的幂。

```csharp
double[] signal = [1.0, 0.0, -1.0, 0.0];
Complex[] spectrum = RealFft.Forward(signal);
// spectrum = [0, (2,0), (0,0)] — DC=0, 基频分量=2, Nyquist=0
```

### `RealFft.PowerSpectrum(Complex[]) → double[]`

每个频率分量的幅度平方。

### `RealFft.SpectralEntropy(Complex[]) → double`

频域 Shannon 熵。白噪声→高熵；周期信号→低熵。

---

## LzTokenizer

### `LzTokenizer.Parse<T>(ReadOnlySpan<T>) → LzResult<T>`

LZ78 解析。构建增长式短语字典并输出解析序列。回答"序列可以拆成哪些基础构件"，产生有层级关系的短语词汇表。

```csharp
byte[] data = [0x55, 0x8B, 0x55, 0x8B];
LzResult<byte> result = LzTokenizer.Parse<byte>(data);
// Dict[1]=[55], Dict[2]=[55,8B], Dict[3]=[8B], Dict[4]=[55,8B]
```

### `LzTokenizer.ParseLzw(ReadOnlySpan<byte>) → LzResult<byte>`

LZW 变体。预初始化 256 个单字节条目，输出仅字典索引。

### `LzTokenizer.ParseLz77(ReadOnlySpan<byte>) → Lz77Result<byte>`

LZ77 滑动窗口解析。基于后缀数组 + LCP 段树 RMQ 的 O(n log n) 算法。输出 `(distance, length, next_byte)` 序列，直接回答"每段重复在之前哪个位置出现过"。

```csharp
byte[] data = [0x55, 0x8B, 0x55, 0x8B];
Lz77Result<byte> result = LzTokenizer.ParseLz77(data);
// Tokens: [(0,0,0x55), (0,0,0x8B), (2,2,0)] — 两个 literal 后跟一个距离=2 长度=2 的匹配
```

LZ77 与 LZ78 互补：LZ78 告诉你"有哪些重复片段"（词汇视角），LZ77 告诉你"重复从哪里来"（位置视角）。

---

## BpeTokenizer

### `BpeTokenizer.Tokenize<T>(ReadOnlySpan<T>, int vocabSize) → BpeResult<T>`

BPE 分词。从单符号开始迭代合并最高频相邻 pair，直到达到目标词汇量。

```csharp
byte[] data = [0x55, 0x8B, 0xEC, 0x55, 0x8B, 0xEC];
BpeResult<byte> result = BpeTokenizer.Tokenize<byte>(data, 5);
// vocab: [55], [8B], [EC], [55,8B], [55,8B,EC]
```

---

## NgramAnalyzer

### `NgramAnalyzer.Analyze<T>(ReadOnlySpan<T>, int n) → NgramProfile`

统计 n-gram 频率分布，输出熵值、hapax 率、Top-10 集中度、Zipf 拟合 (α 和 R²)。

```csharp
byte[] data = [0x55, 0x8B, 0x55, 0x8B, 0x55, 0x8B];
NgramProfile p = NgramAnalyzer.Analyze<byte>(data, 2);
// p.Entropy → 0 (只有一对 bigram)
// p.ZipfR2 → 幂律拟合度
```

### `NgramAnalyzer.ConditionalEntropyCurve<T>(ReadOnlySpan<T>, int maxN=8)`

条件熵曲线 H(Tₙ|Tₙ₋₁...T₁)。拐点 = 推断的自然"词长"。

---

## PmiCalculator

### `PmiCalculator.Compute<T>(ReadOnlySpan<T>, int windowSize) → PmiMatrix<T>`

按窗口 W 统计 token 类型共现，计算逐点互信息 PMI(a,b)=log₂(P(a,b)/(P(a)P(b)))。

```csharp
byte[] data = [0x55, 0x8B, 0xEC, 0x55, 0x8B];
PmiMatrix<byte> m = PmiCalculator.Compute<byte>(data, 4);
// m.TopPairs(3) → [(55,8B, pmi=1.5), (8B,EC, pmi=1.2), ...]
```

### `PmiCalculator.ComputeMultiScale<T>(ReadOnlySpan<T>, int[] windowSizes)`

多尺度版本。一次扫描多 W，输出 Stability 分数——不依赖域物理尺度的词汇绑定信号。

### `PmiCalculator.ComputeAuto<T>(ReadOnlySpan<T>, int min, int max, double factor)`

自动扫 W（对数间隔），配合域预设（`MachineCode`/`NaturalText`/`DnaSequence`/`UnknownBytes`）。

---

## Autocorrelation

### `Autocorrelation.Analyze<T>(ReadOnlySpan<T>, int maxLag) → AutocorrResult`

Wiener-Khinchin 定理：FFT→功率谱→IFFT 实现 O(n log n) 自相关。检测周期性结构。

```csharp
byte[] data = 重复的 4 字节序列;
AutocorrResult r = Autocorrelation.Analyze<byte>(data, 128);
// r.Peaks 中 lag=4 处有强峰 → 记录宽度 = 4
```

---

## SlidingEntropy

### `SlidingEntropy.Compute<T>(ReadOnlySpan<T>, int windowSize, int step)`

滑动窗口局部熵值曲线。step 越小边界越精确，推荐 step = windowSize/4（75% 重叠）。

```csharp
byte[] data = File.ReadAllBytes("scene.bin");
(long offset, double entropy)[] curve = SlidingEntropy.Compute<byte>(data, 256, 64);
// 每个点 = (偏移, 窗口内 Shannon 熵)
```

### `EntropySegmentation.DetectBoundaries(curve, sensitivity, minSegmentLength)`

从熵值曲线检测变化点 → 分段列表。`sensitivity=2.0` 表示差分超过 2σ 标记为边界。

### `KsBoundaryDetector.DetectBoundaries(signal, windowSize, alpha=0.05)`

滑动 KS 双样本检验——检测整条分布变化（非参数），与 EntropySegmentation 互补。

---

## SpectralEntropy

### `SpectralEntropyAnalysis.Compute<T>(ReadOnlySpan<T>) → double`

全序列 FFT → 频域熵。与 Shannon 熵正交互补。

### `SpectralEntropyAnalysis.Sliding<T>(ReadOnlySpan<T>, int windowSize, int step)`

滑动时频谱熵曲线。

### `OneOverF.EstimateBeta(double[] powerSpectrum) → double`

功率谱幂律拟合 P(f)~1/f^β。β≈0 白噪声（加密），β≈1 粉噪（代码），β≈2 棕噪（平滑信号）。

---

## RunLength

### `RunLength.Analyze<T>(ReadOnlySpan<T>) → RleProfile`

最长游程、平均游程、游程长度分布。长游程→填充/稀疏结构。

```csharp
byte[] data = [1,1,1,2,2,1,1,1,1];
RleProfile rle = RunLength.Analyze<byte>(data);
// rle.MaxRun = 4, rle.TotalRuns = 3
```

---

## DeltaAnalysis

### `DeltaAnalysis.Analyze(ReadOnlySpan<byte>, int elementSize) → DeltaProfile`

相邻值的差分分布。大量小 delta→有序数据；均匀分布→随机。

---

## IndexOfCoincidence

### `IndexOfCoincidence.Compute<T>(ReadOnlySpan<T>) → double`

IC = Σnᵢ(nᵢ-1)/(N(N-1))。衡量"随机选两个符号，相同的概率"。随机≈1/|Σ|；结构化数据更高。

---

## PermutationEntropy

### `PermutationEntropy.Compute<T>(ReadOnlySpan<T>, int order=3) → double`

Bandt & Pompe (2002) 序数模式熵。对绝对值偏移不敏感——全值偏大仍可检测内部结构。

---

---

## WaveletTransform

### `WaveletTransform.Decompose(ReadOnlySpan<double>, WaveletKind) → (double[] Approx, double[] Detail)`

单层离散小波分解。将信号拆为近似系数（低频，平滑轮廓）和细节系数（高频，锐利边界）。输入长度必须为偶数，输出各为一半。

- `WaveletKind.Haar`：最简单的小波，每对样本的均值和差值
- `WaveletKind.Daubechies4`：四阶 Daubechies 小波，更平滑的频率响应

```csharp
double[] signal = [1, 2, 3, 4, 5, 6, 7, 8];
var (approx, detail) = WaveletTransform.Decompose(signal, WaveletKind.Haar);
// approx = [2.12, 4.95, 7.78, 10.61]  (smoothed)
// detail = [-0.71, -0.71, -0.71, -0.71]  (differences)
```

### `WaveletTransform.DecomposeMultiLevel(ReadOnlySpan<double>, int levels, WaveletKind) → List<(double[], double[])>`

多层分解。每层对上一层的近似系数递归分解，形成金字塔。

---

## Cepstrum

### `Cepstrum.Compute(ReadOnlySpan<double>) → double[]`

实倒谱 = `real(IFFT(log(|FFT(signal)|)))`。倒谱域中位置 k 的峰值表示原始频谱具有周期为 k 的结构性周期——对检测编码/加扰后残留的周期性有效。

```csharp
double[] signal = /* repeating pattern every 16 samples */;
var cep = Cepstrum.Compute(signal);
var peaks = Cepstrum.FindPeaks(cep);
// peaks[0] = (16, amplitude) — 16-sample period detected
```

### `Cepstrum.ComputePower(ReadOnlySpan<double>) → double[]`

功率倒谱 = |实倒谱|²。

### `Cepstrum.FindPeaks(ReadOnlySpan<double>, double threshold, int minLag) → List<(int Lag, double)>`

在倒谱中找显著峰值。`threshold` 为均值倍数阈值，`minLag` 跳过直流分量。

---

## MorphStem

### `MorphStem.Discover<T>(IEnumerable<T[]>, int minOccurrence, int minStemLength) → StemSuffixResult<T>`

从一组 token 序列（BPE token 或 LZ 短语）中自动发现词干和词缀。词干是多个 token 共享的公共前缀；词缀是词干之后的可变部分。

```csharp
byte[][] tokens = [
    [1, 2, 3, 4],   // [1,2,3] + [4]
    [1, 2, 3, 5],   // [1,2,3] + [5]
    [1, 2, 3, 6],   // [1,2,3] + [6]
];
var result = MorphStem.Discover(tokens, minOccurrence: 3);
// Stems[0] = [1,2,3] (3 occurrences, 3 distinct suffixes)
// Suffixes = [[4], [5], [6]]
```

### `StemInfo<T>` / `SuffixInfo<T>` / `StemSuffixResult<T>`

| 属性 | 说明 |
|------|------|
| `StemInfo.Pattern` | 词干 token 序列 |
| `StemInfo.OccurrenceCount` | 该前缀出现次数 |
| `StemInfo.DistinctSuffixes` | 不同后缀数量 |
| `StemSuffixResult.Decomposition` | 每个输入 token → (stemIdx, suffixIdx) |

---

## PositionGrammar

### `PositionGrammar.Analyze<T>(IEnumerable<T[]>, int bins) → PositionProfile<T>`

分析 token 的位置偏好。给定多个对齐的 token 序列，将位置归一化到 [0,1]，计算每个 token 出现位置的分布和熵。**低位置熵的 token 具有刻板的位置偏好**（如某 token 总在开头）。

```csharp
byte[][] sequences = [
    [1, 2, 3],  // 1=start, 3=end
    [1, 4, 3],
    [1, 5, 3],
];
var profile = PositionGrammar.Analyze(sequences);
// Token [1] has low PositionEntropy, PreferredPosition ≈ 0.0 (always at start)
// Token [3] has low PositionEntropy, PreferredPosition ≈ 1.0 (always at end)
```

### `PositionalToken<T>` / `PositionProfile<T>`

| 属性 | 说明 |
|------|------|
| `PositionalToken.Token` | token 序列 |
| `PositionalToken.PositionEntropy` | 位置分布熵（越低越刻板） |
| `PositionalToken.PreferredPosition` | 最常出现的位置 (0.0–1.0) |
| `PositionalToken.PositionHistogram` | 归一化位置直方图 |
| `PositionProfile.GlobalPositionEntropy` | 每个位置 bin 的全局熵 |

---

## 什么时候用什么工具

### 按分析目标选择

| 你想知道 | 用这个 | 原理 |
|----------|--------|------|
| 数据是加密的还是压缩的？ | **滑动熵 + 频谱熵** | 加密数据熵值≈8.0 且 β≈0；纯文本/结构化数据有更低的熵 |
| 有没有周期性的结构？ | **自相关 + 频谱熵 (1/f)** | 自相关找精确周期（记录/结构宽度）；1/f β 区分噪声类型 |
| 高频重复模式有哪些？ | **BPE 分词** | 按频率迭代合并且靠前的合并对 → 统计热度排序 |
| 重复片段从哪里来？ | **LZ77** | 回溯匹配位置的距离 → 区分局部/全局冗余 |
| 可以拆成哪些基础构件？ | **LZ78** | 增长式短语字典 → 层级化的短语词汇表 |
| 字节之间有什么关联？ | **PMI** | 滑动窗口共现统计 → 正 PMI 表示"常常一起出现" |
| 词长/结构深度有多大？ | **条件熵曲线** | H(n|n-1) 的拐点 → 自然"词"边界 |
| 序列是否符合幂律？ | **n-gram Zipf** | α 和 R² → 强幂律暗示语言或序列化结构 |
| 数据是否有序？ | **排列熵** | 序数模式 → 对绝对值偏移不敏感 |
| 有填充或稀疏区域吗？ | **游程分析** | 长游程 → 常量填充 |
| 相邻值差异大吗？ | **差分分析** | Δ 分布 → 小值聚集=有序结构，均匀=随机 |
| 符号分布均匀吗？ | **符合指数** | IC → 结构化数据偏高，随机≈1/256≈0.004 |
| 两段数据是否同源？ | **编辑距离 + 序列差异** | 有界 Levenshtein → 相似度；FindDifferences → 差异定位 |

### 三种重复模式检测工具对比

| 维度 | BPE | LZ78 | LZ77 |
|------|-----|------|------|
| 输出 | Token ID 序列 | 短语字典 + 解析序列 | (距离, 长度) 序列 |
| 重复检测原理 | 统计频率：高频 pair 逐步合并 | 位置贪婪：前缀匹配时扩展短语 | 滑动窗口：回溯最长的先前出现 |
| 核心问题 | "哪些字节模式最频繁共现？" | "序列可以拆成哪些基础构件？" | "每段重复最早在哪里出现？" |
| 距离感知 | 否，只看全局频率 | 否，短语是抽象的 | **是**，distance 可追溯原始位置 |
| 层级结构 | 隐式（vocab token 由子 token 构成） | **显式**（短语由更短的短语构成） | 无 |
| 匹配长度 | 渐进增长（受 vocab 控制） | 渐进增长（受字典限制） | **无限制**（窗口内任意长度） |
| 适合场景 | 发现高频 token pair、去 tokenize 数据 | 结构分析、构建"二进制语言"词典 | 填充检测、冗余来源定位、长重复搜索 |
| CLI 命令 | `bintool bpe-tokenize` | `bintool lz-parse --mode lz78` | `bintool lz-parse --mode lz77` |

**组合使用**：三者对同一文件的分析结果相互印证。

- 如果一个模式在 BPE 中高频、在 LZ78 中是长短语、在 LZ77 中是短距离匹配 → 局部热点（如频繁出现的指令序列）
- 如果一个模式 BPE 低频但 LZ77 长距离匹配 → 远距离结构复制（如 .text 和 .rdata 间的重复）
- 如果 LZ77 显示 `dist=1` 的超长匹配（数百字节）→ 常量填充或零区域

### 信号类型速查

| 信号特征 | 熵值 | 频谱 β | 排列熵 | n-gram Zipf | 推荐首选工具 |
|----------|------|--------|--------|-------------|-------------|
| 加密/压缩数据 | ~8.0 | ≈0 | ~1.0 | 无幂律 | 熵值 + 频谱熵 |
| 机器码 (x86/ARM) | 5.5-7.5 | ≈1.0 | 0.6-0.9 | 弱幂律 | PMI + 自相关 |
| 文本/标记语言 | 4.0-6.0 | ≈1.0 | 0.4-0.7 | 强幂律 | n-gram + PMI |
| 序列化结构 (Protobuf) | 5.0-7.0 | ≈0.5 | 0.5-0.8 | 中幂律 | BPE + 滑动熵 |
| 纯填充 (0x00/0xFF) | ~0 | — | — | — | 游程分析 |
| DNA 序列 | 1.5-2.5 | — | — | 极强幂律 | n-gram + PMI (DNA 预设) |
| 位图/像素数据 | 3.0-6.0 | ≈1.5-2.0 | — | — | 自相关 + 频谱熵 |

### 工具链示例

**场景一：判断未知数据的性质**

```
bintool entropy --file unknown.bin
bintool auto-correlation --file unknown.bin --max-lag 128
bintool spectral-entropy --file unknown.bin
```

熵值 ~8.0 + 自相关无峰 + β≈0 → 加密数据。熵值 ~6.0 + 自相关有规则峰 → 结构化二进制。

**场景二：分析二进制文件内部结构**

```
bintool lz-parse --file unknown.bin --mode lz77 -l 65536
bintool lz-parse --file unknown.bin --mode lz78 -l 65536
bintool bpe-tokenize --file unknown.bin --vocab-size 256 -l 65536
```

LZ77 给出距离分布（判断局部/全局冗余比例），LZ78 给出短语长度谱（判断结构深度），BPE 给出最热门 token pair（判断核心模式）。

**场景三：检测文件格式边界**

```
bintool entropy --file unknown.bin --sliding --window 256 --step 64 -v
bintool ks-boundary --file unknown.bin --window 256
bintool n-gram-zipf --file unknown.bin --max-n 4 -l 4096
```

滑动熵找到突变点（格式切换），KS 边界检测验证分布变化，n-gram 判断各区段幂律特征是否一致（格式是否统一）。

---

## Ncd

### `Ncd.Compute<T>(ReadOnlySpan<T>, ReadOnlySpan<T>) → double`

基于 **raw DEFLATE**（LZ77+Huffman，无外壳）压缩大小的归一化压缩距离（字节数据快速路径，泛型类型回退 LZ78 短语计数）。NCD(x,y) = (C(xy) - min(C(x), C(y))) / max(C(x), C(y))。返回 0（相同）到 ~1（无关），>1 表示互补。

```csharp
byte[] a = [1, 2, 3, 1, 2, 3];
byte[] b = [1, 2, 3, 4, 5, 6];
double d = Ncd.Compute<byte>(a, b); // 0.3~0.5
```

**为什么是 DEFLATE 而非 Brotli/zlib？** NCD 依赖压缩器的**跨序列匹配敏感度**：xy 拼接后从 x 复用的越多，C(xy) 相对 C(x)+C(y) 缩得越多。raw DEFLATE 是纯 LZ77，匹配敏感度最高且近似对称（满足"正规压缩器"假设）；Brotli 的上下文建模反而压制跨匹配（实测跨段节省仅 DEFLATE 的 1/5），让 NCD 饱和到 ~1.0。NCD 的有效范围是**近似重复/变体**（<10% 差异）；中度分化序列改用 [KmerComposition](#kmercomposition)。

**注意**：压缩器是近似正规的（approximate normal compressor），NCD(x,x) 对小序列可能 > 0。对于足够长的重复序列，NCD(x,x) → 0。

### `Ncd.DistanceMatrix<T>(T[][]) → double[,]`

多序列成对 NCD 距离矩阵（预计算各序列压缩大小，对上三角并行）。

---

## KmerComposition

免对齐（alignment-free）序列距离：每条序列归一化为 k-mer 频率分布（概率向量），再算分布间距离。对**中度分化序列**（10-50% 差异）的区分度远高于 NCD（NCD 在此区间饱和），且不受序列长度偏差影响。适用于免比对系统发育、序列家族聚类。

### `KmerComposition.Profile<T>(ReadOnlySpan<T>, int k) → Dictionary<ulong, double>`

归一化 k-mer 频率分布（hash(k-mer) → 概率，和为 1）。

### `KmerComposition.JensenShannon<T>(a, b, int k = 5) → double`

Jensen-Shannon 距离（0=组成相同，1=完全不相交）。对称、有界、无需平滑。FFP（Feature Frequency Profile）方法的核心。

### `KmerComposition.Cosine<T>(a, b, int k = 5) → double`

余弦距离（1 − 余弦相似度）。长度不变（构造上）。CVTree 方法的核心。

```csharp
double js  = KmerComposition.JensenShannon<byte>(seqA, seqB, k: 5);
double cos = KmerComposition.Cosine<byte>(seqA, seqB, k: 5);
```

### `KmerComposition.DistanceMatrix<T>(T[][], int k = 5, string metric = "js") → double[,]`

并行成对距离矩阵。`metric` 选 `"js"`（默认）或 `"cos"`。配合 [FormatPhylogeny](#formatphylogeny) 建树。

**实测**（HIV-1 / FIV / HIV-2，50% 分化基因组）：NCD 区分度仅 2% 且树拓扑错（长度偏差）；k-mer JS 区分度 5.8%、Cosine 7.4%，两者都给出正确的 `((HIV-1,HIV-2),FIV)` 拓扑。

---

## FormatPhylogeny

### `FormatPhylogeny.BuildTree(double[,] distanceMatrix, string[] labels) → PhylogenyNode`

UPGMA（非加权算术平均成对分组法）聚类。从距离矩阵构建二叉树。

### `FormatPhylogeny.ToNewick(PhylogenyNode) → string`

Newick 格式输出，兼容 FigTree、iTOL 等系统发育树可视化工具。

```csharp
var matrix = new double[,] { { 0, 0.3, 0.8 }, { 0.3, 0, 0.7 }, { 0.8, 0.7, 0 } };
var tree = FormatPhylogeny.BuildTree(matrix, ["A", "B", "C"]);
string newick = FormatPhylogeny.ToNewick(tree);
// ((A:0.000000,B:0.000000):0.150000,C:0.000000):0.350000;
```

### `PhylogenyNode` 类

| 属性 | 类型 | 说明 |
|------|------|------|
| `Label` | `string?` | 叶节点标签 |
| `BranchLength` | `double` | 分支长度（UPGMA 合并距离的一半） |
| `Children` | `List<PhylogenyNode>` | 子节点 |
| `IsLeaf` | `bool` | 无子节点 |

---

## DictionaryAnalysis

### `DictionaryAnalysis.CompressRatio<T>(LzResult<T>) → double`

短语数 / 解析步数之比。越低表示压缩越好。

### `DictionaryAnalysis.PhraseLengthDistribution<T>(LzResult<T>) → int[]`

短语长度直方图。索引 = 长度，值 = 计数。

### `DictionaryAnalysis.PhraseFrequencies<T>(LzResult<T>) → int[]`

每个短语在解析序列中被引用的次数。

### `DictionaryAnalysis.IntersectBpe<T>(LzResult<T>, BpeResult<T>) → List<(int, int, int)>`

LZ 短语与 BPE token 的交叉匹配。返回 (PhraseId, TokenId, OverlapLength) 三元组。

---

## 设计约定

- **Span 进，Span 出**：所有方法接受 `ReadOnlySpan<T>`，不分配堆内存（返回集合除外）
- **无 I/O**：库不读文件，由调用方负责数据加载
- **无外部依赖**：当前仅依赖 BCL（.NET 10）
- **泛型优先**：核心算法支持任意 `T : IEquatable<T>`，`byte` 单独做性能特化
