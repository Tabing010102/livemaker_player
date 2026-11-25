# Caption、字图与资源诊断

| 边界 | 实现合同与来源 |
|---|---|
| REL-02：匿名缩略图动作 | mes-control `サムネイル準備.lsc:38–39,52–53` 从整数 zoom=1 启动两个400ms匿名 PropMotion 到256（等倍）。空 Name **表达式**产生独立身份，不能作为数字 `"0"` 把两轴合并；旧身份/命名替换规则见 [COMP-FIX-01](../compatibility.md#comp-fix-01)。 |
| REL-03：Caption 自然尺寸 | 官方对话框在绘制前读 WIDTH/HEIGHT 排按钮。VM 和绘制共用 `ITextMeasurer`；只显式换行，宽取最长行，高取各行总高，HA_LEFT/CENTER/RIGHT 在最长行内对齐。按自然尺寸命中，绘制叠显式/祖先裁剪与 zoom/pivot/angle；文字/字体 revision 变化重测。Mes 单独按限宽分页。 |
| REL-04：CGCaption 与页码 | `CgCaptionLayout` 依 MAPTEXT 从左到右、上到下切固定 GLYPHWIDTH/HEIGHT；ORIGWIDTH/HEIGHT 是 atlas 尺寸。缺字/空白占格、重名取首、按最长行对齐是 Player 策略；换 TTF 不影响字图。样例 HP/MP/LUK 为12×26（MP top=27），`変数初期化` 设 LUK=3，三枚「幸」宽36，不依赖随机。页码 `s=1+CGモード表示番号/num` 原生 IR 为 Divide→Plus 临时值→Assign 到字符串，不能把 Plus 的目标折叠成 `s`；直接目标的已编译 IR 保原语义。 |
| REL-05：工作图 | 官方槽只有 `mem:__workscr.gal` 引用，无保存时像素；AfterLoad 恢复 Cabinet、清菜单后可续行。恢复时缺 mem 透明占位、记 `restored-transient-missing`，不拿标题/LOAD 图代替，不推及其它游戏始终无需此图。后续普通请求仍按缺图处理。 |
| REL-06：空槽 | 只有精确 `save:__savescr<非负整数>.gal` 且无对应 GAMESAVEDATA 才记 `empty-save-thumbnail`。两类说明都在 `resourceNotices` 含位置和时间。已占槽缺图、普通缺失、坏图/读取错误仍诊断；读到新的内存图清一次性缺图标记。不给样例可选层加路径别名。 |

依据：官方 `text/graphic.html`、模板与样例 LSB、官方原生槽，可信度见 [COMP-FIX-02～04](../compatibility.md#comp-fix-02)。实机分开看两轴终态、页码、字图与 TTF 基线以及 mem 冷/暖读，[FIX-VIS-01/02/03、FIX-SAVE-01 步骤](../verification/README.md#caption-probes)。
