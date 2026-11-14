# LiveMotion（LMT）结构分析：Q3

日期：2026-11-14，P1-C / P4-CM。**Q3 已关闭：格式结构及普通组件动作求值已实现。** API、公式、宿主覆盖规则和剩余呈现边界见 [`design/cinema.md`](../design/cinema.md)。

## 关键结论

1. LMT 与 LCM 是同一套序列化模型，仅文件头魔数不同。原版 `14DAC8` 识别 `LiveCinema` / `LiveMotion`，将差异存为容器的模式 byte，然后使用同一个类型工厂 `14D9F0` 和各轨道的 LoadFromStream。
2. 两者共用版本演变规则；不能按扩展名为 LMT 发明另一套字段。
3. `LmtReader.Read(bytes, encoding)` 返回 `CinemaDocument`，`Signature == "LiveMotion"`；完整保留头、全部段、变换、图像引用、原始值与字节，逐文件恰好读到 EOF。各字段详见 [lcm.md](lcm.md)。
4. 本次所有 8 个真实 LMT 只有类型 0（图像轨）。解析器复用完整 LCM 类型模型，而不是硬编码“白闪”动作。

## 数据来源与可信等级

| 结论 | 来源 | 可信等级 |
| --- | --- | --- |
| 动作可作为组件 PR_SOURCE | 官方 `graphic.html`、`interface.html`、`text.html`（CP932） | 高 |
| 共享容器/轨道读取代码 | IDA `14DAC8`、`14D9F0`、`147820`、`148E30`、`14968C` | 高 |
| 108 与 111 字段宽度/增加条件 | IDA 版本分支 + 8 个样本精确消费全部字节 | 高 |
| 前驱链接决定实际起始帧 | IDA `1472D4` + 白闪第二个样本的时间不一致实例 | 高 |
| 图像/缩放/位置/不透明度字段名称 | 读取目标偏移、手册和 LCM 结构交叉 | 中高 |
| Anchor/重复起点、Period、优先级/翻转/Surface、拖影四整数、Alpha=600 的路由 | `1479AC`、`171858`、`1490D4`、`149318`、`148B6C`、`1810F3`、`148A15`、`123614`；详见设计文档 | 确认；后端像素舍入另待对照 |

## 顶层布局

```text
ASCII[10] "LiveMotion"
ASCII[3]  "108" / "111"
i32 Width, Height, BackgroundColor
byte AnchorEnabled
i32 AnchorX, AnchorY
i32 Parameter
i32 TrackCount
Track[TrackCount]
```

在现有两个版本中，头长都是 **42 字节**。轨道共同头长 **28 字节**：`byte kind + i32 previous,duration,order,start,period,parameter + byte flag0,flag1,flag2`。
P6-FUNC 将共享读取器扩展到 v113：共同头之后增加长度前缀名称字符串；详见 [lcm.md](lcm.md)。
名称用于 Get/SetCinemaProp，当前 8 个真实 LMT 仍属于旧版本，命名轨使用合成测试。

图像轨的变换结构以及 Source 的位置：

| 项目 | v108 | v111 |
| --- | --- | --- |
| Rotation 起止值 | 两个 i32，共 8 字节 | 两个 double，共 16 字节（v110 起） |
| 额外四个 i32 | 无 | 有，共 16 字节（v109 起） |
| Source 长度字段在段内的偏移 | 139 | 163 |
| Source | i32 字节长度 + CP932 路径 | 同左 |

**不能把 v108 的两个旋转整数当成一个 double**。对于全零样本，这个错误不会马上暴露；有非零角度时就会错解语义。合成测试明确使用 -90、180 来覆盖该差异。

## 8 个真实样本

官方 `mes-control/runimage/グラフィック/タイトル/` 的六个 v108：

- `つづきから決定.lmt`、`オプション決定.lmt`、`初めから決定.lmt`、`回想モード決定.lmt`、`終了決定.lmt`、`ＣＧモード決定.lmt`。
- 大小 197–203 字节，画布 640×480，BackgroundColor=-1，AnchorEnabled=1。
- 均为一个图像段：Previous=-1、Duration=12、Order=1、Start=0、Period=1；Source 是对应同名 `.gal`。
- Opacity 两个原始整数均为 **600 → 255**。这不是合法性错误，解析器保留它；不能套用 8 位 Alpha 校验。

样例游戏的两个 v111 都是 573 字节，800×600，BackgroundColor=-1，AnchorEnabled=0，3 个图像段，各 177 字节，起点为 42、219、396。三段 Source 都是 `背景白.gal`（CP932 10 字节）。

| 文件 | Duration 三段 | Previous | AuthoredStart | 原始 Opacity 三段 | 实际总帧数 |
| --- | --- | --- | --- | --- | ---: |
| 白フラッシュ0010秒.lmt | 2,2,2 | -1,0,1 | 0,2,4 | 1→255, 255→0, 0→1 | 6 |
| 白フラッシュ0020秒.lmt | 3,6,3 | -1,0,1 | 0,3,8 | 同上 | 12 |

第二个文件末段存储 Start=8，但实际开始值由前驱链计算为 **9**。按 AuthoredStart 独立播放会把三段拼错。原版 `1472D4` 明确递归计算 `previous.start + previous.duration`。

## 宿主行为：已确认与未实现

官方手册明确指定：

- 图像/按钮使用动作时，宿主自己的缩放、反转、Alpha、中心坐标、裁剪、角度、亮度、缩放坐标等属性被动作覆盖；图像还包括 Index。
- 矩形的宽高、颜色、边框、Alpha、中心、裁剪由动作决定。
- 文本组件的文本、字体、颜色、对齐、抗锯齿及变换等由动作决定。

`MotionSource` 将动作作为内部时间线与资源引用处理，并返回单个宿主替换状态。AnchorEnabled=true 时加 capturedHostXY-Anchor，否则轨坐标就是宿主本地绝对坐标；父级平移最后加一次。不能仅把 `.lmt` 替换成同名 `.gal`，也不能把宿主 Alpha 等重复乘到轨道结果。

已实现曲线公式与舍入、继承、图像动画周期、各标志、拖影参数、Alpha=600、完成保持及可暂停/Seek 的虚拟时钟。并行段按文件顺序覆盖同一宿主，空隙保留最近结果。MotionOwnedProperties 区分宿主类型，完成边沿供 VM 派发事件。粒子/火焰模拟、拖影历史像素和转场光栅化尚待呈现集成；原版大步时钟与无状态随机访问的差别已显式写入设计文档。

## 验证与后续建议

- `CinemaAndMenuTests`：样例 2、官方 6，全部精确读到 EOF；同一次测试覆盖 27 个 LCM。
- `CinemaStructureTests`：111 与 LCM 共享布局；106/108 整数角度和 111/112 双精度角度；多字节字体名；截断拒绝；前驱时间。
- IDB 中已重命名读取链并保存；工作区 `tmp/notes/ida-landmarks.md` 追加本次地标。
- P4-CM：35 个 LCM/LMT 全时长逐帧求值成功，两个白闪所有帧的中心像素断言通过，官方决定按钮的 600 起值确认为加算 344；结果在本 worktree `tmp/cinema/`。研究使用专属 `p4_cinema` IDB 并保存；后续优先接入 VM/Player/混音器。
