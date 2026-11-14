P6-KIT4 组件属性确认包（probe v2）

双击 Start-Probes.cmd。共五项，画面运行约一分钟，结束后按提示选择1–4。
窗口自行退出或在20秒后关闭；最后命令窗口会暂停。请发回根目录新生成的 results-日期时间.zip。

1. P-GAL-FULL 自制图在前：应先 AFTER OUR GAL，最后 AFTER SAMPLE GAL，并自行退出。
2. P-GAL-FULL 样例图在前：应先 AFTER SAMPLE GAL，最后 AFTER OUR GAL，并自行退出。
3. P-MENU-FULL：约9秒内点击左右两侧各一项；两边项目应可见，点击出现对应 CLICK 提示。
4. automatic FULL：应越过 transitions.lsb(9)，显示棋盘格和转场；20秒关闭。
5. main FULL：主菜单项目应可见；只观察，不用进入实验；20秒关闭。

每项附LiveLog，自动收集双日志、最后命令映射和前台截图。若有弹窗/黑屏，请按实际所见回答。
运行环境沿用上次：PowerShell 7、Locale Emulator（每应用日语配置）。

演练：Start-Probes.cmd -DryRun
演练使用包内Player读取同一批资源，不代表原版实跑结果；问题自动填4。
可指定输出：Start-Probes.cmd -Output "D:\反馈\probe-v2"
