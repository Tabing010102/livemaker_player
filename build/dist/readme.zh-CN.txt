LiveMaker 3 Player @VERSION@ — Windows x64 使用说明

开始游戏
  1. 需要 Windows 10 或 11（x64）、可用的 OpenGL 3.3 显卡驱动，以及能显示
     游戏文字的系统字体。无需安装 .NET，无需日文系统区域或 Locale Emulator。
  2. 在资源管理器对发行 ZIP 选择「全部提取」。播放器与游戏可以放在不同目录。
  3. 把自己的 LiveMaker 3 游戏 EXE 或游戏文件夹拖到 LiveMaker.Player.exe
     的图标上即可游玩。单独双击播放器会显示拖放说明，点「确定」退出。
     可以拖含 Game.exe / 数据归档的目录，也可以拖含 live.lpb 或 live.lpr 和
     启动脚本的资源目录。请保持游戏文件及分卷的原始目录结构。
  4. 也可在播放器目录打开 PowerShell，执行（把示例路径换成自己的）：
       .\LiveMaker.Player.exe 'D:\我的游戏\My Game\Game.exe'
       .\LiveMaker.Player.exe 'D:\我的游戏\My Game' --fullscreen
     正常游玩没有时间限制。--scale 1.5 设置初始缩放；--no-audio 关闭声音输出。
     要查看全部参数：.\LiveMaker.Player.exe --help --log "$env:TEMP\lm-help.txt"
     然后用记事本打开 %TEMP%\lm-help.txt。

存档、缓存和日志
  把下面的路径粘贴到资源管理器地址栏：
    %LOCALAPPDATA%\LiveMakerPlayer\saves\  每个游戏一个子文件夹，里面是 save.dat
    %LOCALAPPDATA%\LiveMakerPlayer\logs\player.log  最近一次运行的 UTF-8 日志
  游戏按所在目录的绝对路径区分；移动游戏后可能看到空槽位。更换播放器版本
  不用移动游戏存档。旧开发版若在播放器旁留下 saves，可在关闭播放器后备份，
  将旧 saves 下对应的子文件夹复制到上述 saves 中，请勿覆盖需要保留的进度。
  也可启动时加 --save-dir 'D:\我的存档\游戏A'。每款游戏选一个独立目录，
  须与游戏资源目录分开。首次可只读导入游戏目录的 save.dat；原版存档兼容性
  仍在验证，建议备份。字体索引及外部媒体缓存位于存档子目录的 cache 中。
  日志每次启动游戏会覆盖；可用 --log 'D:\日志\game.log' 指定其他文件。

游戏窗口快捷键
  F11 或 Alt+Enter：切换无边框全屏。Ctrl 加主键盘的 =/+ 或 - 键：逐档调整
    窗口大小（50%、75%、100%、150%、200%）。Alt+F4 关闭游戏。
  F4：标题轮换「帧率 / 1% low → VM → .NET 进程 → 关闭」。游戏标题之后
    依次显示非 100% 的实际画面缩放率、非 1 倍的游戏速度和性能页。比例按
    物理像素、不计黑边；关闭 F4 也保留缩放和速度。全屏时按 F11 返回查看。
  F6：开关翻译面板；F7：切换游戏语言；F8：打开字体选择框（✓ 是当前项），
    方向键、翻页键或滚轮浏览，Enter 或单击应用，Esc 取消；Shift+F8 仍可
    循环切换。F9：重载译文；F10：开关布局边框。平时 Esc 由游戏处理。
  F12：raylib 截图到工作目录。F3 控制台的 shot 可指定 PNG 路径，默认放在
    当前游戏存档目录的 screenshots 子目录。

F3 调试控制台（交互游玩）
  F3 显示或隐藏控制台；输入 help 查看分类命令与快捷键，help font 查看
    具体用法和示例，vars 打开变量修改器。界面默认跟随系统语言；lang zh 或
    lang en 切换控制台语言。language 切换的是游戏译文，font pick 打开选字框。
  试试 fps 30、vsync on、speed 2，然后 perf 2 看 VM 页读数。默认 60 FPS、
    VSync 关、1 倍速；fps unlimited 解除帧率上限。游戏计时、文字和转场
    随倍率推进，音频设备、BGM 和外部视频仍按原速播放。
  下拉框或 level 调整控制台级别，filelevel 调整之后写入 player.log 的下限，
    raylevel 调整 raylib 日志。均接受 trace、debug、info、warn、error。
    启动时可用 --log-level、--file-log-level、--raylib-log-level 分别指定，
    默认依次为 info、trace、info。后两项也读 LM_FILE_LOG_LEVEL、LM_RAYLIB_LOG_LEVEL。

