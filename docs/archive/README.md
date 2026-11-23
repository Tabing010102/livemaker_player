# 历史文档（不作为现行说明）

这是基线 **`32107b4`（2026-11-23）** 的原始调查与验收记录。它们可能写着当时的“未实现”“当前”“待复测”，后来已被推翻或解决。开发时使用[现行文档索引](../README.md)；只有复查特定来源、历史测量或某轮答卷时才进入这里。

| 需要追溯 | 原件 |
|---|---|
| 某个 COMP 或 D/Q 的当时结论、候选方案与证据 | [原兼容性台账](docs/compatibility.md)、[原决策台账](docs/decisions.md)，按相同编号检索。 |
| 原生地址命名/保存过哪个库；最初如何排除另一种解释 | [原 IDA 地图](docs/research/ida-landmarks.md)、[Q1/Q13](docs/research/ida-q1-q13.md)、[Q2/Q6](docs/research/save-and-cabinet.md)。 |
| Phase 0–5 的实验或验收数字 | [后端 spike](docs/research/phase0-spikes.md)、[P2 VM](docs/research/p2-vm-validation.md)、[P4 语义分册](docs/research/phase4-semantics.md)、[P4 验收](docs/research/phase4-acceptance.md)、[P5 读档](docs/research/phase5-saveflow.md)。 |
| KIT/probe、逐轮原版反馈、RJ035854、F3、通关与媒体验收 | [research 原目录](docs/research/)；`native-kit*`、`native-p6-*`、`p6-step4*` 分别是当次静态调查与实机结果；[verification 原目录](docs/verification/)保留当时的指南、KIT 首批到 KIT6 的验收。 |
| 设计/格式原先的基线、逐文件统计、旧说明截段 | [design 原稿](docs/design/)、[formats 引用与原稿](docs/formats/)、[仓库 README 原段](README-excerpts.md)。 |

`docs/` 保持旧仓库的相对目录。整篇迁移的文件与精简前的原稿不改字节；为使原文链接仍可在独立检出中打开，同时保留它们引用的同版文档、结果模板和[当时的 FFmpeg 锁清单](build/dist/ffmpeg/lock.psd1)。该清单只用于追溯；构建持续使用[仓库里的现行锁](../../build/dist/ffmpeg/lock.psd1)。原文中的 `tmp/`、旧工作树和 `results/` 是当时的工作区/生成物位置，不是可发布资源。

## Run and publish

历史文章指向仓库 README 的此节；当前用户与打包步骤见[主 README：Run and publish](../../README.md#run-and-publish)。
