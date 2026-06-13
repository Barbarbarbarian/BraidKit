# BraidKit — AGENTS.md

## Build & Test

```bash
dotnet build                         # 全量
dotnet test                          # 85 xunit 测试
dotnet publish BraidKit.CLI -c Release -o dist  # AOT 原生单文件
```

CLI 入口：`BraidKit.CLI/src/Program.cs`（System.CommandLine）
输出名 `BraidKit`（非 `BraidKit.CLI`）。

## Sequentia 依赖

Sequentia 是到 `../BinToolkit/Sequentia` 的符号链接，不纳入 git。
`.gitignore` 已排除。修改 Sequentia 内的代码需去 BinToolkit 仓库单独提交。

## 架构要点

- `BraidKit.Core/` — 分析引擎，纯 BCL 无外部 NuGet 依赖
- `BraidKit.CLI/` — 唯一外部 NuGet: `System.CommandLine`
- `BraidKit.MCP/` — MCP Server
- 所有分析器是 `static class`，公共方法返回 `string`（markdown 输出）

## Analyser 模式

```csharp
public static class XxxAnalyzer
{
    // CLI/MCP 调用的入口
    public static string Analyze(string filePath, ..., bool cds = false);

    // 部分工具有直接传 SequenceRecord 的重载
    public static string AnalyzeFromRecord(SequenceRecord record, ...);
}
```

所有读取文件的 analyzer 调用 `SequenceReader.ReadRegion(filePath, start, end, cds)`。

## Frame 编号

- **CLI 参数**：1-based（用户输 `--frame 1/2/3`）
- **内部代码**：0-based（`0/1/2`，对应核苷酸偏移量）
- 转换在 `Program.cs` 的每个 setAction 里：`var frame = parseResult.GetValue(frameOpt) - 1`
- MCP 工具同理：`frame - 1` 后传给 analyzer

## CDS 实现

`SequenceReader.DetectCds(byte[] seq)` 硬编码碱基值：`A=0, T=1, G=3`（Nucleotide enum 成员值）。
最小 CDS 长度硬编码 `MIN_ORF_LEN = 300`（100aa × 3bp）。

`--cds` 对 DNA/RNA 序列生效，Protein 类型跳过。

## 错误处理

```csharp
var err = ErrorResult.ValidateFile(filePath);
if (err is not null) return err;  // file not found / invalid path

try { ... }
catch (Exception ex) { return ErrorResult.FromException(ex); }
```

所有 analyzer 不抛异常，返回错误字符串。

## 翻译

`TranslationTable.Translate(ReadOnlySpan<byte>)` — frame 固定 offset 0，无 frame 参数。
要不同 frame 需先切片序列再传。

`TranslationTable.Standard` 数组 4096 元素，索引：`(b0 << 8) | (b1 << 4) | b2`。

## 测试

- xunit，单项目 `BraidKit.Tests/`
- 85 测试，全部 fast（无集成/网络依赖）
- 覆盖 22 分析器的大部分路径

## Gitignore 注意事项

```gitignore
Samples/
Samples/H5N1_study/
Sequentia/
```

新分析器需更新 `.gitignore` 中的 Sequentia 条目（已存在，无需重复添加）。
