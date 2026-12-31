LiveMaker 3 Player @VERSION@ — Windows x64 使用说明

开始游戏
  1. 需要 Windows 10 或 11（x64）、可用的 OpenGL 3.3 显卡驱动，以及能显示
     游戏文字的系统字体。无需安装 .NET，无需日文系统区域或 Locale Emulator。
  2. 完整解压下载的 win-x64 压缩包（ZIP 或 7z）。播放器与游戏可以放在不同目录。
  3. 把自己的 LiveMaker 3 游戏 EXE 或游戏文件夹拖到 LiveMaker.Player.exe
     的图标上即可游玩。双击播放器会显示启动器，可打开游戏或从最近列表开始。
     可以拖含 Game.exe / 数据归档的目录，也可以拖含 live.lpb 或 live.lpr 和
     启动脚本的资源目录。请保持游戏文件及分卷的原始目录结构。
     启动器会列出最近游戏；列表中右键可打开游戏目录或复制路径，右上角可切换界面主题和语言，
     底部会显示常用快捷键速览。
  4. 也可在播放器目录打开 PowerShell，执行（把示例路径换成自己的）：
       .\LiveMaker.Player.exe 'D:\我的游戏\My Game\Game.exe'
       .\LiveMaker.Player.exe 'D:\我的游戏\My Game' --fullscreen
     --scale 1.5 设置初始缩放；--no-audio 关闭声音输出。
     要查看全部参数：.\LiveMaker.Player.exe --help --log "$env:TEMP\lm-help.txt"
     然后用记事本打开 %TEMP%\lm-help.txt。

存档、设置和日志
  每款游戏的数据默认保存在游戏文件夹内的 lmplayer_data\：
    save\save.dat 是存档，snapshots\ 存放会话快照，screenshots\ 存放截图，
    player-settings.json 保存本游戏设置，cache\ 存放字体索引 fonts.json 和
    快照内容哈希 snapshot-sha256.json。
  播放器目录的 data\ 存放全局 settings.json、recent-games.json、logs\player.log；
  该目录不可写时改用 %LOCALAPPDATA%\LiveMakerPlayer\ 并告警一次。
  可通过 F3「文件 → 存档位置…」或 savedir 切换模式，或在窗口中指定自定义目录。
  「播放器数据目录」模式将每款游戏的数据放在 data\saves\ 下，按游戏目录的绝对路径
  区分；移动游戏后可能看到空槽位。「游戏默认」模式直接读写游戏目录的 save.dat，
  首次覆盖前自动备份到 lmplayer_data\save.dat.orig.bak。其他模式在目标存档缺失时
  只读导入原版 save.dat。存档目录不可写时，自动改用 %LOCALAPPDATA%\LiveMakerPlayer\saves\
  下该游戏的目录。更改存档位置需要重启播放器，在当前窗口重新启动游戏仍使用当前目录。
  也可启动时加 --save-dir 'D:\我的存档\游戏A'，为每款游戏选一个独立目录。
  日志每次启动播放器进入游戏时会覆盖，同一窗口重新启动游戏会继续记录。默认只记 info 及以上。排查问题时可加
  --file-log-level debug（或 trace）；--log 'D:\日志\game.log' 指定其他文件。

游戏窗口快捷键
  Ctrl+Shift+R：在当前窗口重新启动游戏。也可选 F3 → 文件 → 重新启动游戏…，或在
    控制台输入 restart。确认框默认取消。确认后从头开始，未保存的进度会丢失。
    游戏内存档、已读和解锁进度保留。窗口大小、全屏、音量、静音、语言和字体保持，
    游戏速度回到启动值。重新启动时会重读游戏和译包，跳过启动参数指定的自动读档。
  F11 或 Alt+Enter：切换无边框全屏。Ctrl+M：一键静音或恢复音量。Ctrl 加主键盘的
    =/+ 或 - 键：逐档调整窗口大小（50%、75%、100%、150%、200%）。Alt+F4 关闭游戏。
  F4：在标题栏循环显示性能信息（帧率 → 脚本状态 → 系统资源 → 关闭）。调整缩放或
    游戏速度后，标题栏也会显示当前倍率和实际速度。
  F6：开关本地化面板；F7：切换游戏语言；F8：打开字体选择窗口（✓ 是当前项）。
    单击预览，双击或 Enter 确认，Esc 取消。选择按游戏语言记住；Shift+F8
    循环切换字体。F9：重载译文；F10：开关布局边框。
  F12 或 F3 控制台的 shot：截图保存到当前游戏数据目录的 screenshots 子目录。
    F3 → 文件 → 截图另存为… 可选其他 PNG 路径；「打开截图文件夹」可直接查看。

