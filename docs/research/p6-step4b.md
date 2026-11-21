# P6-STEP4B：c41dec2 实机反馈

**后续已定位 F4**：以下早期“因果未证实”的记录为历史结论。见[099caed 原版槽52与单字段反事实](p6-step4b-portrait.md)。

输入是 `tmp/verify-kit/final-c41dec2`（只读）。协调者的索引与原版执行序列在 `tmp/coord/feedback-20261121-c41dec2/`；本轮离线提取在 `tmp/p6-step4b/`。以下原版实测来自已有用户/协调者记录。构建者只运行 Player。

## F1：完成的是当前页，而非整份消息

`results/steps/play-official-{10,20}/*/player-return/imported-save.dat` 槽1：挂在 SAVE 菜单里，caller 的 `00000048.lsb` PC 分别是 39、43。`メッセージボックス` 页0共有42个状态节点；两档字节均是行4列0、Reported、全部255，后页29个节点全零。整段 glyph 流分别为1019/7192字节。详见 `official-10.txt`、`official-20.txt`。`TWdPage` 的行是本机排版行索引，**不是源文件行号**；已报告完成时下一个游标在最后一行之后。Player 重排行首（headless）是 0、3、25，仅三行（宽418/高105/字号19）。旧完整流特判只接受每页都已读；读部分完成流时反而以重排行数拒绝了原版的页尾。

现在本页完成就恢复本页尾。无法解析的流、布局页/行/列不匹配走局部诊断降级，不重复事件。实际隐藏 Player `returned-play-official-{10,20}/report.json`：均读出「成夫／そんじゃ帰るか…」，Enter 后是「ネルネ／え‥‥‥全然大丈夫だよ！」，可重存。另有故意错误的未完成游标测试。

## F2：写的是已经换完的画面，PC 却还要换一次

旧槽0 `title-old.txt`：`Native_044=0`，Base0 是 `背景/選択メニュー` 和消息框，Base1 空；全局 `プレビュー選択実行中=1`，`選択値=""`，没有待发事件；caller `0000006D@61` 正确。当前 PC58/行61 `live100 00 01`，**第二位是 Delete**。`BeginFlip` 一开始就换树、删除背面对象，后续只等待播放器动画时钟。原版续行恰相反：`192BBB..192C3C` 把活动面 0 换到 1，随后删除面 0 的非 Cabinet 子树。这会连同 `背景` 删去其菜单子对象。源脚本后来只 `ObjDel("選択メニュー_2")`；等待变量在行71前没有赋假路径。LiveLog 无决定位回调，第71→72仅15ms；选值空，最终第54行死等。并非漏写布尔或 caller。

这种中途组合不能由原生执行阶段生成。现在从完整长路线等待真正的 `■選択実行` PC66（行71，尚未选择任何选项），再存第23格并转 UI 槽0。派生 `title-tail.log` / `title-player-check/result.json` 显示读入时的等待、六个标题项、真实坐标点击后打开 CG 菜单。`resume-official-title` 只把原“はじめから”分支的无条件 Jump 41 接到终点页：原版须在71稳定至少1200ms（≥3次，保留 before-selection.png），设备点击后依次有选值回调行100、标题行41、新槽51和 `resume-proof(2) Terminate`，exit 0。

## F3：递归的边界

`results/steps/input/*/compare-1/{reference,player}/input-final.png` 和 native/Player 槽18是设备证据。`clip.asm`、`16b744.asm`、`16a678.asm`、`124584.asm` 与官方 `graphic.html`、`interface.html` 的 clip 字段互证，详见 [COMP-STEP4B](../compatibility.md) 和[地标](ida-landmarks.md)。套件 parent 为 (50,100,250,100)，因此 B 在 x=300 处截断；(270,140) 命中，(320,140) 不命中。

`clip-nested` 专测尚待设备交叉确认的组合：两层 Box，外框 left40/offset−10，内框 left180/top−12/offset−5，子 B 跨过上、右两边。内框另设 clip=(5,0,55,100)。保存 BitBlt、`save:input-final.gal` 与槽53 的 `vk_input_events`。依次点击 (260,110)、(297,110)、(320,110)、(260,95) 后点 Finish：预计绘制 x∈[240,295)、y≥100；前两次触发 B，后两次不触发。若只有第一次触发，说明显式 clip 在本设备还有输入过滤；若第三/四次触发，说明父几何或 offset 解释有误。`entry-input` 的 Terminate、exit 0 是程序终点，自身不能代替像素和事件判读。

