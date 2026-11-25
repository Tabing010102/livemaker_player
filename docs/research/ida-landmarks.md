# LiveMaker 3 运行时 IDA 地图

先核二进制身份，再按主题查 VA、VMT 或字段。**地址是该目标的虚拟地址，不是文件偏移。** 语义、可信度和版本冲突登记在[兼容性](../compatibility.md)；这里只提供定位。新地标请记目标、地址、用途、证据方式，并区分已命名入口与仅离线确认的函数内块。

## 目标身份

| 目标 | ImageBase / SHA-256 | 适用范围 |
|---|---|---|
| 样例 `Game_runtime.exe` | `0x10000` / `6adbac5809bf3decb748de13f6b2f55764ca7641c42cbb735eeb2cfc1598ef79` | 默认地址空间。32 位 Delphi，样例 Game.exe 的 VF 前缀 1,977,856 字节。主库 `tmp/Game_runtime.exe.i64`。 |
| 官方新版 `LivePlayer.exe` | `0x10000` / `7df9585a4ce06e5e311354fea20b8aec54bdba3a8654b5906e69c459691a183f` | 下表标 modern 的 TpWord、v113 命名轨、v202 存档。RJ01017228 的 `4H29.exe` 是同一二进制。 |
| RJ035854 `nainatu.exe` | `0x10000` / `a166b2c2044b0f7973744733791de981129d54161dde5e0ea20a4f1eb8011423` | 2007 版，前缀 1,876,480 字节；ListCompo 与局部表达式异常。 |
| 样例 `live.dll` | `0x10000000` / `19167dc6cef4f5175eea41bf28bcd7b9d91541dcba3eb4032dd82234baf443d8` | I386；OGG/WMP 与自定义 DirectShow 渲染器，不能套入上述 EXE。 |

样例 CODE `11000..1B9000`、DATA `1B9000..1C6000`、BSS `1C6000..1C9000`。Delphi register 用 eax/edx/ecx；反编译可能丢寄存器参数、异常分支或误读 Extended80（典型 `17A3B0/1812F0/193074/147490`），以汇编为准。VMT−4C 是 self-pointer 槽，−2C 类名、−28 实例尺寸、−24 父类引用。描述性名称并不保证已写进手中的 IDB；历史会话名不表示当前可用。

## 按任务定位

| 查什么 | 入口与关键锚点 |
|---|---|
| <a id="q7"></a>Q7、指令与变量 | [VM、VMT/RTTI、表达式、DB、VF/RTL](ida/vm.md)：LSB 工厂 `18AA84`、执行 `18B764`、builtin `1812F0`、VarNew `193074`、可见性/清理 `187B3C/17E3F4`。2007 [ListCompo 和故障处理](ida/vm.md#2007-版单独地址空间) 单列。 |
| <a id="p4-text"></a>TpWord、历史与字体 | [事件、glyph 状态和 LivePixelFont](ida/text.md)：`15A4C0/1559DC/130830` 的 END→排队，`15655C/1565E4` 页状态，`11035C` 历史展示。注意 modern 条件表与样例顺序不同。 |
| <a id="p4-research"></a><a id="p4-fx"></a>交互与渲染 | [创建、兄弟排序、裁剪/命中、控件字段、PropMotion、粒子/火焰/拖影](ida/scene.md)：`16CE48/18824` 排序、`16CB58/16CDB0` 双向遍历、`16DA58` 重名、`1440F8` 运动。P4-R 来自离线 PE，非 IDB 命名。 |
| 媒体 | [GAL/LPM、LCM/LMT、MIDI、声音单位、Movie/DLL](ida/media.md)：`14DAC8/1473C0/14749C` 时间轴，`D8290` MIDI seek，`134EC4/135664` 原生音量、`10005AC0` DLL 视频建图。 |
| 互通 | [原生 slot/Status、提交/回调、两个运行时的字段](ida/save.md)：`18DD5C/18E000` 游戏、`18DB04` Status、`18FBCC/18DABC` 请求与提交；`171620` 待发去重，modern `14EEDC` 轨覆盖。 |

需要定位某次旧库、核实是否 `idb_save`、复查 probe 的逐地址论证时，查[完整原始地标](../archive/docs/research/ida-landmarks.md)。

P6-DRILL 的 `paradise.exe`：RJ102113 v1.10，ImageBase `0x10000`，SHA-256 `92fd3e48afdcf3c112ef5419d6aa9fba7fa4a6997b59115943e96b8740c9d4c3`。见 [VF](ida/vm.md) 与 [TpWord 条件](ida/text.md)，不要和 sample / modern 地址混用。