外置翻译（VNTT JSON）
  已有翻译包：把完整语言目录放进「游戏目录\translations\」，例如
  translations\zh-Hans\manifest.json，保留 scripts 下的译文和锚点旁车文件。
  默认用原文，可按 F7 切换。也可把翻译放在游戏外，启动时指定语言根目录：
    .\LiveMaker.Player.exe 'D:\我的游戏\My Game' --translations 'D:\译文' --lang zh-Hans
  此时清单应位于 D:\译文\zh-Hans\manifest.json（参数指向语言目录的上一级）。
  制作译文：tools\lmplayer.exe 是翻译、归档检查、脚本导出等命令行工具。例如：
    .\tools\lmplayer.exe export-vntt 'D:\我的游戏\My Game' 'D:\译文\zh-Hans' --lang zh-Hans --display-name 简体中文
  编辑 scripts\*.lsb.json 等 UTF-8 JSON 条目的 message、人名 name 或 names；
  保留条目顺序、{{LV:…}} 标记和 .vntt.meta.json 旁车。用上面的 --translations
  命令读入，改好可按 F9 重载，无需改写游戏。运行 .\tools\lmplayer.exe help
  或 .\tools\lmplayer.exe help export-vntt 查看工具帮助。

声音与视频（可选）
  WAV、Ogg Vorbis 和 MIDI 不需要安装 ffmpeg。MIDI 默认可用 Windows 自带的
  %WINDIR%\System32\drivers\gm.dls。想换音色，可在播放器 EXE 旁新建
  soundfonts 文件夹，把自己的 General MIDI .sf2 放进去（不是直接放在 EXE 旁），
  或加 --soundfont 'D:\音色\bank.sf2'。自动模式优先显式 SF2 / LM_SOUNDFONT，
  接着查播放器 soundfonts、游戏 soundfonts、游戏目录，再试系统 gm.dls。
  --midi-bank system 强制系统音色；--midi-bank none 仅静音 MIDI。

  视频、WMA、MP3 需要另装 ffmpeg 和 ffprobe。获取 Windows x64 同一版本的
  LGPL 构建（例如标有 win64-lgpl-shared 的包，不选 gpl 或 nonfree）：
    1. 解压媒体包，在 LiveMaker.Player.exe 旁新建 media 文件夹。
    2. 将 bin 里的 ffmpeg.exe、ffprobe.exe 和该构建依赖的 DLL 一起放进 media，
       即 media\ffmpeg.exe、media\ffprobe.exe；不要再多套一层 bin。保留媒体
       组件自己的许可资料。可用 .\media\ffmpeg.exe -version 检查能否独立运行。
    3. 或者保持媒体包在原处，在启动播放器的同一 PowerShell 窗口指定路径：
         $env:LM_FFMPEG = 'D:\媒体工具\bin\ffmpeg.exe'
       默认优先在 ffmpeg 同目录找 ffprobe，不同目录可设置 LM_FFPROBE；未指定
       时也会找程序旁的 media 和 PATH。显式路径无效时请更正或清除变量。
  没有可用后端时这些媒体不播放，脚本继续运行。发行包不附 ffmpeg、音色库、
  字体、游戏或官方素材。

遇到问题
  当前仅发布 Windows x64；Linux 和 macOS 尚未支持。不同作品的脚本、转场、
  视频时序和原版存档互通仍在完善。遇到方框字，可安装对应的系统 CJK 字体。
  若启动失败或出现兼容问题，请在下次启动前复制 player.log。向发行方反馈时
  附上 build-info.json 中的版本和提交、Windows 版本、游戏名称和版本、归档或
  散装目录、启动参数、重现步骤、预期和实际结果，必要时附截图。请先检查日志
  中的本机路径和个人数据；无需上传整部游戏。

源码、许可与校验
  本播放器为开源项目，许可 GPL-3.0-or-later（GPL 第 3 版或任何后续版本）。
  全文见 LICENSE；随包组件及对应源码出处见 THIRD-PARTY-NOTICES.txt 和 licenses。
  同一下载位置的 @SOURCE@ 是本次提交的项目源码，含构建脚本。build-info.json
  记录提交、构建信息和可执行文件内的依赖。下载页的 SHA256SUMS.txt 列出两个
  ZIP 的 SHA-256；可用 PowerShell 的 Get-FileHash -Algorithm SHA256 '文件.zip'
  核对。玩游戏只需下载并解压 win-x64 的 ZIP。
