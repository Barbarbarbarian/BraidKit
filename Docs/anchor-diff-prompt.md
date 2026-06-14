# 锚点对齐差异分析（Anchor-based Diff）— 实现需求

## 背景

BinToolkit 和 BraidKit 共享算法库 Sequentia。当前的序列差异比较工具（`Sequentia/Core/SequenceDiff.cs` + `BinToolkit/src/Search/BinaryComparer.cs`）使用**纯逐位置比较**——逐字节/逐碱基对比，不处理插入/缺失（indel）。

这在"同一二进制的两个 build、只在几个 offset 上 patch 了字节"的场景下工作正常。但在以下场景**失效**：

- **生物序列比较**：序列中部一个 1kb 的 indel（缺失/插入）会让后半段所有位点的逐位置比较全部错移——原本 96% 一致的后半段在逐位置比较中匹配率暴跌至接近随机（~25%）。
- **不同版本的二进制**（新增/删除了函数或段）：同样导致 offset 全移。
- **恶意软件变体对比**（packer 插入 stub）：同上。

需要一个新的差异分析算法，正确处理 indel，对两个域（二进制 + 生物）都有效。

## 目标

在 Sequentia 中实现 **锚点对齐差异分析**（`AnchorDiff`），作为 `SequenceDiff` 的替代/升级。

## 算法设计：三步

### Step 1: 找锚点（Rolling-hash 主路径）

使用 **rolling-hash** 找两个序列之间的**精确匹配种子**，然后扩展为锚点。

选择 rolling-hash 而非 SA+LCP 的理由：
- 两序列公共子串查找，rolling-hash 是 O(n)、零歧义、无重叠子串爆炸问题。
- SA+LCP 需要"双序列广义后缀数组"（拼接 + 分隔符），构造比单序列复杂，且会吐出大量重叠的极大公共子串，必须额外做非重叠过滤才能进 chaining。
- rolling-hash 已有成熟先例：bsdiff、xdelta、rsync。
- SA+LCP 留作未来可选优化。

算法：
1. 对序列 B 的每个 k-窗口（默认 k=16）计算 rolling hash，存入 `Dictionary<long, List<int>>`（hash → B 中的位置列表）。
2. 在序列 A 上滑动同尺寸窗口，命中即为 **seed**。
3. 对每个 seed 验证实际字节匹配（排除 hash 碰撞），然后向左右**贪心扩展**（走路直到不匹配），得到完整锚点。
4. 去重：保留非重叠的最长锚点。

### Step 2: 锚点链

把锚点按"在 A 中的位置"和"在 B 中的位置"排序。找**最长递增子序列（LIS）**——按 A 的位置递增，同时 B 的位置也递增。这条链就是两个序列的**对齐骨架**。

标准 LIS 算法，O(n log n)。锚点数量通常远小于序列长度，速度不是问题。

### Step 3: 分类间隙

两个相邻锚点之间，A 的间隙长 `aGap = aStart_next - aEnd_prev - 1`，B 的间隙长 `bGap = bStart_next - bEnd_prev - 1`。

**间隙分类规则**：

| 条件 | 分类 |
|------|------|
| aGap == 0, bGap == 0 | 无间隙（两锚点相邻） |
| aGap == 0, bGap > 0 | **Insert**（B 多出 bGap 字节） |
| aGap > 0, bGap == 0 | **Delete**（A 多出 aGap 字节） |
| aGap == bGap > 0 | **Replace**（逐位置比较 aGap 字节，统计 mismatch 数） |
| aGap ≠ bGap, 都 > 0 | **混合间隙**，拆为两段（见下） |

**混合间隙拆分规则**（V1 贪心左对齐，不做 gap 内 DP）：
1. 对公共长度部分 `commonLen = min(aGap, bGap)` 逐位置比较 → 不匹配的计入 Replace 的 mismatch 数。
2. 长度差 `|aGap - bGap|` 部分：A 多出算 **Delete**，B 多出算 **Insert**。
3. 输出为一个 Replace 段（长 commonLen）+ 一个 Delete 或 Insert 段（长 |aGap - bGap|）。

示例：A 间隙 35bp、B 间隙 5bp → Replace(5bp, 3 mismatches) + Delete(30bp)。

## 关键定义：Overall Identity

**Overall identity = matched / (matched + mismatched)**

- 分子 = 所有 Match 段的长度之和
- 分母 = 所有 Match 段长度 + 所有 Replace 段长度
- **不含** Insert/Delete 的长度（这些是未对齐区域，不计入分母）

这与冠状病毒文献中报告的"96% nucleotide identity"口径一致（例如 SARS-CoV-2 vs RaTG13 的 96% 是 aligned positions 内的匹配率，不含 indel）。

额外报告 `IndelBases`（所有 Insert + Delete 段长度之和），让用户自行判断含/不含 indel 的 identity。

## 输出格式

