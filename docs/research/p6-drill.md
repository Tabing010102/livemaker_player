# ドリル三作：从 EXE 到标题和开场

## 可复验的路径

`LM_DRILL_DIR` 指到包含三个 RJ 发行文件夹的父目录。`DrillOpeningTests` 从各自 EXE 新开 VM、用实际选择/输入走到至少三页正文；不跳脚本、不改游戏变量。`VfArchiveTests.PatchedDrillGamesResolveRuntimeAndReadAcrossVolumeBoundary` 校验分卷、物理/在用项数和跨 1 / 4 GiB 的条目 CRC。均未设置环境变量时跳过。

| 版本 | 实际入口 | 标题及前三页（零基脚本 PC） |
|---|---|---|
| RJ146346 v1.10 | `bokuyome.exe` 内附 VF102，2,081 项 | 新游戏状态先选高清/低清、播放 `movie\ロゴ音なし.wmv`、八页引子，然后显示 TOP 菜单；有随包 Status 时可直接到 TOP。点「はじめから」（Button00），填写姓名、OK，进入 `00004994.lsb` PC199 的连续对话页。|
| RJ102113 v1.10 | `paradise.exe` → `game.ext`（2 卷） | `00000020.lsb` PC121 用 `movie\タイトル.wmv` 循环显示 **Push Click**，等一次点击；输入姓和名、OK、选「はい」，进入 `000016AC.lsb` PC288。|
| RJ01230478 v1.11 | `殻の王国.exe` → `game.ext`（16 卷） | 播片后标题实际选择项 `NEW GAME`，进入 `00007F7A.lsb`。玉座の間开场后 PC220/224/228 有三页可辨认文字。|

见 [COMP-DRILL-VF、COMP-DRILL-TEXT、COMP-DRILL-MES](../compatibility.md#comp-drill-vf) 与原生 [VF](ida/vm.md)、[消息框](ida/text.md) 地标。源语料按物理 VF、当前可挂载资源区分；不要把 `/ゲームメイン.lsb` 之类的旧记录去斜杠挂成正式入口。正式路径和保留项的名字在原版 VF 目录中分别登记，错误串里虽然提及冒号，触发检查的是开头斜杠。

## 隐藏播放器证据

工作区 `tmp/p6-drill/<RJ号>/verified/` 下 `route.json`、`report.json`、`player.log` 和 `shots/` 对应同一次运行。各游戏 `title.png` 为实际标题，RJ146346 的 `page-002…004`、RJ102113 的 `page-003…005`、RJ01230478 的 `page-001…003` 为正文。标题电影的等待同时断言点击前仍是标题 WMV，避免把瞬间路过标题当作可操作状态。RJ146346 的 `fresh-verified/` 有独立空 VF 存档启动、首次画质选择、开场 WMV 及引子，使用宿主的 FFmpeg/ffprobe，从原包按条目读影片。没有复制游戏目录或重新封包。

P6-MEDIA-INPROC 另用 `dacf8e8` 的发行包从空 Status 隐藏运行 RJ146346 一次（`tmp/p6-media-inproc/RJ146346/`）。开场两次断言 `ムービー.PR_SOURCE=movie\ロゴ音なし.wmv`，3,376 / 4,480 ms 的画面不同；38,016 ms 到达 TOP 选择菜单。14 步通过，Player 无媒体错误，仅有实包已知的 `ＭＢＯＸ完成.gal` 缺图。此证据验证归档内 WMV 能在进程内播放，不用于推断声音设备唇同步。

## 待实机对照

- **DRILL-IMG**：样例原生已确认普通缺图使用透明 8×8 占位（COMP-FX-02）；三作没有依据支持按近似名替图。RJ146346 实包没有 `ＭＢＯＸ完成.gal`，RJ102113 没有 `文字列選択\なし.gal`；保留原诊断。用户可在隔离的原版副本用相同 Status，从标题进入姓名输入与第一句对话；截图、记录消息底板和输入框边缘是否留空，是否弹出资源错误。若需要验证精确尺寸，另用合成脚本建一个缺源 Img，并显示 PR_WIDTH/HEIGHT、截取其覆盖区。区分透明占位、对话框报错与实际替代图，不从 Player 截图反推原版像素。
- **DRILL-OLD**：只为核对显式请求的边界，在合成测试包里保留 `old.txt`（内容 A）、`/old.txt`（B）和第二个 `/old.txt`（C）；无同名散文件。原版小脚本分别 `FileExists` / `LoadTextFile` 显示两种名字及结果，记录普通名字是否为 A，显式前缀会读 B/C、常规名字还是失败。三款游戏的启动脚本不要求读取这些历史项。实测前不把绝对路径挂到 VFS。
