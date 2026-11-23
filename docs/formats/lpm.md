# Preview Menu（LPM）

日期：2026-11-14，P1-C。接口：`LpmReader.Read(ReadOnlyMemory<byte>, Encoding?)`。

## 已实现及实测

- 样例 27 个 **XML v200**，声明 Shift_JIS；全部成功。
- 官方 4 个 **二进制 LPM**；全部成功。此前把所有 LPM 都称为 XML 的假设需要更正。
- `LpmDocument` 保留 Width/Height、BackgroundFile、全部按钮、原始字节，以及 XML 版本的完整 `XDocument`。
- `LpmButton.Fields` 保存全部字段（包括脚本、预览、图片、光标及未知扩展字段），并提供位置、名称、分组、图片/预览路径的便捷访问器。
- XML 按 BOM/声明解码；未声明时用传入 Encoding，默认 CP932。文本实体按 XML 规则展开，路径不改写。

## 重要纠正：pylivemaker 的字段名不可靠

对照原版 `10DB74 TLivePrevImage_LoadBinary` 与 `10D3C8 TLivePrevImage_LoadXml` 的目标实例偏移，得到二进制字段与 XML 名称的精确映射：

- pylivemaker 的 `width/height` 实际是 **Left/Top**，不是按钮尺寸。
- pylivemaker 的 `src_selected` 实际是 **InImagePath**（悬停进入图），不是确定图。
- 其紧接着的 `unk3` 实际是 **OutImagePath**，不是禁用图；livenyan 把它当禁用图的做法不正确。
- `unk4` 才是 **SettleImagePath**；`unk5` 是 **DisImagePath**。

字段边界参考 pylivemaker（GPL-3.0-or-later）；上述命名改以 IDA 为依据。没有猜测 `InvalidImagePath` 作为官方标签。

## XML v200

根为 `<PrevMenu>`，直接子元素有 Version、BGFile、Width、Height；按钮在 `<Button><Item>…</Item></Button>` 中。未给宽高时依原版默认为 640×480。

样例 `10E180/10E256` 的 XML 分支拒绝版本 <200，不能把二进制106写在 XML 中；完整字段按实例偏移核对。BGFile 的读入/相对路径处理并存到列表 `+20` 确认（`10E28F..10E2B6`），消费者未闭环。Player 不以此资源为必需，不能断言原版纯作编辑预览。

常用项字段：

| 字段 | 用途 |
| --- | --- |
| Left / Top | 按钮位置 |
| PrevLeft / PrevTop | 预览位置 |
| Path | 通常图像 |
| Name / Group | 名称与分组整数（保留 -1） |
| CapMask / CapMaskLevel | 遮罩命中测试开关/阈值 |
| InImagePath / OutImagePath / SettleImagePath | 进入/离开/确定的图像资源 |
| DisImagePath / DisInImagePath / DisOutImagePath | 禁用及其进入/离开图 |
| InPrevPath / OutPrevPath / SettlePrevPath | 对应预览资源/脚本字符串 |
| DisInPrevPath / DisOutPrevPath | 禁用状态预览 |
| CursorPath | 光标资源 |
| DownImagePath / DownInImagePath / DownOutImagePath | 选中（开关 ON）状态图像 |
| DownInPrevPath / DownOutPrevPath | 选中状态预览 |
| DownOnPrevPath / DownOffPrevPath | ON/OFF 预览 |
| DownOnPrevRepeat / DownOffPrevRepeat | ON/OFF 预览循环标志 |

注意：磁盘上空的 `DisImagePath` 是有意义的值，不应在加载时替换为 `Path`。最佳例子是手册 `selimg.html` 的「有効条件」和样例神殿地图。运行时记录（`136E25..136F92`）按 Path、In/Out、Settle、Dis/DisIn/DisOut 分别存于 `+00/+04/+08/+0C/+10/+14/+18`；Down/DownIn/DownOut 位于 `+30/+34/+38`，与文件表的顺序不同。各状态的实际选择及空源例外见 [P6-PREVMENU](../research/p6-prevmenu.md#状态图)。

本阶段保留引用原文。预览路径是否执行脚本、如何解析标签后缀由后续 VM/VFS 负责；可通过 `Fields` 访问原始字段。完整 XML 保留额外元素，方便语言覆盖层整文件替换。

## 二进制 100–106

头：`ASCII "LivePrevMenu" + ASCII 三位版本 + i32 Width + i32 Height + i32 ButtonCount`。

每按钮按以下顺序写入。`s` 为 `i32 字节数 + 游戏编码字节`，所有整数为小端：

1. i32 Left/Top；s Path；byte CapMask；s Name。
2. s InImagePath、OutImagePath、SettleImagePath。
3. v101 起 s DisImagePath。
4. v103 起 s DisInImagePath、DisOutImagePath。
5. s InPrevPath、OutPrevPath、SettlePrevPath。
6. v102 起 s DisInPrevPath、DisOutPrevPath。
7. i32 PrevLeft/PrevTop；s CursorPath。
8. v104 起 s DownImagePath、DownInImagePath、DownOutImagePath、DownInPrevPath、DownOutPrevPath；i32 Group。
9. v105 起 s DownOnPrevPath；v106 起 s DownOffPrevPath。

没有尾随数据。读取器检验计数、长度与 EOF。

## 来源与可信等级

- 官方 `interface.html`：按钮/预览菜单的外部属性和分组语义，高可信。
- 原版 IDA `10D3C8`（XML 按钮）、`10DB74`（二进制按钮）、`10E180`（格式分派）、`10E490`（二进制列表）：字段位置及上述名称映射，高可信；均已重命名。
- pylivemaker `lpm.py`：旧版长度/版本条件参考，中高可信，名称已纠正。
- 真实 31 个文件完整解析；合成测试覆盖 UTF-8 声明、未声明编码时的 CP932、实体、负坐标、分组、脚本字段，以及二进制进入/离开/确定/禁用图的独立映射。

[原始证据与阶段记录](../archive/docs/formats/lpm.md)。
