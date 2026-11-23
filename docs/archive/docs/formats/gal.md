# GAL / GaleX200 与通用图像接口

日期：2026-11-14，P1-C。代码位于 `Formats/Gal/`、`Formats/Image/`、`Imaging/`。

## 接口与范围

- `GalDecoder.Decode(ReadOnlyMemory<byte>, Encoding?)`：一次读取所有帧和所有层，返回 `GalDocument`。
- `GalFrame.Composite`、`GalLayer.Image`、`StandardImageCodec.Decode(byte[])` 共用 `RgbaImage`：逐行自上而下、无行间填充、非预乘 RGBA8。
- 图层图像已经处理启用的 Alpha 平面及图层透明色；图层整体透明度、可见性、偏移在帧合成时应用。帧透明色在合成后处理。
- 元数据包含版本、压缩、块尺寸、背景色、SyncPal、NotFillBG，帧名称/尺寸/色深/延迟/Disposal/两组矩形，层名称/可见性/偏移/透明色/整体 Alpha/AlphaOn/Lock。
- `ColorData`、`AlphaData` 保存展开后的原始平面；`HeaderBytes` 保存二进制头或解压后的 XML；GaleX 的 `MetadataXml` 和属性字典保留原始元数据。
- `GalEncoder.Encode(RgbaImage)` 输出单帧 GaleX200、24bpp BGR + 独立 8bpp Alpha、zlib、无块引用；包含全透明像素的 RGB，适合后续 SaveScreen。
- `StandardImageCodec.WritePng` 使用 StbImageWriteSharp；JPEG/PNG/BMP 解码使用 StbImageSharp。无新增包。

## 来源与可信度

| 来源 | 用途 | 可信度 |
| --- | --- | --- |
| 官方 `GaleFormat.txt` / `GaleSusie.txt` | 支持的色深、Alpha、首帧/多层导入行为；这些文件是插件说明，并非完整字节规范 | 高，限其明确内容 |
| pylivemaker `GalImagePlugin.py`，仓库 `ceeb12911c571fe6da77107bb0eaf7eb29594612` | 头字段、像素布局、块引用 | 中高，已由实际文件和 IDA 交叉核对 |
| livenyan `gal.rs` / 合成夹具，`7b898829e69c9ab5e03df41d65057b57085738d5` | 参考、多帧和调色板测试线索 | 中；未采用扫描帧头/失败退回首帧的策略 |
| `Game_runtime.exe` 的 IDA，ImageBase `0x10000` | 二进制帧尾矩形表、旧版本头、压缩和属性语义 | 高（字段边界）；合成舍入仍需原版画面对照 |

IDA 地标：

- `D3FA4 TGaleFrameList_LoadBinary`；`D4388 TGale_ReadHeaderXmlOrBinary`。
- `D2750 TGaleFrame_LoadBinaryAndRectangles`；`D2B38 TGaleFrame_LoadXml`。
- `D1D48 TGaleLayer_LoadBinary`；`D1F28 TGaleLayer_LoadXml`。
- `D155C TGaleLayer_DecodeLegacyPlane`；`D17B8 TGaleLayer_DecodePlaneAndBlockReferences`。

## Gale100–107 二进制布局

整数均为小端；字符串为 `i32 字节数 + 按游戏编码解码的字节`，默认 CP932。

### 头

魔数 `Gale` + 三位 ASCII 版本。v103 起接 `i32 headerSize` 和头结构：

| 头内偏移 | 字段 |
| --- | --- |
| 0 | 内部版本/保留整数 |
| 4, 8, 12, 16 | Width, Height, Bpp, 帧数 |
| 20, 21, 22, 23 | SyncPal, Randomized, CompType, 保留字节 |
| 24, 28, 32 | BGColor, BlockWidth, BlockHeight |
| 36, 37 | NotFillBG（v105 起）、CompLevel（若存在） |
| 其余 | 保存在 HeaderBytes |

v100–102 的真实头是：`i32 帧数 + byte SyncPal + [v102 起 i32 BGColor]`。画布大小和色深从首帧读取。pylivemaker 的旧头分支并不准确；此处依据 IDA，实现以合成文件验证，尚无真实旧版文件。

### 帧及图层

每帧依次为：名称、i32 TransColor、i32 Delay（毫秒）、byte Disposal、i32 保留值、i32 层数、i32 Width/Height/Bpp、调色板、层列表。

