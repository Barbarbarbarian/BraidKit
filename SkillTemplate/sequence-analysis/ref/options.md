# 通用参数

## --cds

自动检测编码区（最长 ORF）。所有单序列工具支持。

```bash
bin/BraidKit translate seq.fasta --cds
bin/BraidKit report seq.fasta --cds
```

环境变量：`BRAIDKIT_CDS=1` 全局开启。

## --frame

阅读框选择（1-based, 1/2/3）。

```bash
bin/BraidKit translate seq.fasta --frame 2
bin/BraidKit codon-usage seq.fasta --frame 1
bin/BraidKit search seq.fasta "pattern" --translate --frame 2
```

环境变量：`BRAIDKIT_FRAME=2` 设置默认阅读框。

## --start / --end

区域选取（1-based, 0=全序列）。

```bash
bin/BraidKit translate seq.fasta --start 100 --end 900
bin/BraidKit report seq.fasta --start 100 --end 900
```

## --organism

指定癌种（cBioPortal 查询时用）。

```bash
bin/BraidKit search-seq cbioportal "TP53" --organism brca
bin/BraidKit search-seq cbioportal "BRAF" --organism skcm
```

支持值：`brca`（乳腺）、`luad`（肺腺）、`lusc`（肺鳞）、`coadread`（结直肠）、`skcm`（黑色素瘤）、`ov`（卵巢）、`prad`（前列腺）、`paad`（胰腺）、`gbm`（脑胶质）等。
