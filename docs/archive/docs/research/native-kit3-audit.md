# P6-KIT3：原生脚本头修复与静态审计

日期：2026-11-15。基线main `1950ee5`，工作树`p6-kit3`。原版与桌面自动化均未运行。

## 1. 实机失败与确认范围

旧包实机记录位于`tmp/verify-kit/final-a0c03d9/results/steps/automatic/20261114-154418911/`。
native的`host.json`记录165185ms、正常退出、无watchdog；用户报告持续黑屏、无声，且缺少自动实验存档。
本轮只读该目录，保留全部实机结果。LE配置及Delphi游戏窗口查找沿用main修复。

确认的编译错误：`LsbScript.Flags`其实是原生页面返回类型`ParamType`；源码编译丢失该字段、默认输出0。
旧包105份合成脚本及81份官方脚本都受影响；修正前后这186份不同源脚本的**唯一二进制变化为偏移4**，
其余头部、掩码、指令/表达式字节均相同，见`tmp/p6-kit3/compiled-byte-delta.json`。

IDA已确认`TPage_Create`默认1、`TPage_LoadLsb`读取该字节、`TParam_CreateByType`及Call/`@Result`使用路径。
但需纠正最初推断：0创建`TParamVar`，并非裸TObject。未绑定返回对象的setter无效、getter返回零/空值，
故它会破坏布尔/字符串等返回语义；**尚不能据此证明它就是所有页面黑屏的唯一原因**。
`TPage_ExecuteCurrentCommand`没有按该字段跳过执行的分支；已确认异常可设置停止标志。
类名、构造及getter/setter地址详见[IDA地标](ida-landmarks.md)和[LSB格式](../formats/lsb.md)。

## 2. 源码与构建路径

- XML v200读取`ParamType`；文本B101–104读取第2行，B104多出的CallName不改变该位置；缺失XML/空类型行按原生构造缺省1。
- 官方172份源码按声明保留：1×167、3×3、4×2。此前“文本源码均为1”的观察不完整：B104含3×2、4×1。
- `new LsbScript`默认1；二进制读取仍覆盖为输入原字节（包括0/高位），不破坏无损回写。
- 合成LSC显式发出`<ParamType>1</ParamType>`；官方编译链保留1/3/4；Dump CLI改显示paramType。
- 翻译提取中单指令克隆复制ParamType，旧LSB翻译/LMU8转换保留输入类型。VFS源码加载复用LscReader。
- `LnsCompiler`只产出TpWord，不创建LSB；生产代码其余新建LSB路径仅为读取器、LSC编译器和上述翻译克隆。
- 新回归覆盖XML四种标量类型、文本四版本、缺省/非法字节、官方语料声明、所有生成归档、样例261份逐字节回写及LMU8转换。

## 3. 原生专用字段审计

`verification/audit-native-lsb.py`仅静态读取归档，以pylivemaker独立解析和回写；不执行EXE。
候选37个原生归档共3861份LSB，含全部case、focus和official；连同样例共447个不同脚本字节内容。
最终套件另含只读样例上下文归档，仍逐个扫描，`check-kit.py`也强制全部ParamType非零。

| 项目 | 检查与结论 |
|---|---|
| 版本/表尺寸 | 样例和全部候选均为v117、64种指令、22字节mask；与原生加载的64行×22字节布局相符 |
| mask位序/数量 | bit0=PR_NAME、按位递增序列读取；独立解析及字节重建通过，实际组件参数与表一致 |
| mask集合差异 | **P6-KIT4更正**：此轮仅验证位序/布局，遗漏原版缺位nil与空解析器不等价；合成源码须发完整规范行，显式编辑器表保留版本差异。见下文 |
| 比样例多的属性 | Button.CURSOR、Cinema缩放、Img角度/拖影、Timer.PARENT及新特效/Memo/Map/Wave探针等，均列在JSON；这是新增实验覆盖，不是位序偏移 |
| 原生属性上限 | 旧运行时设置171项（0..170）；候选实际启用属性没有越界，表尾未使用位保持0 |
| 公共指令头 | 原生`18A90C`读取Indent/Mute/NotUpdate/LineNumber的4/1/1/4字节，与写出器相符；不输出编辑器Color |
| 标签/引用 | 核对所有Call/Jump页存在且数字标签不越界，LPB初始页存在；官方编译后的引用已链接到LSB |
| 表达式返回 | 非空值表达式末项Assign到`____arg`，符合`17D8F0`；Calc和WhileInit/WhileLoop的纯副作用赋值另核对，不误报为缺结果 |
| 版本门槛 | v117 Flip尾部、StopEvent、GameSave标签及固定/可变数组沿用既有原生布局；样例与生成脚本独立完整解析，未发现新错位 |
| 资源封装 | VF CRC、散文件一致性、LPB/INSTALL.DAT沿用独立检查；只有脚本头偏移4改变 |

候选结果：ParamType零值0、未链接引用0、表达式结果约定异常0、超出旧运行时属性表的实际使用0。
证据：`tmp/p6-kit3/native-audit-candidate.json`；全部mask和活动字段差异保留，不以Player运行成功代替这项检查。

KIT4补充：用户LiveLog双顺序GAL探针及静态`191772 → 17D9F4 → 17DA03`确认ImgNew的PR_DELAY缺位nil读取。
因此上表历史上的“mask差异只是观察”不足以接受合成产物；审计脚本现逐页检查24类规范完整行，
而非仅聚合有值属性的并集。原始版本表仍不要求逐页相同；完整证据见[COMP-KIT4-01](../compatibility.md#comp-kit4-01)。

### 仍需原版确认

- 修正版能否开始自动实验、发声并写出save.dat：静态检查不能关闭黑屏问题。
- 缺省组件属性、原生媒体解码/设备、事件时序、LCM/LMT外观与存档往返仍需用户结果。
- 函数169/170只在新版运行时的named-cinema入口执行；旧前缀归档含共享脚本不等于旧运行时支持这些函数，不能手动在旧版总菜单选择该项。
- Player仍使用既有动态返回值模型；本轮只修编译/序列化，没有用不充分证据改VM的类型强制转换。

## 4. 复现与证据

生成命令沿用`verification/Prepare-Kit.ps1`，输入为原运行时前缀、官方安装包解出的现代LivePlayer、LGPL ffmpeg、样例及官方语料。
生成器临时目录改到`tmp/p6-kit3/`；最终套件在干净提交后生成到`tmp/verify-kit/final-<短提交号>/`。
所有检查日志/反馈ZIP移至`tmp/p6-kit3/`，最终根目录不保留results或演练ZIP，旧实机包不修改。

6M trace必须使用与协调者相同的保存状态：其默认CLI保存目录已有STATUS，与样例随附save.dat不同。
本轮只读复制该输入至`tmp/p6-kit3/trace-6m-coordinator-saves`，输入SHA-256记录在`trace-6m-input.json`。
初次使用样例原始Status时首项菜单晚128ms，已保存差异日志；采用协调者输入后，除实耗性能行及coverage输出路径外，
1117行与`tmp/coord/trace-6m-79c68c4.log`逐行相同，含6000000步、426368ms、556页、停点`00000537.lsb PC181`。
复现参数：`trace <Game.exe> --steps 6000000 --time-ms 36000000 --instant-text --click-ms 50 --save-dir <输入副本>`。
