# 翻译工具链与运行时替换（Phase 3 / P5-L10N）

## 入口与产物

实现位于 `LiveMaker.Core/Localization/`。`LocalizationWorkspace` 负责目录编排；
`ScriptLocalization.Export/Apply` 是离线工具与运行时共用的校验/替换实现。

```powershell
dotnet run --project src/LiveMaker.Cli -- export-vntt <游戏exe或目录> <translations/zh-Hans> --lang zh-Hans --display-name 简体中文 --font "Microsoft YaHei"
dotnet run --project src/LiveMaker.Cli -- import-vntt <游戏exe或目录> <translations/zh-Hans>
```

- 两条命令均接受 `--encoding cp932|932|gbk`、`--overwrite`、`--json`。
- 导出可用 `--name-table <游戏内相对路径>` 指定名字表，`--font` 可重复；语言代码默认取目标目录名。
- 回填默认写同一语言目录的 `files/`；`--output <另一语言目录>` 同时复制译文、旁车和 manifest。
- 目标可位于游戏目录外；位于游戏目录内时，CLI 要求为 `translations/<lang>`，避免将游戏根目录误当输出。
- 已有输出默认报错；显式 `--overwrite` 才替换。成功返回 0，用法错误返回 2，拒绝条目/人名冲突/加载失败返回 1。
  拒绝某些条目时，其他合格条目仍会写出，完整诊断见报告。

目录例：

```text
translations/zh-Hans/
  manifest.json
  literals.json
  literals.vntt.meta.json
  scripts/场景/0001.lsb.json
  scripts/场景/0001.lsb.vntt.meta.json
  scripts/演出/字幕.lcm.json
  scripts/演出/字幕.lcm.vntt.meta.json
  export-report.json
  import-report.json
  files/场景/0001.lsb
  files/グラフィック/名前/名前.TXT
```

保留原路径和原扩展名，再追加 `.json` / `.vntt.meta.json`，使不同目录的同名脚本以及同名 LSB/LCM 都不冲突。
输出包括零条目的脚本目录文件，便于审计覆盖范围；资源清单在 `export-report.json.resources`。
TXT、TSV、LPM 整文件替换和图片 PNG 覆盖由现有 VFS 实现。

## VNTT 格式依据

依据只读参考仓库 `D:/OpenSourceProjects/VNTranslationTools/VNTextPatch.Shared/Scripts/JsonScript.cs`：

- 13–18 行按 `Entry[]` 读取；83–105 行定义可空 `name`、可空 `names`、`message`。
- 24–36 行依次枚举非空 name，或 names 的各成员，然后枚举 message；因此单名输出 `name`，多名输出 `names`，不同时输出两者。
- 每条必有字符串 message；没有人名的条目只含 message。元数据完全放入旁车文件。
- UTF-8 无 BOM、两空格缩进、LF 文件换行、CJK 不转义；JSON 自身将消息中的换行编码为 `\n`。
- 使用 System.Text.Json 源生成上下文；未知字段、错误类型和缺失必需字段在目录加载时报告。

验证采用**严格格式对照测试**，未构建 VNTextPatch：`VnttCompatibilityTests` 独立用 JsonDocument 检查字段集合、类型、
name/names 互斥及按上述源码规则得到的完整字符串序列。全量样例的所有导出条目也经过此检查。

## 页段与交换标记

切分完全沿用 [`page-segments.md`](../formats/page-segments.md)：Page/Clear 分隔，正文为首/末 Character、正文 Variable、Image 的范围；
前缀、后缀、页分隔符留在原位；没有 Character 的页不导出。保留空页序号，不重编号页段。

普通正文：

```text
你好，{{LV:Variable:0}}！
{{LV:Event:1}}下一行。
```

