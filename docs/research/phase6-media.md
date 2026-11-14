# P6-MEDIA 验收记录（2026-11-14）

## 交付范围

- WAV/OGG/MIDI 渐进 PCM、独立 voice 窗口、头部/事件表时长、播放时钟、取消、seek/循环/暂停/fade、动态 PCM 计费与欠载计数。
- 可选 ffmpeg/ffprobe 后端、WMA/MP3、MPEG-1/MPEG-2/AVI/WMV/ASF 视频及音轨；Movie/MediaPlay/属性/完成事件、overlay 模拟、场景呈现和播放器快照接线。
- `.lft` v100 解析、按内部名/字号/样式注册、排版与 GPU 覆盖率绘制；原生格式和查找 key 的 IDA 证据，合成夹具测试。
- 设计见 `design/audio.md`、`design/video.md`、`formats/lft.md`；实机实验 MEDIA-M1/2/3 在 video 文档末尾。

已先后合入 `main@7690093`（P5-SAVEFLOW）和 `main@51db8da`（P6-FUNC），最终代码保留完整 `PlayerSystemHost` 和新增视频宿主。
呈现分派仅局部加入 Movie 分支及 overlay 尾层，方便后续 P6-VISUAL 合并。

## 最终构建与回归

| 检查 | 结果 | `tmp/p6-media/` 证据 |
| --- | --- | --- |
| `dotnet build -m:1` / `dotnet build -c Release -m:1` | 均 0 警告、0 错误 | `build-debug.log`、`build-release.log` |
| `dotnet test --no-build`：三资源变量、GPU、SoundFont、生成媒体和 LGPL 后端 | **899 通过、0 失败、0 跳过；199.026 秒** | `test-all-final.log`、`tests-all-final/` |
| 同命令：清除三资源变量、GPU、SoundFont、测试媒体和后端变量 | **802 通过、0 失败、97 跳过；3.872 秒** | `test-no-resources-final.log`、`tests-no-resources-final/` |
| `build/run-scenarios.ps1 ... -Coverage` | **12/12，通过全部重启阶段，0 watchdog** | `scenarios/suite.json` 和逐阶段报告/截图 |
| `git diff --check` | 通过 | 本分支工作树检查 |

测试没有依赖系统 Temp 作为证据根；最终执行同时设置 `LM_TEST_OUTPUT`、`LM_EVIDENCE_DIR` 和工作区内 TEMP/TMP。
对未安装 ffmpeg 的机器，外部媒体门控测试自动跳过，缺后端降级测试仍执行。

## 15 分钟复测

`build/perf-soak.ps1 -Seconds 900` 同时运行样例从头、样例 slot 2、官方 mes-control，全部 hidden、真实音频、带播放/墙钟/进程超时。
三个进程退出码均 0，无 watchdog。证据 `tmp/p6-media/soak/` 和 `soak-audio-summary.json`。
运行版本 `59971c2` 已包含 main 7690093；后续 WAV 同管线接入和每 voice 32 KiB seek 缓冲计费不改变本轮样例 OGG/MIDI 算法。
测量期间本任务不运行构建或测试；后续与新 main 的验证单独执行。

| 入口 | 页完成数 | 最大帧 ms | PCM 采样峰值 bytes | 最终欠载输出帧 |
| --- | ---: | ---: | ---: | ---: |
| 样例从头 | 1075 | 410.50 | 903700 | **0** |
| 样例 slot 2 | 1075 | 337.16 | 863744 | **72000** |
| mes-control | 526 | 298.83 | 1064552 | **0** |

没有记录到 >100ms 的音频解码操作或由音频解码主导的 >100ms 帧。主线程不再进行整曲 MIDI 合成。
日志只把操作挂在 startup / >50ms stall 上，因此不把记录中最大的 26.65/30.90/37.09ms 当作全部短帧解码的精确分布。
mes-control 有一帧 104.64ms 同时加载 WAV，WAV 仅 **2.97ms**，VM 总计 103.76ms；这是其余 VM 工作的长帧，不能归因于 WAV 解码。
从头最大帧 410.50ms 位于 VM 阶段，无媒体操作；剩余 VM/字体/驱动长帧没有在本任务被归零。

深层槽启动恢复音频位置的前取欠载共 **1.5 秒输出时钟**，首次采样后不再增长。
这是为逐样本重建 MIDI 合成历史选择从头 seek 的代价；主循环未为它阻塞，位置/时长继续准确。
它是已知取舍，不宣称任意远 seek 也无缺音。未来若要降低该延迟，需要可验证的合成器状态检查点。

