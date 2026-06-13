# 线粒体遗传密码支持（Phase 2）

## 背景：遗传密码不只有一张

多数生物（人、HIV、TP53、SARS-CoV-2）用**标准码**(NCBI table 1)。但**线粒体**有自己的 DNA 和**不同的码表**——脊椎动物线粒体用 NCBI table 2，与标准码差 4 个密码子：

| 密码子 | 标准码 (table 1) | 脊椎动物线粒体 (table 2) |
|--------|------------------|--------------------------|
| TGA    | Stop             | **Trp**                  |
| AGA    | Arg              | **Stop**                 |
| AGG    | Arg              | **Stop**                 |
| ATA    | Ile              | **Met**                  |

（线粒体有不同的 codepage，是因为基因组小→改码表代价低→"冻结"解除，叠加高突变率独立漂变——不是祖先更早分化。）

用错误码表翻译线粒体基因会**静默出错**：内部 `TGA`(实际是 Trp)被当成 Stop，蛋白被**提前截断**。

## BraidKit 现在怎么做

`--table N` 指定 NCBI 码表；不指定则从 GenBank `/transl_table=` 自动读取，否则默认标准码。码表同时影响**终止密码子识别**(哪些 ORF 被检出)和**翻译产物**。

## 实测：人类线粒体基因组 NC_012920.1

```bash
braidkit fetch-seq ncbi NC_012920.1 Samples/Mito   # 16,569 bp
```

对最长 CDS(ND5 基因)用两张表翻译：

```bash
# 标准码(对线粒体是错的):内部 TGA 误读为 Stop,基因被截断
braidkit translate Samples/Mito/NC_012920.1.fasta --cds --table 1
#   → Length 603 bp / 201 codons,内部 1 个(假的)Stop —— 被截短的片段

# 脊椎动物线粒体码(table 2,正确):TGA=Trp,基因完整翻译
braidkit translate Samples/Mito/NC_012920.1.fasta --cds --table 2
#   → Length 1,821 bp / 607 codons,末端 1 个(真的)Stop —— 完整的 ND5 蛋白
```

**同一基因、同一序列,仅因码表不同:603 bp 截短片段 vs 1,821 bp 完整蛋白。** 这就是"码表选错 = 静默误译"的肉眼可见证据。

## 意义

线粒体基因组学是衰老、神经退行(帕金森/阿尔茨海默)、代谢病、肿瘤研究的核心方向。Phase 2 让 BraidKit **能正确处理线粒体序列**,而不是静默产出错误蛋白——从"理论支持非标准码"变成"已验证的线粒体分析能力"。

## 范围说明
- 已支持:`translate --table`(含 `--cds`)、GenBank `/transl_table=` 自动识别、`OrfFinder` 尊重码表。
- 当前表:`Standard`(1)、`VertebrateMitochondrial`(2);其余 NCBI 表可按需用差分方式快速添加。
- 留待后续:**起始密码子**(table 特化的 GTG/TTG 等替代起始,会改变 ORF 检出范围)、`orf`/`validate-mutation`/`codon-usage`/`report` 命令的 `--table` 选项(基础设施已在 OrfFinder,加选项即可)。