- Character 为文本，Line Return 为实际 LF；其余 glyph 为 `{{LV:类型:序号}}`。
- 序号按该页正文中的非字符、非换行 glyph 递增，从 0 开始；类型含 Event、Variable、HistChar、Image、Pause、Div 等。
- 每个控制标记必须**恰好一次**，可移动。回填直接复用原 glyph 对象，保留未知字段、END 标志、条件、源表达式等。
- 字面反斜杠导出为 `\\`，字面左花括号导出为 `\{`；这是消息交换层的两种转义。
  例如原文中的 `{{LV:Event:0}}` 会成为 `\{\{LV:Event:0}}`，不会与控制标记冲突。
  这与 Q13 的表达式源码转义是不同层，不对原事件或表达式再解转义。
- 翻译中的回车 CR 被拒绝；正文换行使用 LF。组件 PR_TEXT 和 LCM 的普通字符串保持其原始 CRLF/LF，见下节。

### 样式区间与 Ruby（Q12）

样式是完整的 `(Decorator, Link/LinkName, TextSpeed, Condition)` 元组。
按正文字符顺序，将相邻同元组字符划为区间；控制 glyph 和换行不会自动结束区间。
只有一个样式且无 Ruby 的页无需样式标记。其他页为各区间加标记：

```text
{{LV:Style:0}}普通文字{{LV:EndStyle:0}}
{{LV:Style:1}}{{LV:Ruby:1}}zhù yīn{{LV:EndRuby:1}}带注音的文字{{LV:EndStyle:1}}
```

- Style、EndStyle、Ruby、EndRuby 的序号是**样式区间号**，独立于控制占位符序号。
- 每个导出的标记恰好一次；Style 成对、不可嵌套；Ruby 位于所属 Style 内，里面只能是可译文本。
- 可以移动完整区间；有样式标记的页，普通字符必须在一个区间内，控制占位符和换行可在区间外。
- 新字符继承所属区间的原完整元组；单样式页继承首个原字符的元组。代理对两码元使用相同元组。
- Ruby 译文随所在页保存，不另增 VNTT 条目。修改 Ruby 时复制该区间的 Decorator，并让新字符引用副本；其他页和变量仍引用原表项。
- 新换行复用原正文 Line glyph（按顺序）；增加的换行采用当前位置样式的 Condition。
- 改变字符数后重新计算 Decorator、Condition、Link 的引用计数。依据为 pylivemaker `novel.py` 的表项注释及 `replace_body` 计数逻辑，
  属于保持格式一致性的写回处理；原版字段之外的样式标记是本播放器设计。
- 消息完全相同时不重建任何 glyph，也不重算表。此快速路径在 JSON 读写后仍成立，因此 CP932 重复映射和未知字段也逐字节保留。

## 人名和其他文本

- 页首 NAMELABEL 的参数为名字键，带/不带 END 均识别；事件名与 END 的关系见 COMP-0001。
- 同页 HistChar 的 DBDirectGetStr 第三字面参数经现有 Q13 lexer 解析并交叉校验。
  缺失、不能解析或不匹配均报告，名字仍按 NAMELABEL 键查表，避免把独立历史变量当成人名。
- 默认名字表 `グラフィック/名前/名前.TXT`，要求 `画像`、`文字列` 列；保留其他列及未引用行。
  名字键按游戏路径规则归一化，`.gal` 可省略；取值去掉**末尾的一组字面 `\n`**。
- 找不到/空名字时省略名字字段并报告；多名页只要一名未找到，就省略整组，保持顺序映射可靠。
  没有名字表时取事件参数的文件名（去掉 `.gal`），不猜测显示文本。
- 回填从**通过验证的条目**收集原名→译名。相同原名的不同译法构成冲突；该名字保留原值，其他名字正常替换。
- 输出名字表为 UTF-8 BOM，原值的末尾字面 `\n` 保留，未修改行/其他列保留内容。空译名或 TAB/CR/LF 拒绝，避免破坏 TSV。
  画面名字图片可用下文的 `render-names` 生成到 `files/グラフィック/名前/`；名字表用于文本代替与历史显示。
