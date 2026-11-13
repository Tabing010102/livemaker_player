# 属性动画、转场与亮度（P4-FX）

日期：2026-11-14。依据 `research/phase4/{text-history-motion,transitions,media-input-resources}.md`。
实现覆盖样例的 26 条 PropMotion 和动态 CG 事件中的 16 种转场；编号 0–38 均有确定性呈现。
**接口和运动公式有静态证据，几何效果的逐像素公式仍是播放器策略**，未执行原版动态对照。

## 1. PropMotion

- `SceneObject.PropertyMotion` 是独立 LT_PROPMOTION=26 对象，使用毫秒，不使用 LCM 的60Hz帧数。
- 指令只保存目标名、属性、终值、时长、曲线和暂停。首次未暂停更新解析目标并捕获初值；此后持有对象身份。
  同名重建不劫持旧 motion；目标改名继续作用于同一对象。无目标、目标已删除或完成时删除 motion。
- 每次先写 `Evaluate(t)`，再累加本次 `deltaMs`。`t=0` 优先写初值；否则 `t>=duration-1` 写终值并删除。
  0/1ms 和负时长因此仍有首轮初值；持续传入零 delta 不会完成。这与 Cinema 的端点分母不同。
- NORMAL：`a+t*(b-a)/n`；INC：`b-sin((n-t-1)*π/(2n))*(b-a)`；DEC：`a+sin(t*π/(2n))*(b-a)`。
- 整数属性向零截断，实数 zoom/angle/param 保留 double。新证据是 `175438→12AFC`，x87 控制字 `1F32` 的 RC=11。
  不采用 Cinema 正弦整数分支的最近偶数舍入。
- Paused 只暂停 motion；Playing 是其反值。暂停期间不累计时间。`ObjDel` 可独立取消，`Wait(Exists(name),0,false)` 随删除结束。
- 匿名 motion 使用不可视的内部保留名维持身份，PR_NAME 返回空串；不因 Name 为空跳过。
  同帧并行动画按创建顺序更新，后者覆盖前者；这是冲突顺序策略，尚未核对原版冲突用例。
- 属性写入仍经 VM setter，zoom 的整数/浮点表示与音量宿主同步。PLUSX/Y 在最终坐标中加一次且不乘 zoom，
  依据 `16C454/123194`；父树平移和命中区域使用同一呈现坐标。
- motion 自己在 Cabinet 中时暂停；目标在 Cabinet 中而独立 motion 在外的归属仍按当前对象树策略处理。

### 存档

原生 type26 写 `Target/Property/TargetValue/Duration/MotionType/InitialValue/Native_034/Native_042`。
`144298` 证实最后两项分别是累计毫秒和暂停位。补充条目增加可选 `SavedPropertyMotion`，记录首次捕获状态、
匿名标志和目标 Order，保证新VM读档后目标身份、插值相位及 Wait 继续一致。未初始化 motion 读档后仍延迟捕获。
原生格式没有保存目标对象指针，跨进程身份验证使用播放器补充；未声称此部分已由原版加载验收。

## 2. 转场

`FlipState` 增加 Parameter0/1、Source、DifferenceOnly，完整求值后随现有补充条目保存。
表/裏、Targets、Act、Delete 和 StopEvent 仍由 VM 执行；0ms 也执行对象切换。
`TransitionSettings` 携带呈现参数；`PresentationRenderer.Transitions.cs` 与独立 `TransitionShader.cs` 是共用光栅入口。
Cinema 的两张透明预乘层也调用同一入口，时长由帧换算成毫秒以解释条间隔。

| 编号 | 实现 |
| --- | --- |
| 0、1、12–14 | 直接切换、带XY位移的淡入、表→白/黑→裏、白→裏 |
| 2–5 | H为纵长条、V为横长条；百叶裁开、帘幕拉伸展开；条宽与逐条ms间隔 |
| 6–10 | 横/纵滚动，斜/横/纵格子展开 |
| 11、15–18 | 8×8确定性抖动、先粗后细马赛克、交错竹帘、柔边聚光 |
| 19–21 | 小灰度图平铺；白先显，Reverse反转阈值；淡入/白/黑局部转入 |
| 22–30 | 旋转缩小/放大、径向波纹、模糊白/黑、横/纵正弦扭曲、下落碎片、指定中心放大 |
| 31–38 | 钟针、横/纵橡皮、单/双扇形、圆形、由外向内盘绕块、确定性随机块 |

实现边界：

- 具体光栅公式、随机序列、圆心、easing、默认条宽16/块宽32和角度256/周都是可替换策略；不能把支持编号等同原生像素一致。
- DifferenceOnly 比较旧/新合成面的同位置 RGBA；完全相同像素直接保留新面，不参与白闪、位移或几何变形。
  比较在当前输出像素上进行，半字节阈值抵消浮点误差；原生可能使用对象差分或局部矩形，仍待对照。
- 空/缺失遮罩退为普通 FADE/WHITE/BLACK；缺文件仍报告。样例 `MASKWHITE 20!` 的空源+diff已覆盖，
  其回退是推测，Reverse 对空遮罩的无方向纯色回退不改变结果。
- 条宽≤0取默认，负间隔取0，过长间隔按总时长有界裁剪，避免除零或无法完成。
  未知编号报告 `unimpl:wipe` 并淡入到目标，不使VM等待失效。