## F4：定位到片尾后的分层，存档因果未能证实

截图 `play-true/*/native/captures/00058085.png` 确有右脸无身体。原始逐指令 LiveLog 比只记页面首次出现的 timeline 更精确：`00003C9E(38,45)` 是装备计算辅助例程，返回到 `000030CF(594)` 后还调用 `000000FD`；之后才是该页523的スタッフロール。夜景是同页567的 TextIns（PC508）：先改变 `ポーズ変更`、`表情`，生成 `情景=自然26遺跡E.gal`、左侧 `NPC1=エルザ通常憂い.gal`；glyph34把右侧表情换成 `立ち【表情普】とまどい.gal`。左侧是脚本的エルザ对象。不能在首次进3C9E时拍图作为夜景证据。

`true-seed.txt`、`true-resave.txt`、`true-layers.txt`：Player槽0及原版随后SAVE的槽1里，`素体`、前/后髪都是可见的根图层，(300,600)、offset=(0,550)、zoom=(1,1)、alpha=255，来源为真实身体/头发 GAL。`表情` 在原版槽1已被重建，其 top=50、offsetY=0，与原绝对 y=50 一致；`装備名` 中衣服/内衣均保留。两个槽正文是片尾**之前**，且原版槽1是读过 Player 槽0再存，不是独立原生基线。没有证据可把晚些时候身体消失归因于某个字段；不改立绘代码。

**最小实验**：`resume-true-portrait` 直接载入 `play-inputs/sample-true/save.dat` 槽0，按 Ctrl，通过真结局第一项，继续原剧情到3C9E返回和片尾；只在 `000030CF(568)` 的等待调用插入观测。见到 NPC1 与上述表情的指定来源才暂停文字，截 BitBlt `endpoint.png`、逻辑图 `save:true-portrait.gal`、新槽52，`resume-portrait(6) Terminate`，exit 0。对比干净原生路线同一选择或回想的**同一表情页**，记录身体/表情/头发/服装的 Source、父面、坐标、offset、zoom、Visible、alpha 以及 `装備名`/`立ち絵表示設定`。若仅从 Player 槽继续时缺身体，再比较原版自己创建的同位置种子；若两边都缺，排查脚本分支/套件资产；若状态相同而两幅图不同，查解码/合成缓存。`portrait-vm/outcome.json` 只验证探针线路可达。

## F5：空栈双向正控

原版读 Player 槽14及自己同类槽14都失败，精确对照见上一轮 `resume-push-{player,native}`。保留槽14与原测试。automatic 现在在同一层 nested2 刚创建局部变量、尚未 Push 时另存48。原版读48，在回调内 Push(41)→改99→观测→Pop→观测41，检查 local 可见性、DB=73、音频位置、Timer 前后；以空栈写回24。Player 打开原版文件读取带回调的24，重复相同观测后再写24。`interop-load` 由24的专用标题决定是否走读回支路。回归在两次载入前分别去掉 Player 附加项。

## 73566ba 原版复测与第二轮修订

原版数据：`tmp/native-smoke/73566ba/results-20261122-{003654411,003704249}`、`tmp/verify-kit/final-73566ba/results/steps/interop/20261121-164646820`。逐字段、像素及脚本提取在 `tmp/p6-step4b/round2/`。未再运行原版。

