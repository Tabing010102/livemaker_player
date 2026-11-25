# VF 归档、TScramble 与分层文件系统

## 范围与出处

实现位于 `src/LiveMaker.Core/Archive/`。P1-A 完成目录、四种条目编码、按需随机读取、写入器、分卷、分层 VFS，以及 `info / list / extract`。

| 事实 | 出处 | 可信度 |
| --- | --- | --- |
| `vf` 目录、名字 XOR、CRC；VF101+ 偏移用符号扩展的单个 key | pylivemaker 的 `LMArchiveDirectory`、`LMObfuscator`；偏移以 [COMP-DRILL-VF](../compatibility.md#comp-drill-vf) 原生指令与 16 卷实包为准 | 高 |
| TScramble PRNG、块置换及头部 | `ref/pylivemaker/src/livemaker/scramble.py`；独立 `scrambled.bin / scrambled.plain` 夹具及全部样例条目验证 | 高 |
| `.ext` 独立目录与 `.dat / .001…` 分卷寻址 | RJ102113、RJ01230478 实包；paradise.exe 读目录及小分卷合成测试 | 高 |
| 原版 `save.dat` 是 VF | 官方 `mes-control/runimage/save.dat`，实际 v102、两个条目 | 高 |
| 语言覆盖层、图片回退、Unicode 路径比较 | 实施计划 §6.1 的播放器设计 | 设计决策 |

算法参考 pylivemaker（Peter Rowlands、tinfoil，GPL-3.0-or-later），并对照 livenyan 的 `src/archive.rs`。既有合成夹具的许可与提交号见 `tests/fixtures/README.md`。未复制任何游戏或官方资源进仓库。

## 目录布局

所有整数为小端。已验证 v100、v101、v102、v103；与参考实现一致，版本值至少为 100 时按下述布局读取，低于 100 明确拒绝。

1. `vf`（2 字节）、`u32 version`、`u32 count`。
2. `count` 个文件名：`u32 byteLength`，然后是经过 XOR 的游戏编码字节。
3. `count + 1` 个偏移，每个为低、高两个 `u32`；最后一个偏移用于计算末条目的存储大小。
4. `count` 个 `u8 compressionMethod`。
5. `count` 个未知 `u32` 字段，原样保留为 `Unknown`。
6. `count` 个 `u32 checksum`。
7. `count` 个 `u8 encryptionFlag`。

补丁更新后的目录可同时保留 `/路径` 和 `路径`，前者甚至多次重名。`Entries` 保留物理记录及偏移；`ActiveEntries`、游戏资源检索、脚本/字体普查和常规提取只枚举不带前导 `/` 的条目。不要剥掉前缀覆盖现行内容。

名字、偏移各自从 0 开始，每步 `key = key * 5 + 0x75D6EE39`，按 u32 溢出。名字每字节使用下一密钥的低 8 位；**VF101 起每个 i64 偏移用一个符号扩展的 i32 key 异或**。高字段既可以是 0/FFFFFFFF，也可以含非零高位。见 [COMP-DRILL-VF](../compatibility.md#comp-drill-vf)。

大分卷的位置计算、条目长度与读写均保留 long。EXE 尾标中的**目录起点**仍只有 u32。VF100 原有本项目合成布局（高字不异或）与 VF101+ 的实包证据分开看待。

## 来源与分卷

- EXE：检查 `MZ`，从文件尾 `<u32 archiveOffset>lv` 定位目录；所有条目偏移相对 VF 起点。
- 独立 DAT：目录在 0，条目偏移包含目录大小；可有 `<0>lv` 尾部，也可没有。
- EXT：目录在 `.ext`，数据从同名 `.dat` 的 0 开始。
- 分卷：逻辑偏移除以 `VolumeSize` 得到卷号，余数是卷内偏移；第 0 卷 `.dat`，随后 `.001`、`.002` 等。默认每卷 1 GiB，可传小值测试。DAT 自带目录时目录必须全部位于首卷。
- 缺卷、短数据、非单调偏移、非法压缩方式、目录与数据重叠会报告错误。目录最多 100 万条，单个名字最多 1 MiB，卷数最多 10000。
- 输入无 `lv` 尾标的 MZ EXE 时先找同名 EXT，再找 `game.ext`。输入目录也优先配对无尾标 EXE 的同名 EXT。其余候选按 EXT、EXE、DAT 顺序，同类优先 `Game`，再按序数忽略大小写排序；排除 `save.dat` 和 `INSTALL.DAT`。显式指定其它文件（包括带尾标但损坏的 EXE）不换候选。此为 Player / CLI 共用的确定性选择规则。

## 条目编码与元数据

| 方法 | 枚举值 | 读取顺序 |
| --- | --- | --- |
| zlib | `Zlib = 0` | zlib 解压 |
| 无压缩 | `None = 1` | 原字节 |
| TScramble | `Encrypted = 2` | 块逆置换 |
| TScramble + zlib | `EncryptedZlib = 3` | 先块逆置换，再 zlib 解压 |

TScramble 头是 `i32 chunkSize`、`u32 seed`，有效种子为 `seed ^ 0xF8EA`。PRNG 经过 5 个 xorshift 初始化和 19 次预热；每轮从尚未取出的块位置里选一个，最后一个位置不参与随机选择。实现用顺序统计树替代参考实现的列表删除，使构造排列为 O(n log n)。不足 8 字节的加密条目沿用参考实现约定，直接返回原字节。写入为读取的逆过程，包含空数据和最后不足一块的情况。

`VfEntry` 暴露：

- `Name`、`RawNameBytes`：Unicode 名字与**去掉目录 XOR 后、解码前**的原始编码字节。
- `Offset`、`StoredSize`（别名 `CompressedSize`）：逻辑起点和磁盘字节数。
- `PayloadSize`：去掉 TScramble 头后的大小，仍可能是 zlib 数据。
- `UncompressedSize`：可空；不压缩条目立即可知，zlib 条目必须读取后才可知。
- `CompressionMethod`、`IsCompressed`、`IsEncrypted`、`EncryptionFlag`、`Unknown`、`Checksum`。

`EncryptionFlag` 和压缩枚举不是同一件事。CRC 使用标准 CRC-32；flag 为 0 时计算存储数据，非 0 时计算解密解压后的数据。样例为 2873 个 flag=0、2 个 flag=1，全部 CRC 验证通过。普通读取默认不检查 CRC，可显式传 `verifyChecksum: true`。

## API 与生命周期

```csharp
using var archive = VfArchive.Open(gamePath, new LmEncoding("cp932").GameEncoding);
var counts = archive.Entries.GroupBy(e => e.CompressionMethod)
    .ToDictionary(g => g.Key, g => g.Count());
byte[] bytes = archive.Read(archive.GetEntry("グラフィック\\名前\\名前.txt"));
```

`VfArchive.Open(path, Encoding? encoding = null, long volumeSize = 1L << 30)` 默认 CP932。目录与元数据一次读取；条目通过 `RandomAccess.Read` 和只读文件句柄定位，**不会把整个 EXE 读入内存**。同一实例可多线程并发读取，每次解码使用自己的缓冲区。调用方应等所有读取完成再 `Dispose`，不支持与释放同时读取。

当前条目 API 返回 `byte[]`，一次加载一个条目的存储与解码数据，内存规模取决于最大单条目；单条目存储大小不能超过 `Array.MaxLength`。没有宣称流式解码任意大小条目。

`VfWriter` 用输出目录旁的临时文件暂存各条目，不累积整包到内存。调用 `Add` 编码新内容，`AddRaw` 保留旧条目的名字字节、未知字段、CRC、flag 和压缩流；最后显式 `Write()`，`Dispose()` 清除暂存文件。写入器为单线程，输出使用 `CreateNew`，不覆盖原文件。Phase 4 可先写新存档再由上层执行替换。选项包括版本、编码、分卷大小、是否带尾部，以及不含归档的 EXE 前缀路径。

```csharp
using var writer = new VfWriter(outputPath, new VfWriterOptions { Version = source.Version });
foreach (var entry in source.Entries)
    writer.AddRaw(entry, source.ReadRaw(entry));
writer.Write();
```

官方 `save.dat` 无尾部，共 4700 字节，目录 89 字节：

| 条目（原顺序） | 方法 | 存储大小 | 解压大小 |
| --- | --- | --- | --- |
| `GAMESAVEDATA0` | Zlib | 3624 | 18281 |
| `STATUSSAVEDATA` | Zlib | 987 | 2783 |

上面的重建流程逐字节相同。重新压缩的 zlib 流不承诺逐字节相同；一般归档的目录填充、非原版高字段写法也不保证保留。本阶段只处理 VF 外层，不采用 livenyan 的 `NySave103` 自定义内容格式。

## GameFileSystem

`GameFileSystem.Open(source, language: ..., saveDirectory: ..., encoding: ...)` 接受文件或目录，也支持只有散文件的目录。实例拥有并释放其 `Archive`。

查找以**层**为优先级：`translations/<lang>/files/` → 游戏散文件 → VF。每层内部先找请求原名；`.gal` 缺失时依次尝试 `.png`、`.jpg`、`.bmp`，再进入下一层。因此上层 PNG 会覆盖下层 GAL。

- 路径解码后以 `OrdinalIgnoreCase` 比较，`/` 和 `\` 等价，忽略 `.` 段；处理内部 `..`，拒绝越过根目录。散文件也逐路径段使用相同比较规则，运行在大小写敏感文件系统时仍一致。
- `.lsc` 映射到 `.lsb`；`GamePath.ParseReference` 返回 `GameReference(Path, Label)`，识别 `mem:`、`save:` 前缀后再分离标签。
- `Resolve` 返回真实路径、标签、层、磁盘路径或归档条目；`ReadAllBytes`、`OpenRead` 提供内容，`Exists` 提供存在性查询。磁盘层每次重新查找，因此覆盖文件的增加/删除立即生效。
- `mem:` 为忽略大小写的内存文件映射，写入时复制数据，流只读；通过 `WriteAllBytes`、`RemoveMemoryFile` 管理。
- `save:` 映射到调用方明确指定的**独立播放器存档目录**，不默认挂载游戏目录；此目录不得与游戏目录互为包含关系。普通资源写入被拒绝。
- 不跟随资源路径中的符号链接；大小写折叠后有两个散文件候选时报告歧义。
- `.lsc` 标签由 VM 执行；逐层查找脚本优先 `.lsb`、同名 `.lsc` 回退。运行时 `save:` 通过 VmSaveStore 映射到原生 VF 条目（保留键前缀），见[存档设计](../design/save.md)。

一次只读场景构造可以用 `BeginReadBatch()` 共享已查路径段、命中和缺失；下一次构造重新验证上层覆盖、重名和链接。缓存的 VF 元数据属于实际归档条目。散文件图像用实际层、路径、长度和 UTC 写入时间判别；切换/重载语言也替换翻译挂载。`mem:`、原生 `save:` 数据和生成覆盖以不可变快照发布，`ReadView(resolved)` 保持该次修订，`ReadAllBytes` 仍给调用方独立数组。覆盖、删除后重建、恢复内存文件和更换存档挂载均重新判定图像；外部 `save:` 散文件和未提供修订的宿主仍校验实际内容，包括保留时间戳的修改。

## CLI 与验证

```powershell
dotnet run --project src/LiveMaker.Cli -- info <game-dir> --sizes
dotnet run --project src/LiveMaker.Cli -- list <Game.exe> --filter '*.lsb' --compression
dotnet run --project src/LiveMaker.Cli -- extract <Game.exe> <output-dir> --filter '*.txt'
```

三个命令均支持 `--encoding`（如 `cp932`、`932`、`gbk`）、`--volume-size`。过滤使用忽略大小写的简单 `* / ?` 通配符。`info --sizes`、`list --sizes` 才解码条目计算大小；默认只读目录。`extract` 要求目标位于源游戏目录之外，已有文件默认报错，显式 `--overwrite` 可覆盖输出。退出码为成功 0、操作失败 1、参数错误 2。

样例的 2,875 个 VF102 条目经 CRC 和 pylivemaker 解包逐文件比对，全字节相同；大小、方法分布与语料分母见[普查](survey.md)。合成用例另覆盖 v100–103、空包、四种方法、跨卷、缺卷、并发与编码边界。[CLI 集成检查](../../tests/LiveMaker.Tests/Archive/VerifyArchiveCli.ps1)按 UTF-8 捕获输出。原始耗时和测试记录见[冻结原文](../archive/docs/formats/archive.md)。

## INSTALL.DAT 观察

样例里的 `INSTALL.DAT` 解出后为 **297 字节**，开头是 ASCII **`is108`**，并非另一个 VF 归档。可辨认 u32 长度前缀的 CP932 字符串，包含作品名与版本、`<ProgramFiles>\...` 安装位置、`Game.exe`、`CD-ROM`、`ゲームセットアップ`。其启动用途由样例 `79EC8/18E7BC` 静态确认：内嵌标志文件偏移 260 为 1，配已有 VF 可绕过光盘搜索。其它字段未全解，见 [COMP-KIT-01](../compatibility.md#comp-kit-01)。
