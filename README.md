# BraidKit

基因序列分析工具包。提供 CLI 和 MCP Server 双接口，内置 22+ 分析工具。基于 .NET 10 AOT 原生编译。

## 安装

```bash
# 克隆
git clone https://github.com/anomalyco/BraidKit.git
cd BraidKit

# 构建（需要 .NET 10 SDK）
dotnet build

# 发布为单文件 AOT 原生二进制
dotnet publish BraidKit.CLI -c Release -o dist
./dist/BraidKit
```

## 用法

### 快速入门

```bash
# 基础统计
braidkit report  sequence.fasta
braidkit report  sequence.fasta --cds      # 自动检测 CDS

# 翻译
braidkit translate  sequence.fasta --cds
braidkit translate  sequence.fasta --frame 2 --cds

# 互信息
braidkit pmi   sequence.fasta --mode bpe

# 序列比对
braidkit seq-diff  a.fasta -b b.fasta --translate --cds

# 编码区定位
braidkit locate  ha.fasta --aa 339 --cds

# 查找基序
braidkit search  ha.fasta "REKRRKR" --translate --cds

# 系统发育树
braidkit phylogeny  ref.fasta seq1.fasta seq2.fasta
```

### 环境变量

```bash
export BRAIDKIT_CDS=1    # 全局开启 CDS 自动检测
export BRAIDKIT_FRAME=2  # 默认阅读框 2

braidkit translate ha.fasta  # 等同 --frame 2 --cds
braidkit search ha.fasta "REKRRKR" --translate  # 等同 --cds
```

## 功能介绍

| 类别 | 工具 | 说明 |
|------|------|------|
| **组成** | `kmer` | k-mer 频率、熵、Zipf 幂律 |
| | `gc-profile` | GC 含量滑动窗口 |
| | `complement` | 反向互补链 |
| **变异** | `seq-diff` | 两条序列差异检测 |
| | `locate` | 氨基酸→DNA 坐标映射 |
| | `fingerprint` | MD5/SHA256 哈希指纹 |
| **周期性** | `autocorr` | 自相关与周期性检测 |
| | `spectral-entropy` | 频谱熵与 1/f 噪声 |
| | `wavelet` | 小波多分辨率分析 |
| **模式发现** | `pmi` | 逐点互信息（BPE、单/多尺度） |
| | `bpe` | BPE 分词基序发现 |
| | `lz` | LZ 字典重复分析 |
| | `repeats` | 串联重复检测 |
| | `run-length` | 同聚物游程分析 |
| **生物** | `translate` | DNA/RNA→蛋白翻译 |
| | `orf` | 六框开放阅读框扫描 |
| | `codon-usage` | 密码子使用偏倚 |
| | `search` | IUPAC 模式搜索（含翻译搜索） |
| **系统发育** | `ncd` | 归一化压缩距离矩阵 |
| | `phylogeny` | UPGMA 系统发育树（Newick） |
| **综合分析** | `report` | 一键报告（8 行/序列） |

### 在线数据检索

```bash
braidkit search-seq ncbi   "BRCA1" --organism human
braidkit search-seq uniprot "P04637"
braidkit fetch-seq    ncbi   NM_001256799  ./data
```

## 区域选择

所有单序列工具支持 `--start`/`--end` 区域选取和 `--cds` 自动编码区检测：

```bash
# 手动区域
braidkit translate seq.fasta --start 100 --end 900

# 自动 CDS（最长 ORF ≥ 100aa）
braidkit translate seq.fasta --cds
```

`--cds` 自动扫描全部 3 个正向阅读框，选取最长 ATG→Stop 区域并裁剪 UTR。配合 `seq-diff --translate --cds` 可直接比较跨物种蛋白。

## 架构

```
BraidKit.CLI/      ← System.CommandLine 前端
BraidKit.MCP/      ← MCP Server 接口
BraidKit.Core/     ← 分析引擎（22 分析器）
Sequentia/ → ../BinToolkit/Sequentia  ← 向量化序列算法库
```

三层分离，Core 零外部依赖（纯 BCL），AOT 原生编译。

## 构建要求

- .NET 10 SDK
- macOS ARM64 / Linux x64
- Sequentia 子模块（`git clone` 后需建立符号链接：`ln -s ../BinToolkit/Sequentia Sequentia`）

## 许可

MIT