F3 调试控制台（交互游玩）
  F3 显示或隐藏控制台。常用操作都在菜单栏里（截图、全屏、窗口大小、声音、速度、
    帧率、游戏语言、字体、日志级别、变量修改器）；点菜单时日志里会显示对应
    的命令。命令行可用 ↑↓ 翻历史、Tab 补全，下方即时提示用法；日志可查找、
    清屏和切换自动换行。输入 help 查看分类命令与快捷键，help font 查看具体
    用法和示例。界面默认跟随系统语言；lang zh 或 lang en 切换控制台语言。
    language 切换的是游戏译文，font pick 打开字体选择窗口。
  Windows 10/11 默认跟随系统应用模式。启动器或「帮助 → 界面主题」可选跟随系统、浅色、
    深色，所有游戏共用。输入 theme 查询，theme auto、theme light、theme dark 切换。
    启动参数 --theme auto|light|dark 只对本次运行生效。系统高对比度优先。
  「游戏 → 声音 → 音量设置…」或 volume edit 打开「声音设置」窗口。拖动滑条可实时
    试听，松开或关闭时保存。Ctrl+M 切换静音并保留音量；静音时仍可调节，设为正数
    会取消静音。声音菜单可选 100%、75%、50%、25% 或恢复 100%。控制台仍可用
    volume +10、volume -10 微调，用 mute on、mute off 开关静音。
  要换游戏，用「文件 → 打开游戏…」、最近列表，或把游戏 EXE、游戏目录拖进
    游戏窗口，确认后切换。
  变量修改器（Ctrl+E 或 vars）：左侧按全局、永久、局部、系统、数据表等分类；
    可按名称或按值搜索。数字按数值匹配，也可写 >100、<=5、!=0、10..20，数组
    元素也会搜到；有译文时可按原文或译文搜索字符串；译包带变量译名时另有「译名」
    列。点列标题或右键列标题排序。数组和数据表以网格显示。
    不知道名字的变量可用快照来找：先点「记录快照」，在游戏里让数值变化，再在
    「对比」里选「增加」「减少」等；勾选「仅当前结果」再记录可逐步缩小范围。
    Ctrl/Shift 点选或 Ctrl+A 多选后，可用「批量修改」设值、加减乘、布尔取反，
    也可批量锁定；Ctrl+Z / Ctrl+Y 撤销、重做。值约每 0.35 秒刷新一次，取消勾选
    「自动刷新」可暂停。锁定后脚本对该值的修改无效，读档后仍生效，只在本次运行中
    有效。重新启动游戏会清除锁定、对比快照、编辑草稿和撤销记录。
  帧率与游戏速度：默认 60 FPS、垂直同步关、1 倍速。可用菜单或 fps / vsync / speed
    调整（fps unlimited 解除帧率上限；speed 支持 0.01–100×、max 最高速和自定义
    速度窗口）。调速时游戏计时、文字和转场会随之加快，声音和视频仍按原速播放。
  「游戏 → 缓存」有 32 / 64 / 128 / 256 / 512 MiB 五档（默认 128 档），闲置
    30 秒后自动释放未使用的缓存；当前画面正在使用的资源会保留，用量可能略高于上限。
    选「缓存设置…」或输入 cache edit 可查看用量、改各项上限和闲置时间；
    cache default 恢复默认，cache idle off 关闭闲置释放。这些选择全局记住。
    在此菜单选「执行完整 GC」或输入 gc，可立即释放空闲内存并查看清理前后的占用。
  「游戏 → 省内存模式（重启播放器后生效）」或 memsaver on / memsaver off：更积极地回收
    并归还空闲内存，适合占用内存较大的游戏（可能会偶尔多一点短暂停顿）。
  日志级别平时保持默认（info）即可；排查问题时可用下拉框或 level / filelevel /
    raylevel 调为 debug 或 trace。启动参数支持 --log-level、--file-log-level、
    --raylib-log-level（后两项也读取环境变量 LM_FILE_LOG_LEVEL、LM_RAYLIB_LOG_LEVEL）。

会话快照（F3 → 文件 → 会话快照…）
  保存当前这一刻的完整游戏状态，恢复后从同一画面原样继续，包括正在显示的
    文字、转场和动画。它与游戏自己的存档分开，随时可以保存，不受游戏是否
    允许存档的限制。恢复后，游戏内的存档、已读和解锁进度照常使用正常存档，
    不会被快照回退。
  快照只能用同一版本的播放器恢复；游戏、译文或字体文件改变后不能恢复。
    游戏弹出对话框、正在播放视频、按住键鼠或输入法正在输入时不能保存。每次恢复
    前，当前进度会自动另存一份「恢复前自动保存」。
  重新启动游戏前会尝试另存一份「重启前自动保存」。成功后可在「自动保存」筛选中
    查看，或输入 snapshot restore before-restart 恢复。每次成功保存都会覆盖上一份
    重启前快照。若正在播放视频、输入法组字、尚未进入游戏或写入失败，会跳过备份并
    继续重启。请留意重启后的提示，恢复前核对保存时间。
  窗口上方可筛选全部、手动保存或自动保存。选中一项后，可在右侧输入或清空
    备注，按回车或点「保存备注」。备注最多 200 个字符。按 Esc 放弃草稿。
  控制台输入 snapshot save "进线前" 可带备注保存，snapshot note 编号 新备注
    可修改备注，snapshot note 编号 可清空备注。snapshot list 列出全部快照，
    加 manual 或 auto 可只看手动或自动保存。输入 snapshot restore 编号 恢复。
  快照文件在当前游戏数据目录的 snapshots 子文件夹里，默认位于游戏文件夹内的
  lmplayer_data\snapshots\。

