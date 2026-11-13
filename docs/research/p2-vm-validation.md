# P2-VM 验证记录（2026-11-14）

工作分支 `p2-vm`，已合并 main `b5dd57a`（P3、P2-M 和修正后的 GAL 夹具）。
SDK 10.0.404，Windows x64；全部构建、测试和 CLI 运行都在 `wt/p2-vm`。

## 构建及全量测试

```powershell
dotnet build --no-restore

$env:LM_SAMPLE_GAME='D:\OpenSourceProjects\livemaker_player\exapmle\G-RJ124341-Ver1.07'
$env:LM_OFFICIAL_DIR='D:\OpenSourceProjects\livemaker_player\tmp\official'
$env:LM_SAMPLE_EXTRACT='D:\OpenSourceProjects\livemaker_player\tmp\game_pylm'
dotnet test --no-build

Remove-Item Env:LM_SAMPLE_GAME,Env:LM_OFFICIAL_DIR,Env:LM_SAMPLE_EXTRACT -ErrorAction SilentlyContinue
dotnet test --no-build
```

| 检查 | 结果 |
| --- | --- |
| 全解决方案构建 | 0 警告、0 错误 |
| 三个资源变量已设置 | 246 总计，244 通过、2 跳过、0 失败 |
| 三个资源变量未设置 | 246 总计，220 通过、26 跳过、0 失败 |

两项始终跳过的是 P2-M 的 `LM_GPU_TESTS` 和 `LM_SOUNDFONT` 可选项。本线没有启动真实窗口、
音频设备或原游戏。新增 VM/表达式/DB 测试均使用虚拟时间。

合并前的 `render/pic.gal` 曾因缺帧尾矩形表失败；main 的夹具修正解决该问题，没有在 VM
加入容忍损坏 GAL 的特判。一次全解决方案命名空间过滤曾因 Player 测试项目匹配零项退出 8；
定向检查改用 `dotnet test --project tests/LiveMaker.Tests ...`，最终验收使用上面的无过滤全量命令。

## 样例 trace

```powershell
dotnet run --no-build --project src/LiveMaker.Cli -- trace `
  '../../exapmle/G-RJ124341-Ver1.07/Game.exe' --steps 200000 --time-ms 180000
```

结果：退出码 **0**，启动脚本 `ノベルシステム\START.lsb`，分辨率 800×600，默认选择第一项。

| 指标 | 值 |
| --- | ---: |
| 执行指令 | 200000 |
| 虚拟时间 | 43984 ms |
| 非空文本页输出 | 15 |
| 事件派发 | 3529 |
| 文本事件批次 | 103 |
| 异常 | 0 |
| 常规单轮预算耗尽提示 | 0 |

标题“スタート”在 9264 ms 被选中；`00000001.lsb` 指令 125、129 先输出两页，
指令 135 的第 0–8 页依次输出于 23968–26752 ms，其中下一页在 24032 ms，之后在
24368 ms 又翻一页。后续进入 `00000CBB.lsb` 的界面文字，42864 ms 选择预览菜单项。
最终因**总步数预算**停止在 `000000FD.lsb:276 [pc=221]`，State=Running，不是游戏通关。
此后含角色/界面动态操作，仍需真实输入集成及 Phase 4 扩展。

未实现/缺失清单（没有 `unimpl:func`）：

| 种类/名称 | 次数 | 首次位置 |
| --- | ---: | --- |
| cmd FormatHist | 7 | メッセージボックス作成.lsb:200 [pc=200] |
| resource グラフィック\キャラ\コマンド\0.gal | 5 | 00000007.lsb:1195 [pc=1044] |
| resource runimage\グラフィック\キャラ\ダミー.gal | 4 | 00000537.lsb:321 [pc=306] |
| resource グラフィック\キャラ\立ち\表情\立ち【顔色】ダミー.gal | 2 | 00000537.lsb:316 [pc=301] |
| audio fade-out | 1 | ノベルシステム\メッセージボックス\イベント.lsb:602 [pc=589] |

这些路径是动态求值结果，暂未证明是预期缺图还是模拟状态偏差；没有静默替换成别的资源。
字体度量、格式化历史、Cinema/LiveMotion、PropMotion、存档等仍按设计文档的范围保留。

## 语义与数据检查

- 附录 A 的 81 个函数加 DBDirectGetStr，82 个名称都在函数分发器中有实现入口；总计 117 个入口。
  宿主效果仍由注入接口决定，入口覆盖不等于外部副作用或存档已经实现。
- LPB 尾部完整解析：样例 112 项 / 3949 字节，官方 11 项 / 394 字节，均恰好到 EOF。
- 全部样例音频头：46 MIDI + 175 OGG，时长均大于零，循环点在时间线内。
- Q7、运算类型、编号映射、Chr 字节拼接、声音单位冲突见 COMP-VM-01–10。
- IDA 的新增函数名已保存到 `tmp/Game_runtime.exe.i64`，会话 `livemaker_runtime`。
  未接触其它代理的 IDA 副本/会话。