- PR_TEXT 检查组件参数、SetProp 指令、编译 SetProp 函数；只静态追踪编译临时变量的字面赋值和符号 PR_TEXT。
  字符串常量整串导出，仅含 message，菜单的原始分隔符（通常 CRLF）原样保留；表达式记录位置、表达式文本和统计数。
  回填改写该属性值入口，不修改其他用户共享的临时变量定义。
- LCM 的每个 CinemaText 段导出一条 message，轨道序号作锚点。`CinemaLocalization.Apply` / 包的 CinemaDocument 重载可内存替换。
  本阶段未定义 Unicode 二进制 LCM；离线 import 验证这些条目后保留运行时目录并报告 `cinema-runtime`，不生成未经定义的新 LCM。
- LPM 在清单中注明 XML/二进制并列出按钮字段；已测样例字段是图片/预览路径、脚本、标识及数值参数，
  没有独立的显示正文/Caption 字段。整文件覆盖用于翻译后的图片及相关引用；不能直接翻译按钮 Name 标识来代替画面翻译。

## 全游戏表达式字面量

`export-vntt` 默认另写 `literals.json`（`--no-literals` 关闭）。每个原文只出现一次，仅含 `message`；精确区分大小写、空格、换行。不改 `scripts/` 的格式、排序和内容。旁车按原文的序数顺序与译文一一对应：

```json
{"formatVersion":1,"entries":[{"original":"薬草","originalHash":"sha256:…","occurrences":[
  {"script":"shop.lsb","commandIndex":14,"lineNumber":27,"slot":"Params[0]","operationIndex":0,"operandIndex":0,"role":"param"}
]}]}
```

- 哈希覆盖原文 UTF-8 字节；命令、操作、操作数均从零开始。`slot` 是组件属性名、LSB 参数名或带下标的参数（含旧版 TpWord 的编译变量表达式）。`objectNames`、`eventSymbols` 记录跨脚本识别到的对象名和事件/分派符号，用于避免把间接传递的名称当成正文。
- `menu`（文字菜单数组）、`compare`（等值/顺序/字符串查找）、`assign`（赋值、数组写入、变量初值）、`param`（调用参数）、`property`（动态文字属性）、`other` 是用途提示。编译器通常先把每个字符串放进临时变量；从实际使用它的参数沿赋值、拼接反向追踪，共用临时变量只要有受保护的用途便不替换。`LiteralRoles.cs` 的表按 Core 内建函数的参数序号区分对象/变量/DB 键、属性值、文件路径和可译文字。
- 标识符、代码、路径、纯标点数字不导出；已由每脚本静态 PR_TEXT 覆盖的源值不再导出。`VarExists("薬草")` 保留，但菜单的「薬草」可译。VFS 比较完整相对路径及不带扩展名的相对路径，不把目录下每个文件的末段都当作根目录资源。菜单选项和选择比较有时恰与根目录的脚本词干同名（样例「シーン回想」）；这种无路径、无后缀的显示值仍可译，实际脚本引用不改。
- `import-vntt` 和 `RuntimeTranslation.Install` 使用同一个 `TranslationPackage.Apply`：先在原脚本上判用途和收集替换，再验证逐脚本锚点，最后提交字面量替换。以原文及**该处实际用途**匹配，位置移动仍能替换，A→B 不会再套用 B→C。物理脚本覆盖整份优先。嵌入方直接调用 Apply 时传 `resources: new LiteralResources(files.EnumerateResourcePaths())`，否则不应用字面量。
- 译者通常只改 `literals.json`。比较用的字串必须与产生它的菜单、变量、名字表等数据源同译，含对齐空格也参与比较。系统值、用户自定义脚本协议、以拼接生成的资源名无法总从操作数推断；用途不明时保持原文。不能靠同一个全局词条给不同行写不同的译法。
- 导入报告 `literalHits` 包括零命中项；`literalRejections` 逐位置给出保护原因。空译文、新增 TAB/CR/LF、比较字串与有效名字表译名不一致时告警，不阻止回填。为忠实移植**有意只译部分位置**的旧补丁，可给旁车中特定位置显式加 `"keepOriginal":true`；这只对原文、脚本、命令、行、slot、操作、操作数和角色都匹配的该处保留原文，报告为 `KeepOriginal`。普通译包不需要此字段，自动导出也不会生成它。

