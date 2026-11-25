# GAL / GaleX200 与通用图像接口

代码：`Formats/Gal/`、`Formats/Image/`、`Imaging/`。

## 接口与范围

- `GalDecoder.Decode(ReadOnlyMemory<byte>, Encoding?)`：一次读取所有帧和所有层，返回 `GalDocument`。
- `GalDecoder.ReadMetadata` 供 VM 取得画布及每帧的尺寸、色深、延迟。与 `Decode` 共用文件头、帧头、调色板、图层和矩形表的读取；两段平面按带界限的长度跳过。结构损坏（如负长度、越界、帧数不符、尾部残留）照常报错，不猜测首帧或替换为零尺寸。若仅平面内容损坏，不可见资源仍可报告其声明的几何与时间；首次绘制、导出和验证均走严格的完整解码，届时报告像素错误。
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

头、帧/矩形、图层与块解码各自的 VA 见[媒体地标](../research/ida/media.md#格式读取)。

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

## 像素证据与复核

样例 2,319 GAL、官方362 GAL 全量解码；220个分层抽样与 pylivemaker 1.2.1/Pillow 13 对照。比较时区分首层与全帧：参考实现不应用部分帧透明色/多层合成，未压缩 alpha、层透明色及 PA 调色板也需补正。`回想モード背景.gal` 即使 AlphaOn=1 也可有零长度 alpha，按 `D1D48` 跳过，不解压空流。JPEG 两端 alpha 一致、RGB 可差≤3/255；GaleX 写后读回验证含全透明像素的 RGBA。复核：[对照脚本](../../tests/LiveMaker.Tests/Media/compare_pylivemaker.py)（用 `uv run --with pylivemaker`），[合成夹具来源](../../tests/fixtures/README.md)。

## gal2png

```text
gal2png input.gal output.png
gal2png input.gal output.png --frame 2
gal2png input.gal output.png --frame 2 --layer 1
gal2png input.gal output.png --all-frames
gal2png input-directory output-directory
```

帧/层索引从 0 开始，默认第 0 帧合成图；`--composite` 恢复合成输出。批处理递归保留目录和源扩展名，例如 `a.gal.png`、`a.jpg.png`，防止同名覆盖。`--all-frames` 生成 `.frame0000.png` 等。单层导出含层 Alpha/透明色，但不乘整体透明度、不移动到画布位置。退出码 0 成功、1 文件失败、2 参数错误。

[原始证据与阶段记录](../archive/docs/formats/gal.md)。
