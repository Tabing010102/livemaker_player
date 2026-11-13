# Phase 4：Flip 转场与动态事件覆盖

日期：2026-11-14；实现基线 `main@02997bb`（含 P2-INT）。总索引见 [phase4-semantics.md](../phase4-semantics.md)。
本篇区分手册确认的接口、样例确认的静态用法、尚未复核的光栅细节。

## 1. P4-F01：Flip 的对象操作与呈现参数（确认）

Flip 同时改变表/裏对象归属并播放画面效果，不能只对当前屏幕做一个淡入。
已确认的对象规则直接沿用 COMP-VM-10 和 `graphic.html:4147–4188`：

| 参数 | 语义 |
| --- | --- |
| Wipe:I | 下表 0–38；不是组件种类、媒体类型或枚举字符串 hash |
| Time:I | 毫秒；与 Cinema 内部 60Hz 的单位不同 |
| Reverse:B | 反向；部分效果无方向，不能一律实现成交换两张图或 `progress=1-progress` |
| Act:I | FL_OUT=0：指定前景移到裏，其余留表；FL_STAY=1：指定留表，其余移到裏；原裏移到表 |
| Targets:S[] | 每个表达式可求成换行多名；只指定无父组件的根，孩子跟随父树 |
| Delete:B | 切换后删除裏对象；不要因此丢掉转场所需的旧合成图 |
| Param[0..1]:I | 按效果定义解释，单位见下表；空表达式和显式 0 不混为文件读取错误 |
| Source:S | MASK 三种效果的灰度图；白像素先显，小图平铺 |
| StopEvent:B | 转场中禁止事件；沿用 VM 等待/事件调度，不能只停渲染线程 |
| DifferenceOnly:B（v117+） | 字段和模板传值确认；具体差分图生成/作用区域算法仍未恢复 |

例子：FL_STAY+空目标为完整换屏；FL_OUT+空目标是在原表上叠加裏对象；FL_OUT+角色名为把角色移离表。
这三者不能都实现成交换整个 SceneGraph。

**已实现**：表/裏归属操作、Targets 展开、StopEvent 等待，以及 NONE/FADE/WHITE/BLACK/FLASH 的基本呈现。
P2-INT 以 FlipState 新实例启动转场并保留前一合成图，目标场景每帧刷新。
当前 `FlipState` 尚未携带 Param/Source/DifferenceOnly，`BeginFlip` 也未求值它们；扩展几何效果前先补传递链。
旧帧捕获相对“同一帧先改属性再 Flip”的精确相位、转场中的动画及输入时序仍待原版对照。

## 2. P4-F02：39 种编号、视觉含义与参数（确认手册 / 名表）

名称均省略 `WP_` 前缀。编号来自原生 `1BA30C` 指针表（与 COMP-INT-03 交叉），
视觉含义来自 `graphic.html:3736–4141`。“未列”表示手册未指定，不是证明参数永远无效。

| ID | 名称 | 视觉含义；Param1 / Param2 |
| --- | --- | --- |
| 0 | NONE | 无效果；已实现 |
| 1 | FADE | 裏淡入并可移动；**裏开始 X / Y**，逻辑像素；基础淡入已实现，位移未接 |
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
| 12 | WHITE | 表→白→裏；基础已实现 |
| 13 | BLACK | 表→黑→裏；基础已实现 |
| 14 | FLASH | 白→裏；基础已实现，不能误作表→白→裏 |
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

手册只给视觉和参数，不足以确认 easing、百叶条数取整、每条重叠时间、随机种子、圆中心、扭曲波形或逐像素 alpha。
现有五种效果的线性曲线、WHITE/BLACK 各半时长仍是 COMP-MEDIA-03 记载的播放器策略。

## 3. P4-F03：不能只统计 Flip opcode 常量（确认静态语料）

全部 261 个 LSB 有 **38** 条 Flip：FADE=29、BLINDV=4、NONE=2、动态表达式=3。
动态三条均位于样例小说系统 `メッセージボックス/イベント.lsb`：

| 分支 | 源行 / pc | Wipe / Time / Param1 / Param2 / Source / DifferenceOnly 的 ParamStr 下标 |
| --- | --- | --- |
| CHANGECG | 174 / 165 | 4 / 5 / 6 / 7 / 8 / 9 |
| CREATECG | 277 / 269 | 8 / 9 / 10 / 11 / 12 / 13 |
| DELETECG | 339 / 331 | 2 / 3 / 4 / 5 / 6 / 7 |

下标 **0 是事件名**，不是第一个业务参数。脚本先转换为 `wp/tm/rev/p1/p2/src/diff`，再执行 Flip；
引擎继续执行游戏脚本，无需为这些事件新增硬编码解释器。

样例脚本中还确认：

- Wipe 串含 `!` 时 `rev=true`，删除第一个 `!` 后转换整数；素材均为尾缀 `4!` 等。
- CREATECG/CHANGECG 初值 `wp=-1`，字段空则**不执行主 Flip**，而按脚本处理待机对象；
  DELETECG 初值为 0。空字段不能在引擎预处理时统一变成 FADE 或 NONE。