- **F2/F4 的探针坐标**：旧 `Move` 乘的是整个主窗客户区宽高，分母固定 640×480。窗口 PNG 包含标题栏；另有一条属于客户区的工具条。用两份合成 GAL 在 BitBlt 中配准，游戏原点是窗内 `(3,49)`。所有 640 案例的五个不同 `screenY` 反推出同一原点300、客户区高度502（游戏480）；例如 `110→415`，实际在 B 上方，而非 B 内。官方首项 LPM 是 left=248/top=273、CapMask=0，旧标题点击贴着其上沿（箭头的图形伸进文字不是热点已在文字中心）。800 案例的 400 被缩成屏内 x=500，落第三项；从**原版** 806×651 窗口图扣除画布原点，第一项中心就是 `(400,273)`。新驱动在每次移动时取可见 `TBasePanel` 实际客户区，在 DPI 感知坐标下用 LPB 尺寸转换；记录屏幕、画布矩形与整窗 PNG 中的点，按下前留悬停图。
- **F2 的槽**：原版持续有 idle；原槽 Wait 不停事件，六项 enable/visible 全1，回调和焦点均在。标题 LCM 首轨 `タイトル背景.gal` 长1102帧（约18.4 s），脚本 `PR_REPEAT=TRUE`，原槽的 Cinema `+D0h=0`；原来只在附加项存了 Repeat。这解释约20 s 后仅余 logo/菜单的独立现象；现写入原生循环位。没有证据把不响应归咎于某个全局输入锁。发行槽23现在截在原脚本 **Call 已进入、callee PC0、10 个参数、caller PC61、尚无 PrevMenu** 的边界，让原版自己创建菜单与输入处理。与它相隔约四分之一秒的同路线稳定 Wait71 另存57，用作直接恢复的对照。
- **F2 对照**：`resume-title-wait` 与 `resume-official-title` 用同一可执行文件、同一点、22s 后同样的悬停/点击。`title-native-write` 从官方初始页启动，无 Player 槽；caller 行57保留本来的赋值，只增加一个一次性计时器，在菜单打开后删除自身并存54（caller 应悬挂在原页 PC66）。`resume-native-title` 冷读54后实选，存56。各自要求 LiveLog/新槽/Terminate/exit 0。`Compare-TitleControl.ps1` 比较57与54两份原生流的面、具名子树、所有字段、事件队列、焦点、帧和等待变量；注意54有计时回调和首次启动状态。若仅57点击失败，来自恢复活菜单而非公共坐标；若54也失败，先核对 target、悬停图及88/92行；若都通过，不能再宣称存在通用 PrevMenu 输入锁。
- **F3 实测**：普通 input (slot18) 一次 B 通知。嵌套 slot53 **零次**；两者退码/尾命令均正常。两幅逻辑 GAL 和 BitBlt 在按钮采样区逐像素一致（差0）；普通蓝色填充截在299，嵌套在 y100、110、125 为 x240…294，y99没有。嵌套前两下实际落在约 y92–93，不构成对显式 clip 命中的实验。修坐标后再测，runner 直接核对槽中事件数，不以有槽代替命中。
- **F4**：探针从成功分支 `000030CF(471)` 才按第二次 Ctrl；保留 `(523)/(567)` 和双图+52的门槛。新套件通用声音/Cinema 写出改变了种子字节，因此另支持同一探针直接读旧反馈槽（`65229c97…45d767a`）。先前截图是选项页，不能用来签收夜景的身体。
- **F5b 帧**：原24的5个 caller 为 `entry-automatic@1 → automatic@6 → save-state@16 → nested1@2 → nested2@2`，当前 `after-load-empty@14`；它还指定同一页为读档回调。再次 GameLoad 按手册是一次新的 Call，新增的第六帧正是 `after-load-empty@14`。这是比较了两代回调，不是伪造返回帧。新回调 `interop-return` 只打标即 Exit，在同一层重新实做全组观察；不修改 VM 压栈规则。
- **F5b 音频**：旧 Player48 `Index=0/Mode=1`，原版第一代观测13、等300ms后原24是 `Index=332/Mode=0/Rewind=0`。旧 Player 原生读槽只 `Audio.Load` 既不播放也不 seek，所以第二代是0；即使恢复正确，也不应期待332等于13。`TLiveSound` 真实模式0正常、1淡入（无正时长归0）、2停止、3淡出；不循环且小于3000ms的短音在原生写出时转为停止。映射 repeat、pause、volume/pan、读档回卷/静音，按模式恢复播放与索引。旧原版24冷读在第一条指令前为332，虚拟50ms后为382。新48在实际音乐前进后暂停，以相同非零书签横跨两代，独立 Timer 仍运行；slot14仍测试非空栈。无设备实际时间容差改动。