外置翻译（VNTT JSON）
  1. 导出：
       .\tools\lmplayer.exe export-vntt 'D:\我的游戏\My Game' 'D:\译文\zh-Hans' --lang zh-Hans --display-name 简体中文
  2. 翻译：把 zh-Hans\translate\ 交给翻译软件。里面的 scripts\、literals.json、
     variables.json 都是 VNTT 数组；翻译 message 和人名 name/names，保持条目顺序和
     {{LV:…}} 标记。variables.json 是变量修改器「译名」列显示的变量译名。
     meta\ 和 manifest.json 不需要翻译。
  3. 载入：用 F6「载入其他位置的译文…」或把文件夹拖进游戏窗口。可以选语言目录
     （译好的文件按原路径放回 translate\）、翻译软件的输出文件夹（以文件夹名作为
     语言名），或含多个语言目录、含 translations 子目录的文件夹。也可以把语言目录
     放进游戏目录的 translations\，或在启动时指定：
       .\LiveMaker.Player.exe 'D:\我的游戏\My Game' --translations 'D:\译文' --lang zh-Hans
     --translations 指向语言目录的上一级，--lang 填语言目录名。
      播放器按游戏记住来源和语言；F7 切回原文，改好译文按 F9 重载。离线回填脚本用
      .\tools\lmplayer.exe import-vntt，参数见 help import-vntt。

多媒体替换包
  用于单独替换图片、音频等媒体资源（无需改包）。把含 assets.json 或 files\ 的
  替换包目录拖入游戏窗口，或在 F3「本地化 → 多媒体替换包」中添加、移除和清空。
  启动时也可用 --asset-pack 'D:\媒体包' 挂载；导出或打包资源可用
  tools\lmplayer.exe export-media / import-media。

外部 Agent 控制接口
  面向自动化脚本和 AI 助手（仅限本机访问，普通游玩无需开启）。
  在 F3「工具 → Agent 控制接口…」中可按需开关本地 CLI（lmplayer ctl）或 MCP
  （stdio / 本地 HTTP）连接，查看最近请求，并随时切换只读模式或暂停外部控制。

声音与视频
  WAV、Ogg Vorbis 和 MIDI 无需额外组件。MIDI 默认使用 Windows 自带的
  %WINDIR%\System32\drivers\gm.dls。想换音色，可在播放器 EXE 旁新建
  soundfonts 文件夹放入 General MIDI .sf2 音色库，或加 --soundfont 'D:\音色\bank.sf2'。
  自动模式按显式指定 / LM_SOUNDFONT → 播放器或游戏 soundfonts → 游戏目录 →
  系统 gm.dls 的顺序查找。--midi-bank system 强制使用系统音色；--midi-bank none 静音 MIDI。

  视频、WMA 和 MP3 解压即用。播放器旁的 media 文件夹已随包附带 FFmpeg 8.1.3
  解码库（版本信息见 licenses\ffmpeg\build.txt）。如需使用自己的 Windows x64 构建，
  可在启动播放器的同一 PowerShell 窗口设置：
    $env:LM_FFMPEG_DIR = 'D:\媒体工具\media'
  指向兼容的 FFmpeg 8.1 系列 DLL 目录；清除变量并重启即可恢复随包组件，也可直接
  替换 media 文件夹。
  FFmpeg 许可为 LGPL 2.1 或更高版本；全文、构建配置和内含组件声明在 licenses\ffmpeg。
  对应源码和构建脚本：开发版 7z 见包内 SOURCE-URLS.txt；ZIP 发行见同一下载位置的 @FFMPEG_SOURCE@。

遇到问题
  遇到方框字，可安装对应的系统 CJK 字体。
  若启动失败或出现兼容问题，请在下次启动前复制 player.log。向发行方反馈时
  附上 build-info.json 中的版本和提交、Windows 版本、游戏名称和版本、归档或
  散装目录、启动参数、重现步骤、预期和实际结果，必要时附截图。

源码、许可与校验
  本播放器为开源项目，许可 GPL-3.0-or-later（GPL 第 3 版或任何后续版本）。
  全文见 LICENSE；随包组件及对应源码出处见 THIRD-PARTY-NOTICES.txt 和 licenses。
  build-info.json 记录提交、构建信息和可执行文件内的依赖。开发版 7z 的准确源码链接
  见 SOURCE-URLS.txt。对于 ZIP 发行，同一下载位置的 @SOURCE@ 是本次提交的项目源码，
  含构建脚本。下载页的 SHA256SUMS.txt 列出三个
  ZIP 的 SHA-256；可用 PowerShell 的 Get-FileHash -Algorithm SHA256 '文件.zip'
  核对。
