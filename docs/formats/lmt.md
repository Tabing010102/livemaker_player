# LiveMotion（LMT）结构分析：Q3

日期：2026-11-14，P1-C。**格式结构已确认，动作求值仍属于 Phase 4。**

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
| Anchor/Period/三标志、额外四整数、Alpha=600 求值含义 | 字段已保留，缺少完整求值验证 | 待确认 |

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

因此 Phase 4 应将动作作为有内部时间线和资源引用的内容源，仍挂在宿主组件的位置/父子树之下。不能仅把 `.lmt` 替换成一个同名 `.gal`，也不能再把宿主 Alpha 等重复乘到轨道结果。

暂未实现：曲线公式和端点舍入、前驱终值继承、Period/标志、Alpha=600、ExtraPosition 的执行语义，以及宿主暂停/恢复/循环/结束事件。当前公共 API 只提供已确认的前驱时间计算，没有将参考原型的推测求值器搬入 Core。

## 验证与后续建议

- `CinemaAndMenuTests`：样例 2、官方 6，全部精确读到 EOF；同一次测试覆盖 27 个 LCM。
- `CinemaStructureTests`：111 与 LCM 共享布局；106/108 整数角度和 111/112 双精度角度；多字节字体名；截断拒绝；前驱时间。
- IDB 中已重命名读取链并保存；工作区 `tmp/notes/ida-landmarks.md` 追加本次地标。
- 建议 Phase 4 优先跟踪 `TCustomImageFrameList` 的参数求值和 `TFilmManager` 的宿主绑定分支，验证白闪与官方“决定”按钮的 Alpha=600。无需重新分析文件边界。
