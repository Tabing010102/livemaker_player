using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveMaker.Core.Verification;

public sealed record VerificationExperiment(string Id, int Slot, string Title, bool Automatic,
    string Question, string References, string Observation, string Limitation);
public sealed record VerificationAsset(string Path, string Sha256, long Bytes, string Origin);
public sealed record VerificationManifest(int Version, string KitId, IReadOnlyList<VerificationExperiment> Experiments,
    IReadOnlyList<VerificationAsset> Assets, IReadOnlyList<string> ExpectedScreenshots)
{
    public const int CurrentVersion = 1;
    public IReadOnlyList<VerificationFocusVariant> FocusVariants { get; init; } = [];
    public IReadOnlyList<VerificationEntryPoint> EntryPoints { get; init; } = [];
}
public sealed record VerificationFocusVariant(string Directory, byte StopOnDeactive, int LpbByteOffset);
public sealed record VerificationEntryPoint(string Id, string Directory, bool NativeAvailable, string? BlockedReason);

public static class VerificationCatalog
{
    public const string KitId = "lm3-p6-kit-v2";
    public static IReadOnlyList<VerificationExperiment> Experiments { get; } =
    [
        new("transitions", 10, "Transitions", true, "DifferenceOnly、空 MASKWHITE、几何转场的中间帧有何差异？",
            "COMP-FX-03；docs/design/effects.md P4-F01/F02", "相同棋盘背景仅中心变化；空MASKWHITE的diff/reverse四组合，WHITE整屏/差分对照及14种几何效果；外部采集器记录中间帧，save:记录端点。", "SaveScreen不等于转场混合帧；外部帧须按屏幕编号和相对进度配对，不能按启动绝对时间逐像素对齐。"),
        new("compositing", 11, "Compositing", true, "加算256/257/383/510/511的舍入、亮度负数/0/128/255/256、旋转采样是什么？",
            "COMP-FX；design/effects.md、design/presentation.md", "固定色块及1px棋盘，记录getter并逐像素比较GAL。", "不包含字体区域的像素才适合跨机器严比较。"),
        new("midi", 12, "MIDI loop", true, "两个CC111标记选哪个循环点？循环后控制器状态是否延续？",
            "COMP-MEDIA-02；design/audio.md", "合成6秒MIDI于2/4秒放CC111，末段改变音色/CC7/CC64；100ms采样PR_INDEX/PR_PLAYING，共16秒。", "PR_INDEX只能验证循环位置；控制器/混响延续需听感或用户回录，不能由位置数组推出。"),
        new("ogg", 13, "OGG tags and tail", true, "LOOPSTART/LOOPLENGTH生效吗？尾部2048帧是否可听？",
            "COMP-MEDIA-02；design/audio.md", "样例DS-ba12o.ogg从结尾前400ms播放，循环/非循环各采样2秒，保存PR_COUNT/INDEX。", "是否支持PR_INDEX seek本身也是观测值；尾部波形需音频回录，位置不足以证明补静音正确。"),
        new("save-state", 14, "Native v200 state", true, "嵌套Call、局部变量、PushVar、DB、音频和Timer能否原生续行？",
            "COMP-STEP4B；docs/verification/README.md#实验索引；docs/archive/docs/research/save-and-cabinet.md §5", "两层Call内保留PushVar/DB/音频/Timer并保存slot14，读档后回调保存slot24的检查变量。", "原版PushVar读入存在静态疑点；原版读新播放器存档尚待用户运行。"),
        new("effects", 15, "Particle fire trails", true, "粒子、火焰、拖影外观及时间推进是否一致？",
            "COMP-CM；design/cinema.md；design/effects.md", "合成ParticleNew/FireNew与移动图像BLURSPAN/BLURDELAY，250/500/1000ms截图。", "随机粒子无共享原生种子，差异图仅供视觉评审，不能把非零像素差直接判成回归。"),
        new("lpm", 16, "LPM BGFile", true, "BGFile是否显示？缺少hover/down/disabled状态时如何回退？",
            "COMP-UI；docs/formats/lpm.md；docs/archive/docs/research/phase4/components.md P4-C08", "合成LPM仅普通图，醒目BGFile；分别普通/选中/禁用截图。", "鼠标hover/down的动态回退还需input实验。"),
        new("defaults", 17, "Omitted defaults", true, "各类组件省略参数后的getter是什么？",
            "docs/design/controls.md；docs/archive/docs/research/phase4/components.md §9", "对22种组件仅给Name，读取18种通用/媒体/字体/输入属性并存逗号分隔的值序列。", "没有源的组件可能被原版拒绝；日志/slot缺失也是结果，不假装全部默认值已确认。"),
        new("input", 18, "Mouse and event order", false, "拖出释放捕获、同帧事件顺序、父边界外孩子命中、空状态回退？",
            "COMP-UI-03；design/controls.md", "按屏幕提示拖动/点击，记录sender/事件类型/ParamStr顺序；结束按钮保存slot18。", "自动实验不代替真人输入；每次操作独立记录步骤。"),
        new("interop-load", 24, "Load empty-stack save", false, "原版与播放器能否依次读入空栈槽48、24并执行读档回调？",
            "COMP-SAVE；design/save.md §原生映射与扩展内容", "在回调内Push、修改、Pop，slot24保存变量/DB/Timer/音频观察并可再次读回。", "非空PushVar槽14另作对照；保留错误窗、截图和导入文件。"),
        new("host", 19, "IME DPI audio checklist", false, "真实中文IME、多DPI、全屏、自定义光标、音频设备是否正确？",
            "REL-M1/M3；COMP-UI-03；design/player.md；design/audio.md", "编辑框+按钮+循环音频场景；填写docs/verification/results-template.json；外部采集记录DPI、坐标和光标热点。", "必须使用新播放器可见窗口；隐藏窗口不能验证IME或真实设备。"),
        new("pause-fade", 25, "Paused fade clock", true, "暂停期间淡出冻结还是继续？",
            "docs/verification/README.md#实验索引；docs/archive/docs/research/phase4-acceptance.md §7", "2秒合成WAV；500ms开始1秒MovieStop淡出、600ms暂停、2600ms恢复；每100ms采INDEX/PLAYING/Exists和实际elapsed。", "脚本调度会把目标时刻量化到帧，须用实际elapsed解释结果。"),
        new("repeat-selection", 26, "Repeat confirmation selection", false, "确认动画内重复选择是重入、排队还是丢弃？",
            "COMP-STEP4-INPUT；docs/verification/README.md#实验索引；docs/archive/docs/research/phase4-acceptance.md §7", "标题式双项PrevMenu、1秒确认GAL；记录ONSELECT开始/结束、ONPLAYEND、StackCount和相对tick；场景运行器在100/200/500ms附近重复点击。", "使用可重复的合成标题式菜单；原版真人点击记录实际间隔，不把近似操作时间写成精确100ms。"),
        new("focus", 27, "Focus loss (REL-M2)", false, "LPB StopOnDeactive=0/1如何改变声音、文字和运动的离焦时钟？",
            "REL-M2；COMP-KIT-02", "生成focus-continue/focus-pause两份仅LPB Flag3一字节不同的游戏；有声/渐显/运动场景每100ms记录，失焦5秒再返回。", "P6-FUNC已接入LPB Flag3；需以可见真实时钟验证project/pause/continue三种策略，隐藏虚拟时钟不能证明实际离焦行为。"),
        new("captions", 28, "Caption and atlas geometry", true, "匿名两轴运动、页码、TTF基线、字图边界、空白/未知/重复映射和尾空行如何处理？",
            "FIX-VIS-01/02/03；docs/verification/README.md#caption-probes", "合成12x26字图与三种HA对齐，记录WIDTH/HEIGHT；缩略图从1到256的省略Name双轴运动，拍中间/终态和页码1/2。", "完整mes-control由--official-dir构建；真实样例状态栏用Prepare-SampleContext。生成的官方字节码经格式与Player验证，原版执行仍待用户。"),
        new("transient-save", 29, "Prepare transient save", true, "原生槽位保存临时背景引用但不保存mem像素时，冷/暖读档怎样呈现？",
            "FIX-SAVE-01；COMP-FIX-04", "创建mem:__workscr.gal背景并GameSave29；不写save:副本。另从冷启动/新菜单覆写mem后读取，回调拍读入/清理/恢复三张图。", "最小探针与official-mes-control附带v138槽位的完整上下文分别记录，不把合成探针当成官方流程的原生结果。"),
        new("transient-load", 30, "Load transient slot 29", false, "关闭重开与同进程新菜单背景是否造成不同读档画面？",
            "FIX-SAVE-01；COMP-FIX-04", "菜单选cold或先创建NEW MENU mem再load，记录FileExists及三张截图到slot30。", "冷启动须使用刚生成slot29的save.dat；原版结果由用户执行。"),
        new("movie-missing", 31, "Missing Movie source", false, "Movie源文件不存在时，原版弹窗、终止、保留停止对象还是继续等待？",
            "COMP-ACC2-01；docs/verification/README.md#实验索引；docs/archive/docs/research/phase4-acceptance.md §8", "Movie前写slot31检查点；创建不存在的missing-probe.avi，记录立即存在性/PLAYING与ONPLAYEND，再限时5秒等待PLAYING结束，满5秒记录最终属性/截图并覆盖slot31。", "人工项目；可能弹窗阻塞。条件等待最多5秒，需结合wait_ms及最终PLAYING区分立即继续与超时；同进程前景弹窗由采集器另截图。"),
        new("db-delete", 32, "DBDelete return", true, "删除成功的返回值是否符合手册？", "FUNC-2；docs/verification/README.md#function-probes", "删除[11,22]的第0行，记录返回值、行数、游标和值。", "返回FALSE但行数1/值22是原版疑似缺陷，不等同删除失败。"),
        new("named-cinema", 33, "Named Cinema v113", false, "命名片段修改是否隔离实例、大小写及前驱链端点？", "FUNC-4；docs/verification/README.md#function-probes", "自写v113 LCM两轨前驱链；两个实例共享源；修改左侧SOURCE/STARTX/NAME，三个阶段截图。", "必须使用官方安装包新版运行时；旧样例缺函数169/170。"),
        new("particle-modes", 34, "Star Fluff Twister", true, "补充模式的轨迹、DURATION及GAL/LMT寿命？", "VIS-M2/M4；design/particles.md §6", "两排三种模式；250/500/1000/3000ms截图及Exists/Playing；slot34保留250ms检查点。", "原版随机初态不同；逐粒子相等不是验收标准。"),
        new("visual-restore", 35, "Restore visual checkpoint", false, "原版是否重建粒子/火焰而不是续存？", "VIS-M4", "重启导入slot34，读后16/250/1000ms截图。", "精确状态、Memo caret/scroll依赖播放器companion；自动检查点不含真人选区。"),
        new("visual-input", 36, "Map Memo Wave input", false, "地图边界与重叠优先、多行IME、Wave命中？", "VIS-M3", "矩形/椭圆/凹多边形地图；记录MAPIN/OUT/SELECT与Wave点击及Memo文本。", "真人输入；原生VCL外观不同不能直接判功能失败；地图资源组合由原版冒烟探针另行判读。"),
        new("cabinet-wait", 37, "Cabinet suspended event", true, "等待中的事件、100ms Timer与柜内文字如何保存？", "SF-03；docs/verification/README.md#实验索引；docs/archive/docs/research/phase5-saveflow.md §6", "通知内200ms Wait，150ms另一Timer触发保存；slot37后独立重启。", "以通知时间线判断保存时实际调度位置，不假定Timer必在精确150ms打断。"),
        new("cabinet-restore", 38, "Restore cabinet and timer", false, "读档后Timer重新计时还是保留余量？", "SF-03", "slot37读后等待2秒再LoadCabinet，保存通知序列、文本及截图。", "新播放器companion与原生格式的Timer余量可能不同。"),
        new("audio-stress", 39, "Audio seek and streaming", true, "换曲/中尾seek/暂停淡出与大图加载是否缺音？", "PERF-M2；MEDIA-M1", "OGG/MIDI各以20ms目标间隔记录INDEX/COUNT/PLAYING；大图2048平方。", "虚拟时钟不验证设备欠载；另由用户以真实时钟听两版。"),
        new("video", 40, "DirectShow video and compressed audio", false, "视频同步、overlay、暂停/末帧/点击/淡出是否一致？", "MEDIA-M2", "DirectShow的MPG/AVI普通与overlay；时间码/1Hz短音、暂停、MediaPlay、MovieStop；WMA/MP3声音。", "UseWMP=0；只在DirectShow overlay轮测试视频点击删除；完整页使用Wait=FALSE+显式淡出等待；原版自然结束ONPLAYEND的重复触发与Player单边沿差异留第四步。"),
        new("host-functions", 41, "Dialogs IME URL wallpaper", false, "Unicode对话框、取消值、IME及宿主交互？", "FUNC-3", "三个对话框确认/取消，IME与Alert；打开example.com，临时合成壁纸。", "引导先备份壁纸，finally恢复；路径只选择套件内测试文件。"),
        new("memo-restore", 42, "Restore Memo selection", false, "真人Memo的caret/滚动与事件是否恢复？", "VIS-M4", "导入visual-input/36的存档，保存500ms截图和slot42。", "原版是否持久化caret/滚动由截图确认；播放器companion保留这些字段。"),
        new("midi-listen", 43, "MIDI bank listening", false, "系统gm.dls与原版mapper音色/响度/效果？", "MIDI-M1；design/audio.md", "DS-ba04和深层BGM各前10秒；显式CC91/93合成MIDI。", "固定设备/Windows音量；不自动录全系统音频。@MidiPort缺失时记录-999。"),
        new("midi-state", 44, "MIDI sustained state", false, "暂停/循环是否重触发旧音、控制器是否延续？", "MIDI-M2", "program/CC7/11/64、RPN pitch range、bend；跨3秒长音；slot46保留3秒输入，slot44保存暂停/循环后观测。", "GM reset、尾音和滤波须真人听感；日志只证明位置。"),
        new("midi-restore", 45, "Restore MIDI midpoint", false, "中点重启后长音与后续新音是否正确？", "MIDI-M2", "导入slot46，slot45记录6秒恢复序列。", "快速seek不重放旧音；区分乐谱空隙与欠载。"),
        new("video-wmp", 47, "WMP WMV video", false, "WMP WMV的暂停、overlay、重播和淡出如何表现？", "MEDIA-M2；COMP-NATIVE-P6-R4", "独立UseWMP=1进程完整执行WMV normal/overlay、暂停、MediaPlay、MovieStop并保存slot47；原版和Player均不点击视频。", "WMP视频表面不进入原生GAL；使用窗口截图/听感判断画面，不能以黑GAL判播放失败；原版点击由WMP子窗口接收并出现控制条，不派发对象点击，故不把点击作为slot47对照操作；Wait=TRUE停滞及WMP ONPLAYEND重复触发另由Sweep判别。")
    ];

    public static void WriteManifest(string path, VerificationManifest manifest) =>
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, VerificationJson.Readable.VerificationManifest));

    internal static VerificationManifest ReadManifest(string path)
    {
        var manifest = JsonSerializer.Deserialize(File.ReadAllText(path), VerificationJson.Default.VerificationManifest)
            ?? throw new InvalidDataException("Missing kit manifest.");
        if (manifest.Version != VerificationManifest.CurrentVersion) throw new InvalidDataException("Unsupported verification manifest version.");
        return manifest;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(VerificationManifest))]
[JsonSerializable(typeof(VerificationComparison))]
[JsonSerializable(typeof(VerificationFocusVariant))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal partial class VerificationJson : JsonSerializerContext
{
    public static VerificationJson Readable { get; } = new(new JsonSerializerOptions
    { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}