P5-SAVEFLOW 改变循环让帧后，相同墙钟经过的内容不同；本轮不与 P5-PERF 的旧 Core 页数/内存直接相减。
本轮三个入口私有字节末段均值分别为 586.95 / 487.84 / 508.69 MiB，后半程斜率 +0.13 / +0.67 / +0.37 MiB/分钟；
这是 15 分钟观察值，不外推为数小时的硬内存上限。

## trace 与存档

基线 CLI 在本 worktree 临时恢复 **main 51db8da 的 src** 构建到 `tmp/p6-media/baseline-cli/`，随后恢复分支、重新构建。
没有构建其它任务的 worktree。两边相同命令：

```text
trace <隔离样例 Game.exe> --steps 1000000 --time-ms 600000 --fast --show-text --events --save-at 100000 --save-dir <独立目录>
```

仅排除 `performance` 墙钟统计行后，**11,732 行完全一致**。两边均 1,000,000 步、106 页、虚拟 63,680ms。
第 100,000 步 fresh-VM 保存/加载指纹相同：

```text
6c0dfef8ef0425fb2dc339691a57f488274367cbc401800f7df0621d378e96d7
```

证据 `trace-baseline.log`、`trace-media.log`、`trace-comparison.json`。使用新 main 的基准，不沿用旧 P5-PERF 指纹。

## 媒体与字体验证

本地 MediaCoder ffmpeg 仅用于生成 3 秒测试源；播放后端使用另行下载的 BtbN LGPL v3 shared 构建。
`build/generate-media.ps1` 可复现；生成源、解码器、截图均未入库。
后端版本 `N-128889-g88c46fce27-20261113`，ZIP SHA-256 为
`94c6927e542e657805b3a93a6ee5c1d40e623de590dcc0b10d276909aaaae975`，完整配置在 `ffmpeg-version.txt`。

- 外部格式测试七项均解出非静音 PCM；检查长度、250ms 消费位置、暂停、1.5s seek 后位置。
- 五格式隐藏 Player 截取首帧/1秒帧，断言画面变化、视频帧时间不晚于音频位置且落后不超过 34ms；暂停/末帧保持。
- WMA 通过真实 Raylib 音频输出消费，暂停位置不动、到容器时长结束；首个进程启动欠载明确记录，没有把它冒充“首音零延迟”。
- `.lft` 使用静态证据构造的 ASCII/CP932 双字节、3像素宽带行填充、负 bearing、三种灰阶夹具；隐藏窗口逐像素检查通过。
  安装包静态解出后也没有真实 `.lft`，灰阶范围/行方向/复杂基线仍待 MEDIA-M3，不能据合成测试宣称完整视觉兼容。

最终 WMA 设备记录：暂停 500ms、结束 3030ms、墙钟 3124ms（含 100ms 人工暂停）、欠载 2400 帧即 50ms。
五格式 1 秒检查点的混音时钟和 CFR 帧索引时间均为 1000ms；例如 WMV 截图内源时间码为 0.967s，处于 30fps 重采样的一帧范围。
这不是原始 demux PTS 或真实听觉同步证明，保留 MEDIA-M2 实验。

## 执行环境与偏差

最终资源测试使用 `LM_SAMPLE_GAME=tmp/p6-media/resources/game` 的原样副本，避免 kit 测试派生文件写到语料目录。
其它资源变量和 SoundFont 指向指定只读原路径；新增 `LM_TEST_MEDIA` 与 `LM_FFMPEG` 指向本任务临时目录。

发现已有 `ControlIntegrationTests` 的独立 `Evidence` 默认值仍是系统 TEMP 的 `lmplayer-controls`，
初轮未设置 `LM_EVIDENCE_DIR`，因此该组测试把截图/派生存档写到了工作区外。发现后停止正在进行的重复轮，
把默认值改为共用 `TestArtifacts`，并显式设置 `LM_TEST_OUTPUT`、`LM_EVIDENCE_DIR`、TEMP/TMP 后重跑。
没有继续在工作区外修改或清理这些初轮文件；最终交付证据采用工作区内的重跑结果。

全量首轮另发现五个视频测试因诊断时间戳 `30*(1000/30)` 得到 `1000.0000000000001` 而失败；
已改为 `30*1000/30` 的有理计算顺序，保持原精度断言，七项视频/字体/输出测试复验通过。
未运行原版游戏、安装程序或桌面自动化。IDA 仅使用分配的两个媒体路径，均已保存。
