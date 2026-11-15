# P6-KIT5 Phase A 验收

2026-11-15，分支 `p6-kit5`，基于 `392f02f`。证据根：工作区 `tmp/p6-kit5/`。
原生排序证据、置信度、样例逐页清单及基线归因见
[native-kit5-ordering.md](../research/native-kit5-ordering.md)。

## 实现与开发侧检查

| 项目 | 结果 | 证据 |
|---|---|---|
| Release build | 0 warnings / 0 errors | `build-final-release.log` |
| 全资源测试 | 1023/1023通过，0跳过，3m34.915s | `test-final.log` |
| 场景 | 18/18通过，35个阶段，652.587s；一处标题返回后的命名点击延迟32ms，路线/目标不变；129张截图全部相同 | `scenarios-accepted/suite.json`、`scenario-comparison.json` |
| 6M trace | 去除performance行后，1117行与协调者干净UTF-8基线完全相同 | `trace-final/comparison.json` |
| 编辑器行并集 | 24行逐位匹配独立语料调查 | `observed-union-check.log` |
| 每页层级审计 | 105个合成页；显式层级、孤立defaults和无重叠Edit/Memo；旧输入13条预期拒绝 | `audit-acceptance.json` |
| 独立原生归档审计 | 五个归档、213份LSB，完整行、行外字段、root重叠、往返及诊断附件均通过 | `probe-native-audit-ready.json` |
| 合成基线矩阵 | 19164变量一致；59逻辑图仅一张因新增clip变化1818像素；排序本身不改变显式层级的图 | `baselines/`、`image-comparison.json` |
| probe开发侧截图 | Z1/Z2颜色、Z3三个阶段及Flip、main菜单、automatic转场均符合预期 | `baselines/z-order-*`、`baselines/*/fixed` |
| 日志收集 | 五组离线CP932日志＋真实command-map的尾行和Final判断均通过 | `log-acceptance/summary.json` |
| 真实cmd.exe演练 | 关闭stdin，exit0，ASCII/CRLF、最终pause、5项Player DryRun无错误；36.675s | `cmd-stage-check.cmd.json` |

全资源环境：`LM_SAMPLE_GAME`、`LM_OFFICIAL_DIR`、`LM_SAMPLE_EXTRACT`，以及 GPU、
GeneralUser-GS-1.471、P6媒体、FFmpeg/FFprobe；具体值在 `test-final.ps1`。
新增排序与呈现测试共8个测试用例，既有测试增加构造行并集断言。

Unicode扩展键采用编码标签，防止合法CP932字节FF与UTF-8后备键碰撞。首次新增的碰撞测试
误用了未分配的CP932 `98 80`，只在测试解码阶段失败；改为合法`99 82`后全量通过。
相关失败日志保留为 `test-invalid-fixture.log`，没有放宽解码规则或删除断言。

初次外部场景包装器未设置生产Player的`InvariantGlobalization`，4张截图的小标题字体解析不同。
补齐该运行配置后重新跑完18场景，129张截图与协调者基线逐像素相同；对应运行是`scenarios-accepted/`。
原调查记录仍保留在`scenarios-final/`，不会把工具配置差异当作Player排序差异。

## 调查与范围

- 既有场景和trace共71,370帧，找到样例三组不同名字的排序候选。
  背景/情景的四个资源状态落在透明开孔内；corrupt路线的两组NPC/支援人物存在真实非透明交集。
- 在相同VM状态临时替换排序键、截图后立即恢复的外部工具中，两个首次相遇状态的完整逻辑画面
  分别相差236和11531像素。该比较包含当时对象alpha/其它遮挡，未叠加宿主Flip混合；
  与仅比较源图alpha的9609/11383交集计数含义不同。详见 `pixel-summary.json`。
- 官方素材中另有消息控制/滚动条、保留的光标、保留的标题菜单候选；记录时的整幅逻辑图交换均无差异。
  三条针对性路线的所有候选状态都没有同时可接收鼠标的兄弟对。场景工具的名称匹配等待仍可能变化。

## 冻结交付约定

`assemble-probe.ps1` 只组装本轮五项 payload、当前发布Player/CLI、runner及中文说明；
`build-info.json.kind=ordering-probe-v3`。前三项自动截图，只有automatic/main两题，场景时间57.5秒。

最终目录为 `tmp/native-probe/probe-<commit>/`，并列同名ZIP。冻结后用相同cmd.exe闭stdin演练复验，
输出放证据目录；工作缓存随后移出交付目录。最终路径、ZIP SHA-256、根目录清单、文件校验以及
进程清理结果写入 `tmp/p6-kit5/delivery.json`；这份清单指向冻结SHA，避免文档自引用改变SHA。

用户已提供`results-20261115-132802285`并确认全部预测，协调者将`238c01b`合入main并授权Phase B。
后续完整kit生成与基线验收见[Phase B记录](acceptance-kit5-phase-b.md)。
