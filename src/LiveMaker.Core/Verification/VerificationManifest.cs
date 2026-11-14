using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveMaker.Core.Verification;

public sealed record VerificationExperiment(string Id, int Slot, string Title, bool Automatic,
    string Question, string References, string Observation, string Limitation);
public sealed record VerificationAsset(string Path, string Sha256, long Bytes, string Origin);
public sealed record VerificationManifest(int Schema, string KitId, IReadOnlyList<VerificationExperiment> Experiments,
    IReadOnlyList<VerificationAsset> Assets, IReadOnlyList<string> ExpectedScreenshots)
{
    public IReadOnlyList<VerificationFocusVariant> FocusVariants { get; init; } = [];
}
public sealed record VerificationFocusVariant(string Directory, byte StopOnDeactive, int LpbByteOffset);

public static class VerificationCatalog
{
    public const string KitId = "lm3-p6-kit-v1";
    public static IReadOnlyList<VerificationExperiment> Experiments { get; } =
    [
        new("transitions", 10, "Transitions", true, "DifferenceOnly、空 MASKWHITE、几何转场的中间帧有何差异？",
            "COMP-FX-03；research/phase4/transitions.md P4-F01/F02", "相同棋盘背景仅中心变化；空MASKWHITE的diff/reverse四组合，WHITE整屏/差分对照及14种几何效果；外部采集器记录中间帧，save:记录端点。", "SaveScreen不等于转场混合帧；外部帧须按屏幕编号和相对进度配对，不能按启动绝对时间逐像素对齐。"),
        new("compositing", 11, "Compositing", true, "加算256/257/383/510/511的舍入、亮度负数/0/128/255/256、旋转采样是什么？",
            "COMP-FX；design/effects.md、design/presentation.md", "固定色块及1px棋盘，记录getter并逐像素比较GAL。", "不包含字体区域的像素才适合跨机器严比较。"),
        new("midi", 12, "MIDI loop", true, "两个CC111标记选哪个循环点？循环后控制器状态是否延续？",
            "COMP-MEDIA-02；design/audio.md", "合成6秒MIDI于2/4秒放CC111，末段改变音色/CC7/CC64；100ms采样PR_INDEX/PR_PLAYING，共16秒。", "PR_INDEX只能验证循环位置；控制器/混响延续需听感或用户回录，不能由位置数组推出。"),
        new("ogg", 13, "OGG tags and tail", true, "LOOPSTART/LOOPLENGTH生效吗？尾部2048帧是否可听？",
            "COMP-MEDIA-02；design/audio.md", "样例DS-ba12o.ogg从结尾前400ms播放，循环/非循环各采样2秒，保存PR_COUNT/INDEX。", "是否支持PR_INDEX seek本身也是观测值；尾部波形需音频回录，位置不足以证明补静音正确。"),
        new("save-state", 14, "Native v200 state", true, "嵌套Call、局部变量、PushVar、DB、音频和Timer能否原生续行？",
            "COMP-SAVE；design/save.md；research/save-and-cabinet.md §5", "两层Call内保留PushVar/DB/音频/Timer并保存slot14，读档后回调保存slot24的检查变量。", "原版PushVar读入存在静态疑点；原版读新播放器存档尚待用户运行。"),
        new("effects", 15, "Particle fire trails", true, "粒子、火焰、拖影外观及时间推进是否一致？",
            "COMP-CM；design/cinema.md；design/effects.md", "合成ParticleNew/FireNew与移动图像BLURSPAN/BLURDELAY，250/500/1000ms截图。", "随机粒子无共享原生种子，差异图仅供视觉评审，不能把非零像素差直接判成回归。"),
        new("lpm", 16, "LPM BGFile", true, "BGFile是否显示？缺少hover/down/disabled状态时如何回退？",
            "COMP-UI；research/phase4/components.md P4-C08", "合成LPM仅普通图，醒目BGFile；分别普通/选中/禁用截图。", "鼠标hover/down的动态回退还需input实验。"),
        new("defaults", 17, "Omitted defaults", true, "各类组件省略参数后的getter是什么？",
            "research/phase4/components.md §9", "对22种组件仅给Name，读取18种通用/媒体/字体/输入属性并存逗号分隔的值序列。", "没有源的组件可能被原版拒绝；日志/slot缺失也是结果，不假装全部默认值已确认。"),
        new("input", 18, "Mouse and event order", false, "拖出释放捕获、同帧事件顺序、父边界外孩子命中、空状态回退？",
            "COMP-UI-03；design/controls.md", "按屏幕提示拖动/点击，记录sender/事件类型/ParamStr顺序；结束按钮保存slot18。", "自动实验不代替真人输入；每次操作独立记录步骤。"),
        new("interop-load", 24, "Load player slot 14", false, "原版能否读入播放器的slot14并正确调用AfterLoadScript？",
            "COMP-SAVE；design/save.md §原生映射与扩展内容", "在独立interop目录用播放器save.dat，菜单执行GameLoad(14)，slot24保存变量/DB/PopVar/Timer/音频检查。", "失败时保留弹窗、外部截图和未改动的导入save.dat。"),
        new("host", 19, "IME DPI audio checklist", false, "真实中文IME、多DPI、全屏、自定义光标、音频设备是否正确？",
            "REL-M1/M3；COMP-UI-03；design/player.md；design/audio.md", "编辑框+按钮+循环音频场景；填写docs/verification/results-template.json；外部采集记录DPI、坐标和光标热点。", "必须使用新播放器可见窗口；隐藏窗口不能验证IME或真实设备。"),
        new("pause-fade", 25, "Paused fade clock", true, "暂停期间淡出冻结还是继续？",
            "research/phase4-acceptance.md §7.2", "2秒合成WAV；500ms开始1秒MovieStop淡出、600ms暂停、2600ms恢复；每100ms采INDEX/PLAYING/Exists和实际elapsed。", "脚本调度会把目标时刻量化到帧，须用实际elapsed解释结果。"),
        new("repeat-selection", 26, "Repeat confirmation selection", false, "确认动画内重复选择是重入、排队还是丢弃？",
            "research/phase4-acceptance.md §7.1", "标题式双项PrevMenu、1秒确认GAL；记录ONSELECT开始/结束、ONPLAYEND、StackCount和相对tick；场景运行器在100/200/500ms附近重复点击。", "使用可重复的合成标题式菜单；原版真人点击记录实际间隔，不把近似操作时间写成精确100ms。"),
        new("focus", 27, "Focus loss (REL-M2)", false, "LPB StopOnDeactive=0/1如何改变声音、文字和运动的离焦时钟？",
            "REL-M2；COMP-KIT-02", "生成focus-continue/focus-pause两份仅LPB Flag3一字节不同的游戏；有声/渐显/运动场景每100ms记录，失焦5秒再返回。", "P6-FUNC已接入LPB Flag3；需以可见真实时钟验证project/pause/continue三种策略，隐藏虚拟时钟不能证明实际离焦行为。"),
        new("captions", 28, "Caption and atlas geometry", true, "匿名两轴运动、页码、TTF基线、字图边界、空白/未知/重复映射和尾空行如何处理？",
            "FIX-VIS-01/02/03；design/captions.md §4", "合成12x26字图与三种HA对齐，记录WIDTH/HEIGHT；缩略图从1到256的省略Name双轴运动，拍中间/终态和页码1/2。", "完整mes-control由--official-dir构建；真实样例状态栏用Prepare-SampleContext。生成的官方字节码经格式与Player验证，原版执行仍待用户。"),
        new("transient-save", 29, "Prepare transient save", true, "原生槽位保存临时背景引用但不保存mem像素时，冷/暖读档怎样呈现？",
            "FIX-SAVE-01；COMP-FIX-04", "创建mem:__workscr.gal背景并GameSave29；不写save:副本。另从冷启动/新菜单覆写mem后读取，回调拍读入/清理/恢复三张图。", "最小探针与official-mes-control附带v138槽位的完整上下文分别记录，不把合成探针当成官方流程的原生结果。"),
        new("transient-load", 30, "Load transient slot 29", false, "关闭重开与同进程新菜单背景是否造成不同读档画面？",
            "FIX-SAVE-01；COMP-FIX-04", "菜单选cold或先创建NEW MENU mem再load，记录FileExists及三张截图到slot30。", "冷启动须使用刚生成slot29的save.dat；原版结果由用户执行。"),
        new("movie-missing", 31, "Missing Movie source", false, "Movie源文件不存在时，原版弹窗、终止、保留停止对象还是继续等待？",
            "COMP-ACC2-01；research/phase4-acceptance.md §8", "Movie前写slot31检查点；创建不存在的missing-probe.avi，记录立即存在性/PLAYING与ONPLAYEND，再限时5秒等待PLAYING结束，满5秒记录最终属性/截图并覆盖slot31。", "人工项目；可能弹窗阻塞。条件等待最多5秒，需结合wait_ms及最终PLAYING区分立即继续与超时；同进程前景弹窗由采集器另截图。")
    ];

    public static void WriteManifest(string path, VerificationManifest manifest) =>
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, VerificationJson.Readable.VerificationManifest));
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(VerificationManifest))]
[JsonSerializable(typeof(VerificationComparison))]
[JsonSerializable(typeof(VerificationFocusVariant))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal partial class VerificationJson : JsonSerializerContext
{
    public static VerificationJson Readable { get; } = new(new JsonSerializerOptions
    { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}
