# H5N1 大流行风险 — 序列标志物评估报告

报告日期: 2026-06-13
分析工具: BraidKit (locate, validate-mutation, search --translate, report, cBioPortal)
分析序列: 3 条 H5N1 (人/牛/禽) + 1 条 2009 H1N1

## 核心结论

**当前 H5N1 离大规模人传人还很远。** 至少缺少 4 个关键突变。

## 关键发现

### PB2 E627K — 最重要的单一标志物

所有检测的 H5N1 分离株均为禽型 E627。2009 年 H1N1 大流行毒株为 K627。

> **更新 (2026-06-14)**: 对更多分离株(6 条 PB2)的扩展筛查发现 **2/6 携带 K627**(MW397110.1、OQ841471.1),详见 [PB2 E627K 筛查报告](h5n1-pb2-adaptation-2026-06-14.md)。本表中 3 条原始分离株仍为 E627,但更大样本中哺乳动物适应型已出现。

| 毒株 | AA627 | 状态 |
|------|:-----:|:----:|
| H5N1 牛 (Texas) | E | 禽型 |
| H5N1 人 (Montana) | E | 禽型 |
| H5N1 禽 (老挝) | E | 禽型 |
| H1N1 人 (2009) | K | 人型 |

### PB2 D701N

所有 H5N1 分离株均为禽型 D701。

### HA 受体结合位点

220-loop 序列 (H5 numbering):
- H5N1 人: T L N Q R L A P K I A
- H5N1 牛: T L N Q R L A P K I A

人类适应所需: Q226L + G228S (H3 numbering)，当前未满足。

### HA 剪切位点

H5N1: REKRRKR↓GLF — 多碱性剪切位点 (HPAI 标志)
H1N1: 单碱性 — 低致病性

## 标志物差距矩阵

| 标志物 | 当前状态 | 人类所需 | 差距 |
|--------|:-------:|:--------:|:----:|
| PB2 E627K | E | K | ❌ |
| PB2 D701N | D | N | ❌ |
| HA RBS (Q226L) | Q-like | L | ❌ |
| HA RBS (G228S) | non-G | S | ❌ |

## 参考文献

- Herfst et al. (2012) Science: 5 mutations enable airborne H5N1 in ferrets
- Imai et al. (2012) Nature: 4 mutations switch H5 HA to human receptor
- Yamayoshi et al. (2014) PLoS Pathogens: comprehensive mutation inventory
