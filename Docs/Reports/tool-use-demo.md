# BraidKit as AI Agent Tool-Use Suite

## 场景

AI agent 收到研究问题，自主选择并调用 BraidKit 工具完成序列分析。

```
问题: BRAF V600E 在黑色素瘤中是一个真实的编码突变吗？
```

## 工具链与输出

### Step 1: cBioPortal — 查突变

```
工具: search-seq cbioportal "BRAF" --organism skcm

结果:
  BRAF V600E  — 黑色素瘤 #1 突变
  BRAF V600M
  BRAF V600G
  BRAF K601E
  BRAF G469R
```

Agent 确认 V600E 在真实肿瘤中存在。cBioPortal 返回基因组坐标 `chr17:140453136:A>T`。

### Step 2: fetch-seq — 下载转录本

```
工具: fetch-seq ncbi NM_004333

结果: 下载 BRAF 转录本 (6,459 bp)
```

### Step 3: translate — 查看 CDS

```
工具: translate braf.fasta --cds

结果: 767aa 蛋白, 起始 MAALSGGGGGGAEPGQALFN...
      DFGLATVKS — V600 在激活 loop 中
```

### Step 4: validate-mutation — 验证编码状态

```
工具: validate-mutation braf.fasta --gene BRAF --protein V600E --cds

结果:
  Resolved: BRAF V600E → nt 2025 T>A
  Codon #600 (nt 2024-2026)  GTG→GAG, V→E
  Status: MISSENSE ✅
```

### Step 5: locate — 密码子坐标

```
工具: locate braf.fasta --aa 600 --cds

结果: AA 600: nt 1798-1800, codon GTG → V
      DFGLATVKSRWS — 激活 loop 保守基序
```

### Step 6: report — 转录本概要

```
工具: report braf.fasta --cds

结果:
  Length: 2,301 bp (CDS)
  GC%: 46.2%
  Codon: S(78), L(68), G(56), A(52), P(51)
  ORF: 2301bp, 767aa, MAALS...
```

### Step 7: 多位点比较

```
工具: validate-mutation (同一位点, 多次调用)

  BRAF V600E: MISSENSE (Val→Glu)
  BRAF V600M: MISSENSE (Val→Met)
  BRAF V600G: MISSENSE (Val→Gly)
```

### Step 8: search — 保守基序定位

```
工具: search braf.fasta "DFGL" --translate --cds

结果: AA 594, nt 1780 — V600 紧邻 DFGL 激活基序
      KIGDFGLATVKSRW
           ^^^^
```

## Agent 整合结论

```
BRAF V600E 分析结论:
  1. cBioPortal: 黑色素瘤中确认存在, 是 #1 突变
  2. 转录本: NM_004333 (767aa 蛋白激酶)
  3. V600E: nt 2025 T>A, GTG→GAG, Val→Glu, MISSENSE ✅
  4. 位于 DFGL 激活 loop 中 — 蛋白激酶关键功能域
  5. 同一密码子的其他突变 (V600M/G) 全部正确分类
  6. 临床意义: V600E 是 vemurafenib/dabrafenib 靶点
```

## 调用的工具汇总

| Step | 工具 | 输入 | 输出 |
|------|------|------|------|
| 1 | `search-seq` | cbioportal, BRAF, skcm | 5 个真实突变 |
| 2 | `fetch-seq` | ncbi, NM_004333 | BRAF 转录本 FASTA |
| 3 | `translate` | braf.fasta, --cds | 767aa 蛋白序列 |
| 4 | `validate-mutation` | --gene BRAF --protein V600E | MISSENSE 确认 |
| 5 | `locate` | --aa 600 --cds | 密码子坐标 + 上下文 |
| 6 | `report` | --cds | CDS 概要统计 |
| 7 | `validate-mutation` | V600E/V600M/V600G | 多位点分类对比 |
| 8 | `search` | DFGL, --translate | 激活 loop 定位 |

## 关于 MCP

BraidKit 的 MCP Server (`BraidKit.MCP/`) 注册了所有工具的 MCP 接口。
支持 MCP 协议的 AI agent 可以直接连接调用，无需 CLI 包装。

```python
# 示例: agent 通过 MCP 调用 validate-mutation
# 连接: braidkit-mcp (自动暴露全部工具)
# 调用: validate_mutation(filePath="braf.fasta", gene="BRAF",
#                         proteinChange="V600E", cds=true)
# 返回: { status: "MISSENSE", codon: "GTG→GAG", change: "V→E" }
```