```
=== Anchor Diff Report ===
A: file_a.bin (29,903 bytes)
B: file_b.bin (29,855 bytes)

Overall identity: 96.2% (over aligned regions)
Anchors found: 1,247
Total aligned: 28,701 bytes
Indel bytes: 52 (12 inserted + 40 deleted)

  Type      A Range          B Range          Identity  Detail
  -------   ---------------  ---------------  --------  ------
  Match     1 - 22577        1 - 22577        100.0%    (22,577 bp)
  Replace   22578 - 22591    22578 - 22591    85.7%     (14 bp, 2 substitutions)
  Insert    —                22592 - 22603     —        (12 bp inserted)
  Match     22592 - 29867    22604 - 29879     99.9%    (7,276 bp)
  Delete    29868 - 29903    —                 —        (36 bp deleted)
```

## API 设计

```csharp
// Sequentia/Core/AnchorDiff.cs
namespace Sequentia.Core;

public record DiffSegment(
    DiffType Type,        // Match / Replace / Insert / Delete
    long AStart, long AEnd,   // 在 A 中的范围（Insert 时 AStart=AEnd=插入点）
    long BStart, long BEnd,   // 在 B 中的范围（Delete 时 BStart=BEnd=删除点）
    int Length,
    int Mismatches,       // 仅 Replace: 不匹配的字节数
    double Identity);     // 仅 Match/Replace: 匹配率

public enum DiffType { Match, Replace, Insert, Delete }

public record AnchorDiffResult(
    long ALength, long BLength,
    double OverallIdentity,     // matched / (matched + mismatched)，不含 indel
    long AlignedLength,        // matched + mismatched
    long IndelBytes,           // inserted + deleted
    int AnchorCount,
    List<DiffSegment> Segments);

public static class AnchorDiff
{
    /// <param name="minAnchorLength">锚点最小长度（默认 16）</param>
    public static AnchorDiffResult Compare<T>(
        ReadOnlySpan<T> a, ReadOnlySpan<T> b, int minAnchorLength = 16)
        where T : IEquatable<T>;
}
```

## 集成点

### Sequentia（核心实现）
- 新增 `Sequentia/Core/AnchorDiff.cs`
- 保留 `SequenceDiff.cs`（作为简单逐位置比较的快速路径，供仍需要它的场景使用）

### BinToolkit
- `BinaryComparer.Compare` 内部改用 `AnchorDiff.Compare`（或新增 `BinaryComparer.CompareDetailed`）
- CLI `compare` 命令输出从"逐字节差异 hex dump"升级为"锚点差异报告"
- 可选：增加 `--simple` 标志回退到旧的逐位置比较

### BraidKit（当同步 Sequentia 后）
- `SequenceDiffAnalyzer.Analyze` 改用 `AnchorDiff.Compare`
- CLI `seq-diff` 输出升级

## 测试用例

1. **SARS-CoV-2 vs RaTG13**（29.9kb 基因组，96% identity）：
   - 期望：overall identity ~96%，显示少量 Replace + 少量 Insert/Delete
   - 关键验证：furin 位点区域显示为 Insert（~12bp）

2. **同一序列 + 单点突变**（精确控制）：
   - 构造 1000bp 序列，在第 500 位改 1 个碱基
   - 期望：1 个 Replace（1bp），identity 99.9%

3. **同一序列 + 插入**：
   - 构造 1000bp 序列，在第 500 位插入 20bp
   - 期望：1 个 Insert（20bp），前后各 1 个 Match（500bp），identity 100%

4. **完全不同的序列**：
   - 两个随机序列
   - 期望：identity ~0%，无锚点或极短锚点

5. **同一序列**（identical）：
   - 期望：1 个 Match（全长），identity 100%，无 Insert/Delete/Replace

6. **混合间隙**（Replace + Delete 组合）：
   - 构造 1000bp 序列 A，构造 B：在中段（位置 500 附近）删 30bp + 改 5bp
   - 期望：中段输出 Replace(5bp, 含 mismatch) + Delete(30bp)，前后各 Match 段
   - 验证 mixed-gap 拆分规则：公共长度逐位比，长度差归 Delete

## 约束

- .NET 10，C# 13
- Sequentia 零外部依赖（纯 BCL）
- 泛型 `AnchorDiff.Compare<T> where T : IEquatable<T>`（支持 byte 和其他类型）
- 对 30kb 序列在 < 1 秒内完成
- 不使用 `Math.Random` / `Date.Now`（Sequentia 的约束）

## 不做

- 不做全动态规划比对（Needleman-Wunsch）——O(n²) 对 30kb 太慢
- 不做替换矩阵/进化模型——那是系统发育的事
- 不做序列组装/拼接——只比较两个已有序列

## Sequentia 共享机制

Sequentia 是 BinToolkit 仓库内的实际文件。BraidKit 通过 `sync-sequentia.sh` 同步。修改 Sequentia 代码只需在 BinToolkit 仓库改，然后运行 `./sync-sequentia.sh` 同步到 BraidKit，两个仓库分别提交。
