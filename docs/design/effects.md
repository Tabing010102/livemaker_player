# 属性动画、转场与亮度（P4-FX）

依据：官方 `graphic.html`、`object.html` 与[样例运行时地标](../research/ida/scene.md)。
实现覆盖样例的 26 条 PropMotion 和动态 CG 事件中的 16 种转场；编号 0–38 均有确定性呈现。
**接口和运动公式有静态证据，几何效果的逐像素公式仍是播放器策略**。原版中间帧按[实验10](../verification/README.md#实验索引)配对；端点一致不代表全部相位一致。

P6-VISUAL 的粒子、火焰、Memo、MapImg、Wave以及残像间隔/寿命补证见 [particles.md](particles.md)。

## 1. PropMotion

- `SceneObject.PropertyMotion` 是独立 LT_PROPMOTION=26 对象，使用毫秒，不使用 LCM 的60Hz帧数。
- 指令只保存目标名、属性、终值、时长、曲线和暂停。首次未暂停更新解析目标并捕获初值；此后持有对象身份。
  同名可视对象重建会把旧对象自动改名，旧 motion 继续作用于旧身份；显式改名也不改变目标。无目标、目标已删除或完成时删除 motion。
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

[编号与参数表](#编号与作者参数)区分手册与光栅。Player 用8×8确定性抖动、先粗后细马赛克、柔边聚光，灰度小图平铺、白先显、Reverse 反转阈值；盘绕由外向内，随机块确定性。实现边界：

- 具体光栅公式、随机序列、圆心、easing、默认条宽16/块宽32和角度256/周都是可替换策略；不能把支持编号等同原生像素一致。
- DifferenceOnly 比较旧/新合成面的同位置 RGBA；完全相同像素直接保留新面，不参与白闪、位移或几何变形。
  比较在当前输出像素上进行，半字节阈值抵消浮点误差；原生可能使用对象差分或局部矩形，仍待对照。
- 空/缺失遮罩退为普通 FADE/WHITE/BLACK；缺文件仍报告。样例 `MASKWHITE 20!` 的空源+diff已覆盖，
  其回退是推测，Reverse 对空遮罩的无方向纯色回退不改变结果。
- 条宽≤0取默认，负间隔取0，过长间隔按总时长有界裁剪，避免除零或无法完成。
  未知编号报告 `unimpl:wipe` 并淡入到目标，不使VM等待失效。
- 普通 Flip 从最近一次实际合成的帧过渡，保留用户看到的菜单动画相位；目标面仍逐帧刷新。读档回调（含它调用的脚本）可在同一批次新建截图对象并立即 Flip，此时在搬动/删除对象前取逻辑前景。中断尚未结束的转场仍用当前合成帧。
- 目标文字继续使用 P4-TEXT 的完整布局、揭示范围与 glyph opacity；亮度先作用于文字/行内图，转场再作用于整张面。
- 多纹理绑定必须在所有 uniform 写入与 blend 切换之后进行；Raylib 的批次刷新会清辅助 sampler 绑定。

`mes-control` 的 `*-operable` 在点击「学校」、确认动画播放完、菜单从场景删除后才截图。此时看到的是退出 Fade 的旧面，不能以边框颜色判断读档时的悬停。`official-story/continued` 则在消息框 Fade 的 496/500 ms 处；即使目标完全相同，旧面的 0.8% 权重仍可能改变一个 RGB 色阶。

**原版最小对照：** 在隔离工程用三种易辨颜色分别表示 PreviewMenu 的普通、移入、确定图，记录 MAPIN/PLAYEND。用键盘触发读档，鼠标预停在将出现的按钮中央；另一遍停在空白处。对照 60 fps 录屏和事件时间，再把鼠标移一像素，区分首次可命中时更新与必须移动才更新。另在官方模板点「学校」，从确定动画末帧录到淡出开始，逐帧比较边框；不要拿此段代替前一个实验。

## 3. 亮度与缺图

采用本目标运行时的 **0…255、255中性**。`SceneObject.Set` 统一夹取，呈现传 `brightness/255`，shader仅乘RGB。
文字、图像、矩形、独立Cinema和Button/PrevMenu状态动画均走此模型；Motion拥有亮度时使用其 NativeBrightness=255，不再乘宿主旧值。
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

结合 P4-R 的原生资源路径，不加全局别名/补零。**这些缺图并非主角面部消失的根因**；原因是同名可视对象的替换顺序。

重名可视对象的旧身份、`_2` 后缀及 NAME/PARENT/TAG 求值顺序见 [COMP-FX-05](../compatibility.md#comp-fx-05)。原版复核用红绿/蓝白棋盘，只变中间矩形，比 diff、reverse、位移、2×2/空遮罩；运动测0/1ms、重名与双 motion。

## 编号与作者参数

名称均省略 `WP_` 前缀。编号来自原生 `1BA30C` 指针表（与 COMP-INT-03 交叉），
视觉含义来自 `graphic.html:3736–4141`。“未列”表示手册未指定，不是证明参数永远无效。

| ID | 名称 | 视觉含义；Param1 / Param2 |
| --- | --- | --- |
| 0 | NONE | 无效果 |
| 1 | FADE | 裏淡入并可移动；**裏开始 X / Y**，逻辑像素 |
| 2 | BLINDH | 纵长条百叶；条宽 px / 逐条出现间隔 ms |
| 3 | BLINDV | 横长条百叶；条宽 px / 逐条出现间隔 ms |
| 4 | CURTAINH | 纵长条帘幕；条宽 px / 逐条出现间隔 ms |
| 5 | CURTAINV | 横长条帘幕；条宽 px / 逐条出现间隔 ms |
| 6 | SCROLLH | 横向滚动；参数未列 |
| 7 | SCROLLV | 纵向滚动；参数未列 |
| 8 | GRID | 斜向格子；格大小 px / 逐格出现间隔 ms |
| 9 | GRIDH | 横向格子；同上 |
| 10 | GRIDV | 纵向格子；同上 |
| 11 | DITHER | 抖动显现；参数未列 |
| 12 | WHITE | 表→白→裏 |
| 13 | BLACK | 表→黑→裏 |
| 14 | FLASH | 白→裏；不能误作表→白→裏 |
| 15 | MOSAIC | 马赛克；参数未列 |
| 16 | SUDAREH | 横向竹帘；参数未列，与 BLINDH 不同效果 |
| 17 | SUDAREV | 纵向竹帘；参数未列 |
| 18 | SPOT | 聚光灯；参数未列 |
| 19 | MASKFADE | 灰度遮罩淡入；Source=mask |
| 20 | MASKWHITE | 灰度遮罩白色转入；Source=mask |
| 21 | MASKBLACK | 灰度遮罩黑色转入；Source=mask |
| 22 | SMALL | 表面旋转缩小；旋转角，**256 一周** / 未列 |
| 23 | BIG | 裏面旋转放大；同上 |
| 24 | RIPPLE | 波纹；波高（手册建议 1–10） / 未列 |
| 25 | BLURWHITE | 模糊并白色转入；参数未列 |
| 26 | BLURBLACK | 模糊并黑色转入；参数未列 |
| 27 | TWISTH | 横向扭曲；参数未列 |
| 28 | TWISTV | 纵向扭曲；参数未列 |
| 29 | CRACK | 碎片落下；碎片大小 / 下片间隔（手册建议 0–5；表中未明写单位） |
| 30 | ZOOMIN | 放大转入；中心 X / Y，逻辑像素 |
| 31 | CLOCKHAND | 钟针；初始角 / 未列（角度单位需原生复核） |
| 32 | RUBBERH | 横向橡皮变形；参数未列 |
| 33 | RUBBERV | 纵向橡皮变形；参数未列 |
| 34 | FAN | 扇形；初始角 / 未列（角度单位需原生复核） |
| 35 | WFAN | 双向扇形；同上 |
| 36 | CIRCLE | 圆；参数未列 |
| 37 | BLOCKCOIL | 盘绕块；块大小 / 未列 |
| 38 | BLOCKRANDOM | 随机块；块大小 / 未列 |

P4-F01、P4-F02：Targets 只选根，可按换行展开；FL_OUT+空集保留旧表并叠裏，FL_STAY+空集完整换屏。P4-F03、P4-F04：样例直接 Flip 常量不足以枚举动态 CG 效果；手册含义/传参已定，精确光栅/空遮罩与差分仍开放。样例的代表输入：BLINDV 宽8/20、条间1ms；空 MASKWHITE（20!）800ms、两参数0且 diff=1；RIPPLE 100ms、5/0；DITHER 400/5000ms。

P4-P01、P4-P02 对应本页独立 PropMotion 的对象、端点、正弦和更新顺序。P4-R01、P4-R02：常规资源 `197960` 最终报缺失；图像 `13F048` 先清旧图，`18EBF4→79708` 仅在向父目录查到正盘号且扩展名未排除时才换盘。样例112目录盘号均0；不能因此为三个动态缺图加通用别名。P4-R03：LPM 的 BGFile 读取与未证消费者见[格式](../formats/lpm.md)。

[原始证据与阶段记录](../archive/docs/design/effects.md)。