调色板存在于 1/4/8bpp，长度 `(1 << bpp) * 4`，每项 BGRX。

每层依次为：i32 Left/Top、byte Visible、i32 TransColor/Alpha、v101 起 byte AlphaOn、名称、v107 的 byte Lock、颜色平面长度/数据、Alpha 平面长度/数据。即使 AlphaOn 为假，也必须读取 Alpha 长度字段。

**v104 起每帧尾部还有两组矩形表**：各为 `i32 count + count * (i32 left, top, right, bottom)`，`-1` 表示无表。忽略它们会使动画第二帧错位；不能用“搜索下一个合理帧头”代替解析。

v107 的 Lock 字节来自 pylivemaker/格式代际线索，只有合成测试；本次真实数据的最高二进制版本为 v106。

## GaleX200 布局

`GaleX200 + i32 压缩头长 + zlib(XML) + 按 Frame/Layer 顺序的平面对`。

XML 树是 `Frames / Frame / Layers / Layer`；调色板在 `Layers/RGB` 中，以十六进制 BGR 三元组保存。读取 `Bpp`，也兼容参考实现使用的 `bpp`。

样例中 **392 个文件的 Frame 标签有重复 Count 属性**。这是官方写出器的既有问题。解析前只把重复属性改为 `Count__duplicate1` 等独立名字，并完整保留未修正的 XML；其余 XML 错误仍报错。原始矩形 XML 属性也全部保留。

## 平面与压缩

- 1/4/8bpp：高位优先的索引；24bpp：BGR；32bpp：BGRA；16bpp：BGR555（15bpp 标签兼容为 16 位存储）。1/15/16/32bpp 本次只有合成验证。
- 颜色行长为 `ceil(width * storageBpp / 8)`，8bpp 及以上补齐到 4 字节；Alpha 为 8bpp，补齐到 4 字节。
- CompType 0：zlib；1：原始字节；2：JPEG 颜色 + zlib Alpha。JPEG 的 Alpha 不使用块引用。
- v100–102：按平面长度判断；与完整平面大小相同则原始数据，否则 zlib（IDA `D155C`）。
- 块宽高为正时：先读每个块的 `(frameRef, layerRef)` 两个 i32，再读新块数据。`-1` 是新数据，`-2` 是本层较早的块；非负数引用较早帧或当前帧已读图层的同位置块。Alpha 使用同样的引用规则。
- 负引用、越界引用、前向引用、截断平面、尾随未解析字节都会失败。没有“只返回首帧”的降级。
- 透明色是原生像素值：调色板索引或 BGR packed value，24bpp 数值表现为 `0xRRGGBB`；**白色 `0xFFFFFF` 是有效透明色**，只有负值表示无透明色。启用的独立 Alpha 优先于图层透明色。

## 合成边界

当前 `Composite` 是单帧的可见层 source-over RGBA 合成，支持层整体透明度、偏移及帧/层透明色。`BackgroundColor`、`NotFillBackground`、`Disposal`、矩形表完整保留供播放阶段使用，但背景填充和动画帧间 disposal 策略没有在此层执行。原生调色板多层混色量化、加算模式及其整数舍入，需要 Phase 4/5 原版画面对照；不可把通用 RGBA 合成视为已逐像素验证的原生渲染器。

Randomized 的 Pro 图像块加密尚不支持；与 VF 归档 TScramble 是不同机制。本次全部文件均未使用它。

## 夹具问题及处理

`tests/fixtures/bg.gal`、`render/pic.gal`、`evt10/anim.gal`、`evt14/anim.gal` 来自上述 livenyan 生成器，但它没有写 v104+ 帧尾的两个矩形计数。动画还故意插入了 `05 00 00 00 junk!`。

测试首先断言原文件被严格解析器拒绝，再在**测试内**补空矩形表、去掉已知 junk 记录，验证颜色/尺寸/三帧以及 `67,233,67ms` 时序。原夹具和来源说明未改。`pal_blocks.galx` 无此问题，原样解码结果与 `pal_blocks.rgba` 完全一致。后续从合成 `game.exe` 读取嵌入的旧 bg.gal 时，也需要修正夹具生成器，不能依赖错误容忍掩盖它。

另有合成测试覆盖 100–107 版本、所有支持色深、完整矩形表、跨帧与本层块引用（两行颜色及 Alpha）、多层偏移/隐藏/透明度、损坏数据、BMP/JPEG 和带透明度的 GaleX/PNG 往返。

