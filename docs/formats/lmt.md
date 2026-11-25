# LiveMotion（LMT）：Q3

`LmtReader.Read(bytes, encoding)` 返回 `CinemaDocument`，`Signature="LiveMotion"`。样例 EXE `14DAC8` 依十字节 `LiveCinema/LiveMotion` 设置模式，再走**同一** `14D9F0` 轨工厂/各类读取器。字节布局、版本门槛、轨和字符串就是 [LCM](lcm.md)，不应另造 LMT 字段或将它替换为同名 GAL。

- **高可信**（`147820/148E30/14968C` 与官方6个 v108、样例2个 v111 精确 EOF）：两版头42字节、轨共同头28。v108 图像的两个旋转是 i32；v109 加4个拖影 i32，v110 起旋转为两个 double，故 v108/v111 的 Source 长度偏移分别为139/163。v113 共用头后另有长度前缀名字；现有真实 LMT 仅图像轨，不表示格式限定图像。
- **证据边界**：官方标题六个确认动作均单段12帧，原始 Opacity 600→255（不是 byte）。样例两种白闪有三段，第二种末段虽写 Start=8，但 `1472D4` 按前驱起点+时长得9，总12帧。解析时保留原始0/负/超范围值，求值再处理默认与加算。
- 手册 `graphic/interface/text.html` 的 PR_SOURCE 和样例 `1479AC/171858` 确认动作逐轨覆盖**一个宿主**。按文件顺序后写胜，空隙保末值；开启锚点加 `capturedHostXY−Anchor`，否则绝对本地坐标，父平移只加一次。覆盖属性不再乘宿主 alpha。各宿主拥有的通道、60Hz 插值/跨圈规则与像素边界见[时间轴](../design/cinema.md)。
