# LiveCinema / LiveMotion 的时间轴与动作宿主（Q3）

[LCM](../formats/lcm.md) / [LMT](../formats/lmt.md) 共用模型。`CinemaTimeline(document, resolveImageMetadata)` 支持前向引用，非递归预计算前驱起点、后继、根和继承值。`EvaluateFrame(int)` 返回可视元素、活动根声轨包络、转场双面；`Evaluate(TimeSpan)` 以 RoundToEven(ms×60/1000) 转帧。无文件/窗口/声音句柄依赖。宿主按容器目录解析源，供每帧尺寸/原点/毫秒延时；无元数据可求值第0帧、`MetadataResolved=false`，补齐后重建，解码错误由资源层报告。

## 段、通道与图像周期

样例 `147820/14DAC8/1472D4/149318/148B6C` 与原始语料确认（[地址](../research/ida/media.md)）：

- ≤106 的 Duration/Start/Period/重复起点×2，内部60Hz。有前驱从其 end 开始，不看 AuthoredStart；通道起值继承前驱终值。可见段半开，容器 D=max(end)，非循环停 D−1。Priority 是段 Parameter，不是 Order；独立 Cinema 按优先级升序、同值文件顺序。Flag0/1 翻转 XY，Flag2 反选 Surface。
- Snapshot 保原轨索引/链根、本地帧、Surface/变换/Blend/Clip 和类型化内容。矩形插值左上及**含端点**右下后还原宽高，颜色逐 RGB；裁剪宽/高≤0取消。Rotation 是度、不归一，旧名 OpacityCurve 实为 RotationCurve。BlurSpan/BlurDelay 为残像生成间隔/寿命 ms。稀有轨字段组合目前仅合成验证；粒子/火焰/拖影见[模拟规则](particles.md)。
- `1490D4/1481B8/147270`：加载 GAL 后用帧延时和覆盖 Period；原 Duration≤0 也取总长。每帧延时 ms 换算到60Hz、最近偶数、0改1；每段从局部0选帧。Period 是图像动画周期缓存，换图重读，不用来重复/缩放属性包络。

### 插值公式与取整

`147608/1473C0/14749C`：`n=duration+(有后继?1:0)`，`t=frame−start`，端点先判 `t=0→a` 再判 `t=n−1→b`。duration=1 得 a；无资源、duration≤0 的空段不绘制。

| 曲线 | 中间值 |
|---|---|
| 0，整数 | `a+trunc(t×(b−a)/(n−1))`；向零截断。 |
| 0，浮点 | `a+t×(b−a)/n`；分母确为 n。 |
| 1 | `b−sin((n−t−1)×π/(2n))×(b−a)`。 |
| 其它非0/1（含2） | `a+sin(t×π/(2n))×(b−a)`。 |

正弦整数分支先 RoundToEven **增量**再加减，`147490` 常量为80位 π/2。单帧/段切换自然阶跃，没有额外曲线号。Player 扩大乘法中间值，不仿 i32 溢出。

`148A15..148A9B/123614`：Opacity 两端各自先将0换255，再线性整数插值。负结果 v→`256−v`，小于255普通、255不透明、大于255加算强度 `alpha−256`（如600→344），勿夹成 byte。路由确认，DirectDraw 的超范围舍入/饱和非像素已证。无独立亮度通道，`NativeBrightness=255` 中性，非加性增量。

## 循环与声音

- 无状态 `EvaluateFrame(t,repeat:true)` 先播 `[0,D)`，再播 `[S,D)`，S 是容器 Parameter、非法回0。有状态 `CinemaPlayback.Advance(now)` 用原版大步 `min(frame%D+S,D−1)` 并重设时钟（`1362E7..136331/171858`），S=0 两者等价。粒子内动作另用绝对帧 `frame%(D−S)+S`。
- Seek 清完成位；非循环完成边沿只通知一次，AUTOSCRAP 删且不通知。PAUSED 停组件，ANIPAUSED 只停媒体时钟。PR_INDEX/COUNT 为帧/帧数，写 INDEX seek，MediaPlay 回片头。SceneCinema 共享只读 Timeline，各有 Playback、Snapshot、MotionState 和根音轨；换/清 SOURCE、删除、零时长 MovieStop 停旧轨，限时 MovieStop 音轨淡出后删除，不额外淡 Cinema 画布。Cabinet 即时暂停并在重挂时补偿基准。
- `GetSoundEvents(after,through)` 惰性返回 `(after,through]`；首次 after=−1 包括帧0。前驱链共用根声音，仅变包络，活动至 `min(track.end,D−1)`，最终静止帧静音（`14CF00/14D100/14D152`）。Start/Stop 跨短段不丢，按根/PositionFrames 恢复链中部；大步跨圈只补首尾，原生 >3000ms 设备纠偏不仿。轨/宿主原生音量0–1000（≤107 磁盘 `raw/10+1000`），混音边界乘积/1000000，Pan/10000。

## 单宿主动作与呈现

手册 `graphic/interface/text.html` PR_SOURCE，`1479AC/149318/14AD4C/14BF3C/171858`：动作不是子节点；同帧按**文件顺序后写胜**，段隙/非循环末尾保最近状态，重复区开头空白沿用上一圈末值。AnchorEnabled 时本地位置=轨坐标+捕获宿主 XY−文档 Anchor，否则绝对本地坐标；父平移再加一次。仅宿主显式写 LEFT/TOP 刷新对应轴，不能累积动作自己的位移。动作沿用宿主 priority，角度属性回写 ANGLE 256/周、FLOATANGLE 弧度。

| 宿主 | 由 `MotionSource.GetOwnedProperties` 替换的通道（不再叠乘） |
|---|---|
| Image / Button | 缩放、翻转、Alpha、中心、裁剪、旋转、亮度、缩放坐标；Image 另有帧索引。 |
| Box | 宽高、颜色/边框、Alpha、中心、裁剪。 |
| Text | 缩放、Alpha、中心、裁剪、字体/颜色/AA、旋转、文本、对齐、缩放坐标。 |
| Tile | 宽高、缩放、翻转、滚动、Alpha、裁剪、亮度、间隔。 |

`ScenePresenter` 取求值后图像/文字/矩形/平铺、当前帧及仿射；独立画布背景色−1不填，动作不填画布。内部表/裏透明预乘，保 PrimarySurface、转场类型/源/双参数/Reverse，与 Flip 共用[0–38号光栅](effects.md)。未知号报 `unimpl:cinema-render wipe:*` 并淡入。文字 TextMode、FontParameter、AA 参数留模型，不保证现代字体像素等价。

预览确认的 GAL/LMT 单独计时：点击 ONSELECT、图完成 ONPLAYEND，COUNT=项目数；每帧 idle 的 Exit 不应饿死根 Wait（[控件](controls.md#prevmenu-images)）。原生 Index/Repeat（`+D0h`）、v202 各轨 COP 有字段依据；companion 保存亚帧 tick、完成/循环、锚点、音轨游标、预览选择/进度，恢复不重发声音/完成事件。`vk_named_upper` 与运动图案仍需对照，[存档格式](../formats/savedat.md)。
