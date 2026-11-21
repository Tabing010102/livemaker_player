# P6-STEP4B：c41dec2 实机反馈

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
