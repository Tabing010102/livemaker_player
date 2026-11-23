# P6-KIT5 Phase B：完整套件交付与基线

2026-11-15，基于已合入main的`238c01b`，继续在`p6-kit5`工作树。
证据根：工作区 `tmp/p6-kit5/phase-b/`；最终交付身份、大小和ZIP哈希记录于该目录的`delivery.json`。

## 原生确认与开放项

- 用户反馈：`tmp/native-probe/probe-238c01b/results-20261115-132802285`（及同名ZIP）。
  Z1十二格、Z2八格全绿，Z3为GGG→GRG→GGG、surface绿→红→红，三页LiveLog均到Terminate。
  automatic与main均答1。协调者授权完整重建，Player排序实现采用该实证支持。
- Menu省略Width、ROWCOUNT=20、34项时，原生自动扩宽、完整长标签、无滚动条；Player默认220宽，
  有滚动条且裁短长标签。新增`menu-layout`原版/Player主菜单采图步骤；尺寸实现保持开放，见COMP-MENU-AUTO-01。

## 生成与验收约定

1. 从干净提交运行`verification/Prepare-Kit.ps1`到新的`tmp/verify-kit/final-<sha>/`。
   重新生成媒体、发布Player/CLI、编译脚本、附38份原生LiveLog/command-map，并重放PLAY检查点。
   `final-a0c03d9`、`final-8c9c0a6`及用户反馈只读；新用户进度从零开始。
2. `check-kit.py`验证资产哈希、VF/LSB往返、ParamType、构造行并集与literal root重叠、PLAY输入及入口批处理。
   `audit-native-lsb.py`另验证完整规范行、全部地图与LSB的逐条line/index/type一致、日志附件。
   原样例/官方显式版本行保留，检查观察并集，不把它们强制改成合成页的众数行。
3. `Start-Verification.cmd`和中文同内容入口均为ASCII/CRLF，保存退出码后pause，再返回原退出码。
   实际cmd.exe关闭stdin运行全部必做DryRun，再验证续做；所有开发侧窗口都由Player运行。
4. 反馈ZIP交给`Analyze-Feedback.py`校验缺项和清单哈希；演练结果和work缓存移到证据根。
   交付ZIP逐项校验，根目录不留results/演练ZIP/缓存，检查本轮程序残留为0。

## Player基线归因方法

权威旧基线为`tmp/p6-kit3/cmd-final/`：它来自`final-8c9c0a6`的真实cmd DryRun，包含69个Player宿主。
新套件使用相同32ms虚拟帧、相同引导场景，按step/run/逻辑截图名对齐，额外主菜单对照单列。
三个可选结局的Player自动基线另行运行，保留旧/新检查点来源和剧情截图。

对每个差异分清以下来源，完整数值和图片清单保存在`baseline-comparison.json`及对应比较报告：

- **已知源码变化**：stage及兄弟显式priority，Menu去掉Width，Cinema去掉Zoom并加200×180 clip，
  PrevMenu回调改为SetProp，Timer移除Parent并显式删除。
- **原生行完整性/KIT4变化**：旧KIT3稀疏掩码变为完整24行；Player对empty/absent及空Name已有修复。
  不把行字节改变直接算成画面改变。
- **排序修复**：用相同源码在前后Player中对照。Phase A已证明新合成自动页的19164观测值和59图
  不依赖排序tie-break；实际样例NPC短时重叠另见Phase A调查。
- **运行条件/续行差异**：按相同帧间隔、音色库和输入重放区分；存档二进制的对象列表顺序、路径、时间及
  续行状态不等同于图像或`vk_`语义变化。不会把未解释差异静默替换为新预期。

## 用户操作

双击新目录的`开始验证.cmd`，按提示观察、输入并正常关闭窗口；第一步主菜单只观察，不进入实验。
必做约60–75分钟，可Q退出后续做；多DPI/额外MIDI/其它结局等短可选另加约20余分钟，
长玩另加60–120分钟，真正冷启动另加约5分钟和重启时间。
结束或中断发送根目录最新`验证结果-日期时间.zip`，不用发整个套件。
