# P6-KIT4：完整组件属性行与probe v2验收

2026-11-15，分支`p6-kit4`，基于main `8c9c0a6`。证据根为工作区`tmp/p6-kit4/`。
本轮只执行Player及自建ABI/录制stub；原版反馈来自用户权威运行
`tmp/native-probe/probe-8c9c0a6/results-20261115-024723282`。

## 机制与修复

- ImgNew缺`PR_DELAY`位，`191772 → 17D9F4 → 17DA03`在GAL读取前解引用nil，已静态确认。
  Menu缺位会跳过默认setter；确切致不可见字段尚未隔离，不能直接归咎Visible（构造已置true）。
  详见[COMP-KIT4-01](../compatibility.md#comp-kit4-01)及[IDA地标](../research/ida-landmarks.md)。
- 261份样例LSB**所有头部行**的众数，与42份官方XML表众数独立匹配；共24种组件。
  各种版本变体及ScrollbarNew选择48项的理由见[LSC格式](../formats/lsc.md#component-rows)。
  `canonical-mask-survey.json`保存每种变体、频率、名称/hex及24个原始空表达式位置。
- XML/B101–104显式表精确保留；无表源码使用规范集合并保留作者显式扩展。
  启用但未赋值属性写四字节零操作数。旧LSB读取/回写不做规范化。
- VM原有属性应用循环已跳过空值；修复对象/Cabinet的名字特例，避免空`PR_NAME`生成`"0"`。

## 构建、回归与基线

|检查|结果|证据|
|---|---|---|
|Debug / Release构建|0 warnings、0 errors|`build-final.log`、`build-release.log`|
|资源齐全测试|1015/1015通过，0跳过；3m11.863s|`test-final.log`|
|组件专项|55项：24类规范行、24类全属性empty/absent状态、显式表、B101–104及字节证据|`test-components.log`|
|官方源码|172份所有声明表行精确匹配，含未使用行|`LscCorpusTests`，包含于全测|
|样例LSB|261份保持字节相同；测试逐操作检查真实空表达式四字节零|`ComponentMaskTests`，包含于全测|
|kit builder结构|main/cases/focus/official logger和映射覆盖；全部合成行完整|`VerificationTests`，包含于全测|
|6M trace|1117条确定性行相同，只排除performance行|`trace-comparison.json`|
|18场景|18/18通过；冷缓存，6条准备路线；总582.348s|`scenarios/suite.json`、`scenarios/timing.json`|
|Player自动基线|19,164项观测值、59张逻辑图，零差异/零缺项|`player-baselines-final/automatic/comparison/`|
|其它Player画面|15张GPU图字节相同，包含GAL双顺序、Menu两侧点击、main和automatic|`player-baselines-final/gpu-comparison.json`|
|反馈分析器|6/6通过，CP932回退/重复行映射/五项probe答卷|`test-feedback-final.log`|
|LiveLog ABI及异常退出|12/12通过，默认/逐行/周期 × 正常/自终止/挂起强杀/坏路径|`logger-acceptance-default/`|
|probe静态独立审计|5个归档，215份LSB拷贝，零部分行/ParamType零，诊断齐全|`probe-native-audit.json`|

全测资源变量：`LM_SAMPLE_GAME`、`LM_OFFICIAL_DIR`、`LM_SAMPLE_EXTRACT`、`LM_GPU_TESTS=1`、
`LM_SOUNDFONT=tmp/soundfonts/GeneralUser-GS-1.471.sf2`、`LM_TEST_MEDIA=tmp/p6-media/media`及同目录FFmpeg/FFprobe。

trace使用KIT3协调者初始存档，SHA256
`66D3706479C7EE79DD23F1DEE03CCE0640A6A21A2930A90BE3D54C04C22D0C54`。
基线`tmp/coord/trace-6m-79c68c4.log`曾把UTF-8 stdout按CP936捕获，日文显示乱码；
本轮正确Unicode保存在`trace-6m.log`，按同一捕获编码生成`trace-6m-legacy-transport.log`后1117行完全匹配。
原始差异`trace-diff.txt`仅展示该传输编码问题，没有忽略脚本/数值/事件行。

Player基线使用旧kit发布Player读取旧编译归档，以及本轮发布Player读取fixed loose，输出各自独立目录；
两侧均16ms虚拟步长、同一SoundFont和输入。Menu两次点击已看到`CLICK LEFT`/`CLICK RIGHT`。
不存在需要解释的语义/像素变化。首次基线启动脚本未等待GUI进程即读报告，已改为显式Process句柄等待后重做，
有效结果为`player-baselines-final/`；前一目录保留为失败尝试证据。

## LiveLog永久诊断

源码/构建/ABI测试在`verification/native-log/`。Prepare-Kit对每个原生Verify.exe附DLL及命令映射，
Run-Session收集`dbglog.txt`和`probe-livelog.txt`，分析器显示尾行对应的所有源行命令。
尾行在执行前记录，不能当作执行成功证明。

audio-stress真实Player指令轨迹：2061行，虚拟10768ms；自建32位harness五轮重放，逐行刷盘377.282ms/页，
周期刷盘19.331ms/页。默认采用同步WriteFile、无进程内stdio缓冲，每64行或下次写入距上次250ms时刷盘；
Init/Final强制刷盘。挂起时未Final的尾行在强杀前后都可读取；详细数据见native-log README和`log-benchmark-*`。

## 五项确认包与入口验收

只从旧kit/probe的源码、原资源重编五个归档：

1. `gal-full-ours-first`：最后`AFTER SAMPLE GAL`。
2. `gal-full-sample-first`：最后`AFTER OUR GAL`。
3. `menu-full`：左右项目可见，两侧点击都出现CLICK提示。
4. `automatic-full`：越过`transitions.lsb(9)`、显示棋盘格与转场。
5. `main-full`：菜单项目可见；只观察，不进入实验。

预期画面时长约55秒加五题回答；后两项20秒限时关闭。全部附LiveLog。
`payload-delta.json`证明GAL/LPB等原资源字节保持，变化限于重新编译的脚本/归档。

ASCII+CRLF的`Start-Probes.cmd`保存退出码后最终pause。`Run-ComponentProbes.ps1`支持DryRun、独立Output、
闭合stdin，并在finally写入结果清单/ZIP；DryRun切到隐藏Player。
真实cmd.exe关闭stdin运行候选包通过；自建I386窗口stub以相同五项流程通过，含截图、双日志、尾行映射和20秒挂起强杀。
其中强杀记录`Wait`且Final=false，反馈ZIP分析缺项/哈希错误均为0。证据`cmd stage dryrun*`、`cmd-stub*`、`analysis-stub/`。

交付按最终提交命名为`tmp/native-probe/probe-<sha>/`，冻结发布Player/CLI后再对最终目录执行cmd.exe DryRun。
最终路径、清单/哈希及根目录清理记录保存在`tmp/p6-kit4/delivery.json`；原版显示恢复待用户此次实跑确认。
完整用户kit由协调者在probe确认后安排重建。