- `tm` 初值 0；非空时间还要满足 CTRL/已读快进条件才赋值。0ms 转场是正常快进路径，仍需正确完成对象操作。
- `diff` 初值 false；参数数组有对应槽时采用 `ParamStr[index] != "0"`，不是一般布尔字符串转换。
  缺槽与有空字符串槽有差异。模板行为来自实际 LSB，不能只照较新官方模板重写。

证据：上述源行附近的编译表达式；与官方 `ADV-TYPE1/ノベルシステム/メッセージボックス/イベント.lsc` 交叉。
Q6 的模板版本差异仍按 COMP-Q6-01 处理。

### 全量动态效果分布

CREATECG=4,119、CHANGECG=5,830、DELETECG=888，共 **10,837** 个事件载荷；
以下“反向”指带 `!`，两列为源码静态出现次数，不是原版执行次数。

| Wipe | 普通 | 反向 |
| --- | ---: | ---: |
| 空（CREATE/CHANGE 主 Flip 不执行） | 2865 | 0 |
| 1 FADE | 7567 | 0 |
| 2 BLINDH | 4 | 0 |
| 3 BLINDV | 1 | 0 |
| 4 CURTAINH | 37 | 17 |
| 5 CURTAINV | 3 | 5 |
| 11 DITHER | 2 | 0 |
| 12 WHITE | 2 | 0 |
| 13 BLACK | 17 | 0 |
| 14 FLASH | 228 | 0 |
| 15 MOSAIC | 10 | 0 |
| 16 SUDAREH | 7 | 7 |
| 17 SUDAREV | 3 | 0 |
| 20 MASKWHITE | 0 | 3 |
| 24 RIPPLE | 34 | 0 |
| 28 TWISTV | 10 | 2 |
| 36 CIRCLE | 2 | 11 |

因此本样例的非空动态载荷已经覆盖 **16 种**效果；即使标题验收只有 fade，也不能认为其它效果未使用。
原始逐事件明细在工作区 `tmp/p4-research/dynamic-wipes.json`，保存 script/pc/source line/glyph/原参数。

### 能直接用作验收输入的代表参数

| 效果 | 时间与参数 | 特殊点 |
| --- | --- | --- |
| BLINDV 3 | UI 200ms、宽 8 或省略；事件 1000ms、宽 20、间隔 1ms | UI 四处有正反向，最先补它可覆盖真实菜单 |
| BLINDH 2 | 200ms、宽 10/20、间隔 1ms | H 为纵长条，不按英文名字误写横条 |
| CURTAINH/V 4/5 | 50–500ms、宽 5–30、间隔 1ms | 正反向都出现 |
| RIPPLE 24 | 100ms、p1=5、p2=0 | 34 处静态事件载荷，执行覆盖仍由流程决定 |
| MOSAIC 15 | 100ms、p1=p2=0 | 参数 0 不能导致除零 |
| SUDAREH/V 16/17 | H 50/200/800ms，V 700ms | H 有反向 |
| MASKWHITE 20! | 800ms、p1=p2=0、**Source 空**、diff=1 | 空遮罩的原生回退未决，不能将其默默当普通 WHITE 已确认 |
| TWISTV 28 | 140ms、p1=p2=0 | 有反向 |
| CIRCLE 36 | 100/200ms、p1=p2=0 | 有反向 |
| DITHER 11 | 400/5000ms、p1=p2=0 | 很长时间路径也需正确等待 |

## 4. P4-F04：实施顺序和明确的证据边界

建议在既有 `TransitionTo` 和双面合成基础上分两步实现：

1. **先完整传参**：FlipState 保存 Param1/2、Source、DifferenceOnly；确保 0ms、Delete、Targets、StopEvent 不回归。
   第一批几何效果为 BLINDV/H、CURTAINH/V；由实际 UI 和事件表提供输入。
2. **再补另八种样例效果**：DITHER、MOSAIC、SUDAREH/V、MASKWHITE、RIPPLE、TWISTV、CIRCLE。
   像素实现采用可替换效果接口；尚未核实的公式须记为策略，并保留反向、尺寸和参数，方便后续对照替换。

完成此样例覆盖后，再依完整 39 项表补 SCROLL/GRID 等低频能力。优先级来自静态使用，不是对 LV3 完整兼容范围的缩减。
本任务不声称已经恢复 39 种原生 shader/光栅算法。

必须留给协调者的验证问题：

- DifferenceOnly 比较的是旧/新整屏像素、受影响对象还是局部矩形？像素未变化区域是否完全不参与效果？
- 空/缺失 Source 的 MASKWHITE、非法/省略条宽、0 和负间隔的原生默认及错误行为。
- 旧图是否在 Flip 执行当刻重新合成；转场中正在播放的 GAL/文字/目标面是否继续变化。
- Reverse 对每种效果的实际含义，尤其 MASK、CIRCLE、TWIST；不能普遍交换前后图。
- DITHER/BLOCKRANDOM 是否可重复、不同输出分辨率和缩放下的取整。

最小原版实验设计：旧图红绿棋盘、新图蓝白棋盘，只有中间矩形变化；在 0/25/50/75/100% 时间取逻辑像素，
对比 diff=false/true、reverse=false/true、非零 fade 位移、8px 条宽、2×2 灰度遮罩平铺、空遮罩。
本轮没有运行原版，以上是待批准的对照设计；播放器可以先做端点/表裏归属等确定性测试。
