# 数据检索工具

## search-seq

搜索在线序列数据库。

```bash
# NCBI GenBank 搜索基因
bin/BraidKit search-seq ncbi "BRCA1" --organism human --max 10

# cBioPortal 搜索肿瘤突变
bin/BraidKit search-seq cbioportal "TP53" --organism brca --max 10

# UniProt 搜索蛋白质
bin/BraidKit search-seq uniprot "P04637" --max 5

# Ensembl 搜索基因组
bin/BraidKit search-seq ensembl "BRCA2" --organism human --max 10
```

输出：匹配记录的 accession、名称、长度、数据库链接。

## fetch-seq

按 accession ID 下载序列，保存为 FASTA 文件。

```bash
bin/BraidKit fetch-seq ncbi NM_000546  ./output
bin/BraidKit fetch-seq ncbi NC_045512  ./output
bin/BraidKit fetch-seq uniprot P04637  ./output
```

输出：`<accession>.fasta` 文件。

## databases

列出所有可用数据库。

```bash
bin/BraidKit databases
```

当前支持：`ncbi`、`ensembl`、`uniprot`、`cbioportal`。

### 各数据库说明

| 数据库 | 说明 |
|--------|------|
| `ncbi` | NCBI GenBank — 核酸与蛋白质序列 |
| `ensembl` | Ensembl — 基因组序列、转录本、基因注释 |
| `uniprot` | UniProt — 蛋白质序列、功能注释 |
| `cbioportal` | cBioPortal — 肿瘤基因组突变数据（TCGA） |
