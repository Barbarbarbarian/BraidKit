# BraidKit

基因序列分析工具包。提供 CLI 和 MCP Server 双接口，内置 23+ 分析工具。基于 .NET 10 AOT 原生编译。

## 安装

```bash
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
braidkit report  sequence.fasta --cds

# 翻译
braidkit translate  sequence.fasta --frame 2 --cds

# 分析工具
braidkit ncd  seq1.fasta seq2.fasta seq3.fasta
braidkit pmi  sequence.fasta --mode bpe
braidkit seq-diff  a.fasta -b b.fasta --translate --cds

# 生物信息
braidkit locate  ha.fasta --aa 339 --cds
braidkit search  ha.fasta "REKRRKR" --translate --cds

# 突变验证（肿瘤基因）
braidkit validate-mutation  tp53.fasta --pos 666 --ref G --alt A --cds --start 143
```

### 环境变量

```bash
export BRAIDKIT_CDS=1    # 全局开启 CDS 自动检测
export BRAIDKIT_FRAME=2  # 默认阅读框 2

braidkit translate ha.fasta  # 等同 --frame 2 --cds
```

## 功能介绍

| 类别 | 工具 | 说明 |
|------|------|------|
| **组成** | `kmer` | k-mer 频率、熵、Zipf 幂律 |
| | `gc-profile` | GC 含量滑动窗口 |
| | `complement` | 反向互补链 |
| **变异** | `validate-mutation` | 突变编码状态验证（肿瘤基因注释质控） |
| | `seq-diff` | 两条序列差异检测（含蛋白级 --translate） |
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
| **系统发育** | `ncd` | 归一化压缩距离矩阵（Brotli 压缩） |
| | `phylogeny` | UPGMA 系统发育树（Newick） |
| **综合分析** | `report` | 一键报告（8 行/序列） |

## 架构

```
BraidKit.CLI/      ← System.CommandLine 前端
BraidKit.MCP/      ← MCP Server 接口
BraidKit.Core/     ← 分析引擎（23 分析器）
Sequentia/         ← 向量化序列算法库（Brotli NCD、后缀数组等）
```

三层分离，Core 零外部依赖（纯 BCL），AOT 原生编译。

## 构建要求

- .NET 10 SDK
- macOS ARM64 / Linux x64
- `dotnet build` 即可，Sequentia 已纳入版本控制（无需额外配置）

## 致谢

BraidKit 依赖以下公共数据资源，它们的持续运营由全球纳税人和资助机构共同支持：

- **NCBI** (GenBank、RefSeq) — 美国国立生物技术信息中心，由美国国家医学图书馆资助
- **Ensembl** — 欧洲生物信息学研究所 (EMBL-EBI) 维护
- **UniProt** — 由欧洲生物信息学研究所、瑞士生物信息学研究所、蛋白质信息资源 (PIR) 联合维护
- **cBioPortal** — 纪念斯隆凯特琳癌症中心、纽约基因组中心等机构维护
- **TCGA** (The Cancer Genome Atlas) — 由美国国家癌症研究所 (NCI) 和国家人类基因组研究所 (NHGRI) 资助

BraidKit 本身是研究工具，而非数据来源。上述数据库才是真正的知识提供者。

## 许可

MIT