## 锚点与拒绝策略

元数据格式版本 1，示意：

```json
{
  "formatVersion": 1,
  "script": "场景/0001.lsb",
  "entries": [
    {
      "script": "场景/0001.lsb",
      "kind": "page",
      "commandIndex": 12,
      "lineNumber": 42,
      "pageIndex": 0,
      "slot": "",
      "originalHash": "sha256:...",
      "nameKeys": ["001主人公"],
      "originalNames": ["原名"]
    }
  ]
}
```

- 同行号指令可重复，因此同时使用 commandIndex 和 lineNumber。pageIndex 包括不导出的空页。
- 属性 kind=`property`，slot 标识组件索引、SetProp.Value 或编译表达式/操作索引；pageIndex=-1。
  LCM kind=`cinema`，pageIndex 是轨道索引，commandIndex=-1，lineNumber=0，slot=`text`。
- `sha256:` 后为小写 SHA-256。页哈希覆盖前缀/正文/后缀/分隔 glyph 及其实际引用的样式/条件/链接定义，
  使用 UTF-8/UTF-16 的规范序列化，忽略来源偏移和整 TextIns 的引用计数；未引用表项不影响此页。
  这样修改其他页的独立 Ruby 不会误伤未改变页，但修改当前页的控制事件会拒绝旧译文。
- 属性哈希覆盖所属完整指令（规范扩展序列化）；LCM 哈希覆盖原轨道字节与当前原文。
- 所有源单元先建立校验视图，再逐项验证；成功操作延后执行，页从后往前替换，避免长度变化影响后续锚点。
- 哈希、位置、名字数量、标记错误只拒绝该条目并给出诊断，其他条目继续。重复锚点全部拒绝，避免重复覆盖。
- **译文数与旁车锚点数不同，拒绝该脚本目录的全部条目**：只有顺序交换格式时，无法判断删项发生在哪一处，不能猜测后续对齐。
  其他脚本仍可应用。当前源单元数量与旁车不同则逐锚点检查，仍可应用匹配者。
- 离线输出始终从原脚本开始，对拒绝条目保留原 glyph；`--overwrite` 重跑时也不会把旧错误译文残留在该脚本输出中。

## manifest 与运行时接入

```json
{
  "formatVersion": 1,
  "language": "zh-Hans",
  "displayName": "简体中文",
  "fonts": ["Microsoft YaHei", "Noto Sans CJK SC"],
  "nameTablePath": "グラフィック/名前/名前.TXT",
  "windowTitle": "本地化工程名",
  "splash": [{"image":"images/credits.gal","durationMs":8000}]
}
```

language 为语言代码，displayName 为界面显示名，fonts 为按优先级排列的字体名称/宿主支持的字体引用；字体解析由 Media/Player 接入。
nameTablePath 可省略并使用默认值。未知格式版本拒绝加载。脚本引用路径按序数忽略大小写，`.lsc:标签` 经 GamePath 映射后查找目录。
可选 `windowTitle` 替换当前语言的窗口基础标题（也用于隐藏运行报告的 `title`）。导出时从 `live.lpb`、或无 LPB 时从 `live.lpr` 预填原工程名。切换回原文或未设置标题的语言自动恢复工程名；缩放、速度、F4 性能信息仍为独立后缀。

可选 `splash` 是**启动语言**的有序开场图列表；`image` 是游戏内相对路径，先从该包的 `files/` 找，再从游戏 VFS 找，支持 GAL（首帧）、PNG、JPG、BMP。`durationMs` 仅计停留，默认 3000，限制 500–30000；前后各有 300 ms 渐变。黑底居中，过大的图按游戏逻辑尺寸等比缩小，小图不放大。左键、Enter、Space、Esc 跳到当前图的渐隐；Player 快捷键仍可用。`--no-splash` 跳过全部开场图。切换/重载语言不会再次播放。

