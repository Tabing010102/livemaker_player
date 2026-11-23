# P6-KIT 第一批开发验收（2026-11-14）

## 交付范围与基线

- 分支`p6-kit`已合入`main 86cb698`，包含P5-FIX与P4-ACC2的最终实现。
- 18个菜单实验：11自动、7人工；自动结果51张GAL。REL-M1～M3、P4-ACC重复确认/暂停淡出、
  FIX-VIS-01～03、FIX-SAVE-01及COMP-ACC2-01均已有操作步骤与结果表。
- 原版运行入口为`verification/Run-Native.ps1`，新Player人工入口为`Run-VisiblePlayer.ps1`。
  开发验收执行隐藏Player；采集器只编译、解析脚本，原版/生成EXE未执行，采集器的桌面API未调用。
- 生成物：工作区`tmp/verify-kit/p6-final-acc2/`；样例上下文副本：`tmp/verify-kit/p6-sample-final/`。
  全部日志、截图和比较输出：`tmp/p6-kit/`。这些路径均在仓库外。

## 独立格式与输入检查

`verification/check-kit.py`由uv运行，使用pylivemaker/Pillow独立读取本项目的输出。
`LM_OFFICIAL_DIR`已设置，官方GAL同时与只读来源逐字节对照。

| 构建 | VF条目 | 编译LSB | 合成GAL独立解码 | 原始GAL字节保持 |
|---|---:|---:|---:|---:|
| 主套件 | 61 | 44 | 9 | — |
| focus-continue | 61 | 44 | 9 | — |
| focus-pause | 61 | 44 | 9 | — |
| official-mes-control | 499 | 81 | — | 304 |

- 两份focus脚本/资源一致；LPB仅StopOnDeactive一个字节不同。
- 主LPB目录表1项，官方LPB目录表49项；VF/LSB/LPB均完成独立读取与边界校验。
- pylivemaker不能正确解码部分原始多层Gale的alpha；官方304个GAL的结论仅为字节保持。
- 样例上下文仅复制Game.exe/live.dll；复制前后Game.exe SHA-256相同。
- 证据：`pylivemaker-final-acc2.json`、`generate-final-acc2.log`、`sample-context-final.log`。

## 两轮隐藏Player结果

最终两轮`Run-Player.ps1`输出为`final-acc2-c/`与`final-acc2-d/`，均使用16ms虚拟帧，自动套件使用指定SoundFont。
每轮包含自动套件、trace、5个合成JSON场景、slot14恢复、临时背景冷/暖加载、官方CG/回想/Continue。
所有Player执行均无异常；场景以完成步骤为结束标准，回到菜单后的`Waiting`是正常状态。

| 跨两轮比较 | 比较值 | 图像 | 结果 |
|---|---:|---:|---|
| 全部自动结果 | 10,560 | 51 | 完整且一致 |
| slot14 / slot24 | 916 / 937 | 0 | 完整且一致 |
| 暂停淡出slot25 | 1,158 | 0 | 完整且一致 |
| 重复确认slot26 | 14 | 0 | 完整且一致 |
| 两个focus版本slot27 | 各11 | 0 | 完整且一致 |
| 临时背景保存slot29 | 1,275 | 0 | 完整且一致 |
| 冷/暖加载slot30 | 各1,290 | 各3 | 各自完整且一致 |
| 缺失Movie源slot31 | 47 | 1 | 完整且一致 |

证据：`final-comparison/`内的报告、完整values JSON及解出的PNG；汇总`final-comparison-summary.json`。
`scenario-summary-final.json`汇总执行报告，Player各报告内含coverage，trace另有`trace-coverage.json`。

### 有效观测与已知边界

- slot14保留3个返回帧，两层同名局部值为101/202；slot24读档回调运行，Timer从2推进至5。
  PushVar/PopVar及DBAddField/DBInsert/DBSetInt/DBGetInt仍未实现，因此after_pop=99、DB=0是当前缺口，
  不能把与自己一致的结果当作原生互通通过。
- 冷加载`vk_transient_exists_on_load=0`，显示蓝色底板；暖加载为1，显示新建的洋红NEW MENU图。
  两路都生成加载/清理/剧情恢复三张图，官方v138槽位Continue也完成预期剧情续行。
- 缺失Movie源在Player中保留对象、初始/最终PLAYING=0，条件等待16ms、最终elapsed=5008ms，
  无ONPLAYEND事件；missing-probe.avi资源诊断被保留。这是Player基线，原版需用户实测。
- 自动套件仍报告ParticleNew/FireNew/MemoNew/WaveNew与上述PushVar/DB缺项；粒子/火焰及拖影图用于后续原版对照。
  无绘图宿主的trace还会因mem截图不存在报告对应资源项；Player本身的自动运行没有该项。
- LPB Flag3已由指定IDA会话确认；Player的project离焦策略仍仅读取LPR。两份LPB的真实离焦/音频行为由人工实验判读。
- Win32记录值包含实际客户区/窗口尺寸、DPI、前景、鼠标和光标热点；`Derived*`是推导值。
  渲染器逐帧内部viewport数据、真实IME、DPI迁移、音频听感、转场显示面仍待用户操作。
- `p4_text`数据库已保存至`tmp/ida_save/Game_runtime.exe.i64`。

## 构建与测试

干净重建结果为0警告、0错误（`clean-final.log`、`build-final.log`）。
定向Verification测试5通过、0失败、0跳过；采集器Add-Type编译、四份PowerShell语法及场景/结果JSON解析通过。
主套件、官方构建及样例副本的结果模板均继承自身manifest的KitId；重复帧保留可解析的PNG引用。

| 全量测试配置 | 通过 | 跳过 | 失败 | 时间 | 日志 |
|---|---:|---:|---:|---|---|
| 三个资源变量＋GPU＋SoundFont | 664 | 0 | 0 | 6分10.5秒 | `test-resources-final.log` |
| 清除上述五个门控变量 | 588 | 76 | 0 | 7.1秒 | `test-no-resources-final.log` |

五个门控变量为`LM_SAMPLE_GAME`、`LM_OFFICIAL_DIR`、`LM_SAMPLE_EXTRACT`、`LM_GPU_TESTS`、`LM_SOUNDFONT`；
资源路径使用工作区样例、官方解包树、pylivemaker解包树，GPU=1，SoundFont为`tmp/soundfonts/GeneralUser-GS-1.471.sf2`。
两次测试均设置`LM_TEST_OUTPUT`与`LM_EVIDENCE_DIR`到各自`tmp/p6-kit/tests-*-final/`。

用户操作入口与回传清单见[README.md](README.md)，结果模板为[results-template.json](results-template.json)。
