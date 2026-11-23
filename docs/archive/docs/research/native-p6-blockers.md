# P6-NATIVE：原版阻塞调查（2026-11-15）

本页保留第1轮调查。协调者已运行`b46310e`，automatic/LPB/LPM获得原生确认；
后续TpWord、媒体流、设备输入和循环检查点修复及两个IDA会话见[第2轮记录](native-p6-round2.md)。

证据根 `tmp/p6-native/`。用户原生结果为 `tmp/verify-kit/final-bed8622/results/`，
27次尾行汇总 `tmp/coord/full-run-native-scan.txt`。本轮原版运行次数为0；执行验收使用自建I386替身。
IDA仅一个会话：**`p6-native-sample`**，`tmp/Game_runtime.exe`，ImageBase=`10000`，
SHA256=`6adbac5809bf3decb748de13f6b2f55764ca7641c42cbb735eeb2cfc1598ef79`。
DLL及新版/Debug EXE仅离线扫描；未打开第二会话。

## A. LPB：已确认的构建错误

`OfficialVerificationBuilder`原先只将InitialScript变成`.lsb`，保留了LPR EndPage的`.lsc`。
用户退出错误 `ノベルシステム\■終了時.lsc:ファイルがありません.` 与此逐字对应。
修复同时正规化两个页面字段；`LpbWriter.WriteLinked`在构建时验证指向归档内实际LSB。
通用`Write`继续可往返读取原始格式；LPR直接加载也不被编译包的规则替换。

LPB定义中页面引用只有`init_lsb`、v110+的`exit_lsb`；后者可以为空。ProjectDirectory是注册表/项目标识，
AudioFormats是扩展名表，提示文字、状态变量字符串、文件夹尾表不是页面字段。
不能把普通字符串或LSB事件表达式中的所有`.lsc`盲改成`.lsb`：样例事件字符串同样使用`.lsc`。
独立`check-kit.py`和`audit-native-lsb.py`均检查init/exit扩展名与归档成员，覆盖变体及smoke。
测试覆盖错误源页、缺失编译页、可空出口、路径大小写及普通状态字符串不被重写。

置信度：**确定**。正常退出仍待协调者在两个运行时确认。

## B1. 合成XML LPM：已确认的版本混用

独立调查 `survey-inputs.py`、`lpm-survey.json`、`commands-survey.json`：

| 语料 | LPM | PrevMenuNew命令 |
|---|---|---|
| 样例 | 27个XML，全部Version200 | 9处 |
| 合成套件 | probe/repeat两个XML，错误Version106 | 3处 |
| 官方demo | 二进制100×3、106×1，精确解析至EOF | 6处 |

`1919EC`创建`TLivePrevMenu(1373B4)`并调用共同属性应用器`18FF50`；SOURCE经`137C54`、
`136C4C`到`10E180`。该函数先识别`LivePrevMenu`二进制签名，否则走XML。
**`10E24C`读取XML Version，`10E256`比较200，低于200经`10E264/10E269`构造并抛异常。**
所以XML中的106不是“兼容旧二进制版本”，而是必然被拒绝的输入。

`10D3C8`读取按钮XML，坐标等有默认值；缺省CapMask=0、CapMaskLevel=128、Group=0。
`10E490`/`10DB74`是独立的二进制100–106读取路径。修复两个合成XML为200，审计拦截XML<200。
保存的离线汇编见`native-assembly.txt`。

置信度：**确定输入错误及拒绝路径**；用户automatic停在lpm(4)、repeat停在repeat-selection(7)直接吻合。
修复后能否走完后续实验必须通过新原版冒烟确认，不能从旧exit=0/LiveLogFinal推定。

## B2. 官方白屏：与B1不是同一个拒绝路径，尚待判别

用户尾点是`ノベルシステム\プレビューメニュー\■選択実行.lsb(71)` Wait，已越过创建。
四个LPM是二进制且与官方原件一致；所有非空按钮资源路径按LPM目录解析均存在，
见`official-lpm-resource-links.json`。官方PrevMenuNew参数与样例具有相同编辑器行布局，
标题通过ParamStr传入`背景`父对象和`ＧＴＥタイトルメニュー.lpm`，而不是合成页的stage。