开场与游戏共用输入、截图、窗口和自动化时钟；VM 在开场结束时才启动，游戏计时从零开始。隐藏窗口/虚拟时钟也播放，可用 `--capture-at-ms 500` 截开场，用 `--auto-click-after-ms` 控制首次自动跳过。报告 `splash[]` 记录 `image`、`displayedMs`（实际占用的播放时间，含渐变；截断运行只计到最后一帧）和 `skipped`。无图列表为 `[]`。

```csharp
var package = TranslationPackage.Load(languageDirectory);
var report = package.Apply(script, gameRelativePath);
```

加载错误在 `LoadReport`，逐脚本错误在 Apply 返回值；也可传共享 LocalizationReport 聚合诊断。
Apply 原地修改加载的 LsbScript，不接触源文件；应对每次加载的原脚本应用一次。
损坏/缺失旁车、多份目录文件指向相同资源时告警；其他资源的目录照常加载。

Player / trace 的运行时接入：

1. 使用 GameFileSystem 的 `GameFileLayer.Translation` 判别已生成的离线脚本，避免对同一语言覆盖脚本再次套用运行时译文。
2. 普通原脚本读取后调用 Apply，再交给 VM；LCM 解析后调用 CinemaDocument 重载。
3. 纯运行时模式在 DB 名字表加载前调用 `CreateNameTableOverride(source, encoding, report)`，得到经源锚点验证的 UTF-8 BOM 字节；
   由宿主交给 TSV/DB 加载入口。离线模式直接使用 `files/` 中已生成的名字表。
4. 字体列表交给 Media 字体选择；语言覆盖层继续使用现有 VFS。

### 外置译文根目录

```powershell
dotnet run --project src/LiveMaker.Cli -- trace '<游戏目录>' --lang zh-Hans `
  --translations 'D:/work/translations' --show-text --save-dir 'D:/work/saves'
dotnet run --project src/LiveMaker.Player -- '<游戏目录>' --lang zh-Hans `
  --translations 'D:/work/translations' --save-dir 'D:/work/saves'
```

`--translations` 是包含语言子目录的根目录，以上读取 `D:/work/translations/zh-Hans/manifest.json`。
省略时为 `<游戏目录>/translations`。`GameFileSystem.Open(..., translationsDirectory: ...)`、
`LanguageDirectory(lang)`、`SetLanguage(lang)` 共用同一根；语言参数仍须是单个目录名。
设置根目录本身不选择语言，未指定 `--lang` 时从原文开始。读取、重载和 trace 均不写入游戏目录。

### 会话切换、字体与热重载

- `TranslationSession.Select/Reload` 重新读取目录、清除脚本缓存、刷新 VFS 挂载和生成的名字表。
  始终从原脚本开始校验，避免把译文当作原文再次计算锚点。物理 `files/` 名字表优先于自动生成值。
- 活动调用帧切到同位置的新脚本，当前 `TextPlayback` 原地换字形并重排，TextIns.Wait 保持对象身份。
  同一 TextIns 的后续页也立即使用新目录。静态组件 PR_TEXT 仅在现值仍等于原创建常量时更新，菜单活动项及各项状态按索引保留。
- 按不变的控制 glyph 和它们之间的相对文字进度映射游标，保留条件判定、变量结果和已消费事件。
  已消费但在译文中移到后面的事件进入跳过集合，该集合也保存在播放器续行补充条目中。
  重载不会增加指令执行数、页完成通知、已读或历史条数；自动分页增加时继续从当前页起点显示。
- DB 中带 `画像` / `文字列` 列的名字表按键更新；当前及未显示页的 HistChar 名字值同步映射。
  已提交历史记录及 `DisplayOnly` 历史视图保留原先冻结文本。
- `VmTextMeasurer.FontOverride` 可在运行中改变；每种语言分别记住当前会话的选择，空值使用 manifest 首选字体，
  原文空值使用脚本字体。manifest 字体链后追加默认缺字回退链。选择改变后重建相应字体系统、失效布局并重排当前页。
