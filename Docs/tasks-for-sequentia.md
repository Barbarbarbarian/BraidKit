# Sequentia 待办任务

以下任务需在 `/Users/zbn/Documents/Dev/BinToolkit/Sequentia` 中实现。

## 项目约束

- 纯 BCL，不引入外部 NuGet 依赖
- `Sequentia/Sequentia.csproj`: .NET 10.0, AllowUnsafeBlocks=false
- 命名空间: `Sequentia.Analysis`（分析算法）, `Sequentia.Core`（数据结构/底层原语）
- 泛型设计 `where T : IEquatable<T>`，不绑定具体数据类型
- 无 I/O，无文件读写——只接受内存数据（`ReadOnlySpan<T>`, `T[]`）

---

## 任务 1: Dot Plot（2D 相似度矩阵）

### 背景

Dot Plot 是经典的序列比较方法：两条序列构建二维矩阵，每个单元格 = 两个滑动窗口的相似度。用途：
- 二进制分析：函数调用模式识别、重复数据块检测
- 生物序列：同源区域检测、串联重复可视化

是通用的符号序列分析工具，放在 Sequentia。

### API 设计

```csharp
// Sequentia/Core/DotPlot.cs

namespace Sequentia.Core;

public class DotPlotCell
{
    public int Row { get; init; }       // 序列 A 的窗口起始位置
    public int Col { get; init; }       // 序列 B 的窗口起始位置
    public double Similarity { get; init; }  // 0.0 ~ 1.0
}

public class DotPlotResult
{
    public DotPlotCell[] Cells { get; init; } = [];
    public int Rows { get; init; }      // 序列 A 分多少个窗口
    public int Cols { get; init; }      // 序列 B 分多少个窗口
    public int WindowSize { get; init; }
    public int StepSize { get; init; }
}

public static class DotPlot
{
    /// <summary>
    /// 计算两条序列的 Dot Plot 相似度矩阵。
    /// </summary>
    /// <param name="seqA">序列 A</param>
    /// <param name="seqB">序列 B（可以和 A 相同，做自比较）</param>
    /// <param name="windowSize">滑动窗口大小</param>
    /// <param name="stepSize">步长（控制输出分辨率）</param>
    public static DotPlotResult Compute<T>(
        ReadOnlySpan<T> seqA,
        ReadOnlySpan<T> seqB,
        int windowSize,
        int stepSize) where T : IEquatable<T>;
}
```

### 算法要求

1. 滑动窗口遍历 seqA（步长 stepSize）× seqB（步长 stepSize）
2. 每个窗口对计算匹配比例：`matched / windowSize`
3. 当窗口超出序列末尾时，用实际重叠长度计算（不填充）
4. 输出扁平化 `DotPlotCell[]`，按 row-major 排列

### 性能要求

- 窗口比较是 O(n*m) 的，但 n*m 是窗口数而非碱基数，可接受
- 无需 FFT 加速（那是全局自相关的做法，Dot Plot 的价值在于局部细节）

### 测试要求

在 `/Users/zbn/Documents/Dev/BinToolkit/tests/BinToolkit.Tests/` 中添加测试：
- 相同序列自比较 → 主对角线全是 1.0
- 完全不同序列 → 所有格 < 0.5
- 包含重复的序列 → 主对角线外出现平行线

---

## 完成后通知

实现完成后，需要在 BraidKit 侧添加：
1. `BraidKit.Core/src/Analysis/DotPlotAnalyzer.cs` — 封装 Sequentia.DotPlot，输出 ASCII art + 数据模式
2. CLI `dot-plot` 命令
3. MCP `DotPlot` tool

BraidKit 项目路径: `/Users/zbn/Documents/Dev/BraidKit`
