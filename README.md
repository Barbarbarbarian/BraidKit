# BraidKit

遗传物质序列（DNA / RNA / 蛋白质）分析工具包，提供 MCP Server 和 CLI 双接口，支持 AOT 原生编译。

复用 [BinToolkit](../BinToolkit) 的 [Sequentia](../BinToolkit/Sequentia) 序列分析库（通过符号链接），保持两项目算法代码一致。

## 项目结构

```
├── BraidKit.Core/      共享核心逻辑（类库），引用 Sequentia
├── BraidKit.MCP/       MCP Server 入口（stdio 传输）
├── BraidKit.CLI/       命令行入口（System.CommandLine）
├── BraidKit.Tests/     xUnit 测试项目
└── Sequentia -> ../BinToolkit/Sequentia   符号链接，共享序列分析库
```

- **Core** — 业务逻辑层，被 MCP 和 CLI 共同引用
- **MCP** — 通过 Model Context Protocol 向 AI 助手暴露工具，使用 stdio 传输
- **CLI** — 面向用户的命令行界面
- **Tests** — 基于 xUnit 的单元测试
- **Sequentia** — 符号链接至 BinToolkit 的独立序列分析库（后缀数组、BPE、PMI、NCD、FFT、小波、系统发育等）

## 构建

```powershell
dotnet build
```

## 运行测试

```powershell
dotnet test
```

## 发布 AOT 产物

```powershell
# 自动从 Directory.Build.props 读取版本号
.\Publish.ps1

# 手动指定版本号
.\Publish.ps1 -Version 1.0.0
```

脚本会自动检测当前平台（Windows / macOS / Linux），构建 MCP 和 CLI 两个 AOT 原生可执行文件，输出到 `Publish/` 目录。

## MCP Server 配置

在 IDE 的 MCP 客户端（如 Copilot Chat）中添加配置：

```json
{
  "mcpServers": {
    "BraidKit": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["run", "--project", "BraidKit.MCP"]
    }
  }
}
```

## 版本管理

版本号集中在 `Directory.Build.props` 中管理，所有项目共享。修改一处即可同步到构建和发布流程。

## 技术栈

- .NET 10.0
- [ModelContextProtocol](https://www.nuget.org/packages/ModelContextProtocol) 1.1.0
- [System.CommandLine](https://www.nuget.org/packages/System.CommandLine) 3.0.0-preview
- xUnit 2.9.3
- AOT (PublishAot)