- Player 每 1000 播放毫秒比较译文目录的路径、长度和修改时间，JSON、manifest 或覆盖图片变化后自动重载；
  F9 可立即重载。manifest 无法解析时保留当前选择并显示诊断；单份 catalog 损坏沿用前述隔离策略。
  VFS 的修订号同时使图像、LPM、状态条切片缓存失效，并通知渲染器释放旧 GPU 纹理，因此当前名字牌也能立即切换。
- 热切换是播放器扩展。活动脚本的命令类型/行号结构和富文本控制 glyph 必须兼容；修改控制流程的离线脚本应重启加载。
  普通 JSON 页段替换经过锚点/占位符校验，满足此条件。

覆盖层快捷键、脚本化驱动和 P4-UI 输入隔离见 [`player.md`](player.md#本地化覆盖层p5-l10n)。

### 名字牌生成（从 Phase 6 提前）

```powershell
dotnet run --project src/LiveMaker.Cli -- render-names '<游戏目录>' '<译文根>/zh-Hans' `
  --font 'Microsoft YaHei' --size 20 --padding-x 8 --padding-y 5 --outline 1
```

- 从显式覆盖名字表或经过原锚点校验生成的名字表取译名，逐行生成 PNG，输出路径为
  `files/<名字表目录>/<图片键>.png`，由 `.gal → .png` 扩展名回退替代原图。
- 使用原 GAL 的尺寸与边框像素，擦除留白以内的旧文字；内底色采样内区左上角，文字颜色取内区最常见的亮色。
  可用 `--color RRGGBB` / `--outline-color RRGGBB` 指定。复杂底纹需自行制作覆盖图，自动擦除按纯色名字牌设计。
- 指定字号为上限；按真实字形墨迹边界缩小到可用区域、居中，二倍采样后降采样。
  字体和描边用 FontStashSharp，CPU 纹理适配器直接输出 RGBA，无窗口、无 GDI 绘字、无新增依赖。
- `--font` 省略时用 manifest 首选字体，再默认微软雅黑；字体不存在报错。
  `--encoding` 控制原游戏读取，`--overwrite` 允许替换已有 PNG。译文错误照常诊断，其余有效名字正常生成。
- 样例原名字牌为 130×30；生成 91 张（包含未被正文引用的名字表行），正文使用的 80 个名字键全部已有译名。
  所有衍生 PNG、译文和原始导出均放在工作区 `tmp/p5-l10n/`，不进仓库。

## 验收与边界

样例实测：261 LSB、9,279 TextIns 页、8,753 页无需控制占位符；6,461 命名页（6,460 个 name、1 个 names）；
80/80 名字键命中，HistChar 交叉校验 6,462 次全部 Match。
84 页多个 Decorator、23 页 Ruby、100 页需要完整样式区间标记。

Q8：PR_TEXT **22 个字符串常量（全部非空）、49 个表达式**，均为组件参数；样例没有命中的 PR_TEXT SetProp 指令/函数常量。
因此总翻译条目 **9,301**。资源清单 33 项（6 TXT、27 LPM），样例 12 LCM 和官方 15 LCM 的文字轨均为 0；文字轨由合成文件验收。

恒等回填与运行时目录加载：9,301 条全部接受、0 改动、0 拒绝；261 脚本原版逐字节一致，扩展格式写出再读回的 TpWord 逐 glyph/字段语义一致。
修改测试涵盖前后缀、事件/END、可移动占位符、速度、旧版 LinkName、新版 Link/Condition、Ruby 局部副本、非 BMP、部分锚点拒绝及名字表冲突。

P4-SAVE / P4-SAVEINT 已确认并落地 Q6：名字表字面 `\n` 在 DBLoadTsvFile 导入数据行时变为 CRLF。
导出工具仍原样保留该后缀；Player/trace 的 RuntimeTranslation 在 DB 加载前生成内存名字表覆盖，
DBDirectGetStr 和 HistChar 不重复反转义。见 [存读档与运行时接入](save.md)。

[原始证据与阶段记录](../archive/docs/design/localization.md)。