原版静态链：

- `136C4C`读取并创建内部项；`136F93..136F9B`将加载项`+18h`普通Path写入图像SOURCE，
  `136FA1..136FA8`设置初始Index。普通图并非设计上只在hover时加载。
- `1385E8`更新活动项；`138CE7`先写新index，再按正常/禁用/按下状态选图及预览。
  内部图元通过共同子树绘制`16CB58..16CC6F`，不能套用普通兄弟名称比较推断全部内部层级。
- “Version106 XML被拒绝”无法解释官方标题白屏，也不能仅以有hover图就认定普通资源丢失。
  标题背景、父对象、柜/Flip与LPM自身仍需分开定位。

四个约4秒的判别项：

| id | 控制变量 / 用途 |
|---|---|
| lpm-sample-xml | 原样例XML+资源、我们编译的完整PrevMenuNew行，前台直接创建 |
| lpm-official-binary | 官方二进制标题LPM+原图，前台直接创建，移除剧情/父背景/Flip上下文 |
| lpm-official-xml | 同一官方LPM字段等价转XML200，路径目录保持不变 |
| lpm-official-image | 同一标题第一项普通GAL直接ImgNew，隔离普通图解码/显示 |

两种官方运行时的完整标题入口另各跑一次：标题Wait截图→关窗→识别预期确认→出口页Calc→exit0。
近乎全白的标题会被标成stopped；PNG仍需核查六个菜单项和背景，启发式检测不等于视觉一致性。
目前置信度：**能排除B1及资源路径缺失；官方白屏根因开放**，没有把猜测写成修复。

## C. Movie后端、格式和崩溃边界

- `191C3C`创建`TLiveVideo(132EF0)`，应用属性后调用播放状态setter `133A9C`。
  `133B17 → 19F574`按全局UseWMP选择`19E918`（TDsVideoItem）或`19ECB8`（TWmVideoItem）。
- `1B45C4`读取INI，`1B4662..1B4674`为`Video/UseWMP`；默认路径为DirectShow。
  官方手册本地转录 `tmp/notes/manual/menu_scenario.txt:584–587`明确规定
  `game.ini`中的`[Video]UseWMP=1`回退。
- DirectShow路径从EXE `19EA4E`调用动态`liveVidmanAdd`，DLL `10002070→10005AC0`，
  根据合成/overlay选择`10005EF0`/`10007410`。DLL `100063F1`、`1000776D`调用CoCreateInstance；
  CLSID=`e436ebb3-524f-11ce-9f53-0020af0ba770`（FilterGraph），IID=`56a868a9-0ad4-11ce-b03a-0020af0ba770`。
  `sample-dll-survey.txt`保留导出、IAT、GUID及汇编。不是MCI，也不是Player的FFmpeg后端。
- MPEG/AVI/WMV等容器不等于内置解码器承诺。实际解码与渲染取决于本机32位DirectShow过滤器；
  官方文档对WMV/WMA还要求Windows Media Player。AVI内MPEG4是否有解码器不能由`.avi`后缀保证。

用户MPG在Movie创建尾点后以`0xCFFFFFFF`退出；没有异常栈/HRESULT，**尚不能静态锁定故障过滤器或指令**。
不能将此退出码误读为“原版不支持MPEG-1”。新增BI_RGB/bgr24+PCM的无压缩AVI控制，降低解码器依赖；
可播放性仍待原版确认。原三种编码保留，分别独立进程；Sweep另有WMP-WMV、MPG-overlay、MPG-loose对照。
后两项区分合成渲染器与归档流路径；每页仅播一个格式，产slot40和一张逻辑截图。

Debug版离线发现`TFormDebug`、`debugdata\`、`liveplay.log`及页/行相关结构，但未确认独立启动参数契约，
本包未把它当成已知可用诊断入口。静态调查`debug-survey.txt`供后续需要时继续。

## 开放的Player事项

用户报告的`VM save supplement does not match the native slot`和Menu默认220宽/滚动条继续追踪；
先取得完整原版参考。此轮没有Player/VM行为修复。原版参考尚未完成验收，不能把替身成功当成原版成功。