- 旧面冻结上一帧最终合成，目标面每帧重新生成；中断转场从当前合成继续。Flip指令执行当刻强制重绘旧面的精确相位待对照。
- 目标文字继续使用 P4-TEXT 的完整布局、揭示范围与 glyph opacity；亮度先作用于文字/行内图，转场再作用于整张面。
- 多纹理绑定必须在所有 uniform 写入与 blend 切换之后进行；Raylib 的批次刷新会清辅助 sampler 绑定。

## 3. 亮度与缺图

采用本目标运行时的 **0…255、255中性**。`SceneObject.Set` 统一夹取，呈现传 `brightness/255`，shader仅乘RGB。
文字、图像、矩形和独立Cinema均走此模型；Motion拥有亮度时使用其 NativeBrightness=255，不再乘宿主旧值。
父组件的亮度不传播给子组件，沿用现有对象层约定。

补充存档标记 `BrightnessModel=1`。早期无此标记的播放器加性亮度按 `clamp(255+old,0,255)` 迁移；
负值可近似为减光，正值增白无法在目标模型中完全表示。无补充的原生记录使用原生默认值。

缺图清除旧Cinema/帧状态，更新尺寸为8×8、COUNT=1、INDEX=0，呈现统一零填充透明占位。
普通VFS读取仍失败，不把脚本、DB等缺失吞成空流。源请求记录脚本/SourceLine/pc，trace汇总和Player标准错误可见。
同名mem/save资源内容变化会失效图像尺寸/像素缓存。

已在**原始VF索引+原游戏散文件**核对以下三个路径均不存在，近似名字确实存在：

- `グラフィック\キャラ\コマンド\0.gal`（存在的是`00.gal`）；
- `runimage\グラフィック\キャラ\ダミー.gal`（去掉runimage的文件存在）；
- `グラフィック\キャラ\立ち\表情\立ち【顔色】ダミー.gal`。

结合 P4-R 的原生资源路径，不加全局别名/补零。此结论是原版发行文件确实缺少，未运行原版确认每个剧情分支的最终显示。

## 4. 验证与证据

证据根：工作区 `tmp/p4-fx/`；用 `LM_TEST_OUTPUT` 指向此目录下的tests。窗口全部隐藏、有限时退出。

- `EffectsTests`：motion首次捕获、三个曲线、0/1/负时长、暂停、替换/改名/删除、同帧顺序、整数截断、Wait、存档续行、缺图、Flip参数和亮度边界。
- `EffectsPresentationTests`：39种正反向的端点/中间帧、黑边、遮罩平铺、DifferenceOnly、FADE位移、透明Cinema、亮度和P4-TEXT的Ruby/opacity合成。
- `EffectsCorpusTests`：完整初始化后，通过样例自身ONNOTIFY处理器重放16种真实事件，每种0/25/50/75/100%共5张图。
  对CHANGE/DELETE先从同脚本先前事件建立必要旧图，准备事件只将转场时间归零；这些是聚焦场景重放，不是自然剧情全流程证明。
  `tests/sample-effects/representatives.json`及逐效果JSON记录原脚本、pc、行、glyph、参数、准备事件、帧时间和哈希。
- 样例缩略图的原始PropMotion指令验证zoom256→288与匿名标题alpha255→0；`tests/sample-motion/`保存50ms步长序列。
- `tests/effects-grid/`是全部编号正反向合成序列，`tests/effects-text/`为稳定文字合成；mes-control标题和原版slot续行复用已有隐藏Player门控测试。

待协调者批准的原版对照：红绿/蓝白棋盘只变中间矩形，比较diff开关、reverse、位移、2×2遮罩/空遮罩，
以及motion的0/1ms、同名重建和双motion冲突顺序。粒子、火焰和拖影历史仍为明确未实现项。

### 复现命令

在`wt/p4-fx`执行；资源变量按AGENTS.md设置，输出路径始终指向工作区tmp。

```powershell
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$OutputEncoding = [Console]::OutputEncoding
$env:LM_TEST_OUTPUT = 'D:\OpenSourceProjects\livemaker_player\tmp\p4-fx\tests'
dotnet build --no-restore
dotnet test --no-build
dotnet run --no-build --project src/LiveMaker.Cli -- trace $env:LM_SAMPLE_GAME `
  --steps 200000 --time-ms 3000000 --instant-text --save-at 20000 `
  --save-dir 'D:\OpenSourceProjects\livemaker_player\tmp\p4-fx\trace-final-sample-saves'
dotnet run --no-build --project src/LiveMaker.Cli -- trace "$env:LM_OFFICIAL_DIR\mes-control\runimage" `
  --steps 200000 --time-ms 3000000 --instant-text `
  --save-dir 'D:\OpenSourceProjects\livemaker_player\tmp\p4-fx\trace-final-official-saves'
```

首次轨迹使用空的播放器存档目录；复用Status后已读快进会改变虚拟时间，指令步数与缺口统计仍可独立检查。
PowerShell重定向前显式设置UTF-8，避免CLI的UTF-8脚本名被宿主按系统代码页再次解码。

本轮剩余清单：样例trace只有上述3种真实缺图（5/4/2次）和无头`audio fade-out`（1次）；
mes-control从标题自动运行20万步只有无头`audio fade-out`（2次）。两者没有PropMotion、wipe、cmd或func缺口。
无头淡出诊断来自既有静音宿主，Player的MixerAudioHost有实际淡出。未执行到的粒子/火焰/拖影不能由trace空缺口证明支持。