## 真实文件与逐像素对照

全量解码：样例 2,319 GAL、24 JPEG；官方 362 GAL。实际 GAL 分布：

| 来源 | Gale105 | Gale106 | GaleX200 |
| --- | ---: | ---: | ---: |
| 样例 | 26 | 62 | 2,231 |
| 官方 | 230 | 132 | 0 |

样例 GaleX 中：zlib 1,805、原始 34、JPEG 392。官方涵盖 4bpp、8bpp、24bpp、多层和最长 11 帧的动画。

对照工具：pylivemaker **1.2.1** + Pillow **13.0.0**。220 个分层抽样（样例+官方、全部版本/压缩/色深/帧数组合），每个实际导出 PNG 后比较 RGBA：

| 结果 | 数量 | 证据 |
| --- | ---: | --- |
| 默认合成图完全相同 | 124 | 所有 RGBA 字节相同 |
| 原始第一层完全相同，合成图有意不同 | 51 | pylivemaker 不应用帧透明色/多层合成 |
| pylivemaker 已确认缺项，独立修正第一层后完全相同 | 24 | 用其自己的块解包器 + Pillow raw decoder 重建，补未压缩 Alpha、层透明色和 PA 调色板；不是忽略差异 |
| JPEG 解码差异 | 20 | Alpha 完全相同；RGB 最大绝对差 3/255，符合 stb 与 libjpeg 的 IDCT/重采样舍入差异 |
| pylivemaker 对空 Alpha 平面报错，修正后第一层完全相同 | 1 | 官方 `回想モード背景.gal`：AlphaOn=1，但 Alpha 长度=0；它对空字节调用 zlib 解压而报“流未结束”。颜色平面完整 921,600 字节（640×480×3）；按原版 `D1D48` 跳过不存在的 Alpha 后，Pillow 第一层与本实现完全相同 |

GaleX 编码互操作：17×9 随机 RGBA（含 Alpha=0/255）由本编码器输出，pylivemaker 读回的所有 RGBA 字节与源 PNG 完全相同。C# 单元测试还覆盖 7×3 行补齐及透明像素的 RGB。

重现命令（工作目录为工程根，已设置资源环境变量及代理）：

```powershell
dotnet build
uv run --with pylivemaker tests/LiveMaker.Tests/Media/compare_pylivemaker.py
```

脚本把真实资源副本、双方 PNG 和逐文件报告放在忽略的 `tmp/pylivemaker-comparison/`。全量耗时由 `GalTests` 单独输出 GAL 的读取+全部帧解码+合成时间。

### 本次验收记录

- `dotnet build`：0 警告、0 错误（.NET SDK 10.0.404，Debug）。
- 设置 `LM_SAMPLE_GAME`、`LM_SAMPLE_EXTRACT`、`LM_OFFICIAL_DIR` 后 `dotnet test --no-build --output Detailed`：45/45 通过，0 跳过。
- 删除三个环境变量后 `dotnet test --no-build`：38 通过，7 个资源门控测试跳过，0 失败。
- 样例 **2,319 个 GAL 读取+全部帧解码+合成共 22.017 秒**；含 24 个 JPEG 和枚举开销为 22.283 秒。官方 362 个 GAL 对应 0.423 秒。为本机 Debug 单线程遍历的实测总耗时；并非稳定性能基准。
- 220 个文件的 pylivemaker 对照脚本退出码 0，无未解释差异。
- CLI：220 文件递归批处理、单层输出；10 帧动画全部导出；指定帧/层；越界帧、负层索引和输入/输出同文件的退出码检查均通过。

## gal2png

```text
gal2png input.gal output.png
gal2png input.gal output.png --frame 2
gal2png input.gal output.png --frame 2 --layer 1
gal2png input.gal output.png --all-frames
gal2png input-directory output-directory
```

帧/层索引从 0 开始，默认第 0 帧合成图；`--composite` 恢复合成输出。批处理递归保留目录和源扩展名，例如 `a.gal.png`、`a.jpg.png`，防止同名覆盖。`--all-frames` 生成 `.frame0000.png` 等。单层导出含层 Alpha/透明色，但不乘整体透明度、不移动到画布位置。退出码 0 成功、1 文件失败、2 参数错误。
