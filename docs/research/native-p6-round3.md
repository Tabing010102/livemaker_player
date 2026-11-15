# P6-NATIVE 第3轮：标题采样、Menu可见性与WMV对照

原生输入：`tmp/native-smoke/eefdf96/results-20261115-223506179/`（默认231秒，15/19 complete）及
`results-20261115-224034850/`（Sweep308秒，28项complete或expectedWait）。开发侧原版运行次数为0。
本轮仅修改套件、采集运行器、审计和测试；证据根`tmp/p6-native/round3/`。

## 标题：修正采样时机，保持真白屏拒绝

协调者确认两种runtime均显示完整标题，`official-sample/00005667.png`、`official-modern/00005991.png`
已有背景、logo和6项；原运行器的`nonWhiteSamples=0`取自约4.5秒白色过渡。
新manifest使用`closeCheckpoint`，与观察型轮询共用严格规则：指定第71行、允许选择页与idle页、
至少3次命中跨1200ms、最近命中不超过1200ms，离开白名单即重置。满足后才保存
`captures/title-ready.png`、采样、关闭；result保留`closeCheckpoint`、`visualSampleMs`和`visualSampleCapture`。
提前退出不会绕过检查点被判complete。

替身新增三例：早期菜单访问→其它页白色过渡→稳定彩色标题；稳定但永久白屏；只访问一次菜单后继续其它页。
分别要求complete、白屏stopped、timeout。四个已完成判别任务的TextIns/MesNew/显式背景探针退役，
完整标题两种runtime继续作为回归入口，旧包证据仍在原目录。

顺带定位Sweep耗时：每条LiveLog都对整页运行Where-Object查类型。
`log-index-replay.json`重放19599行：旧查找13582ms，页/行索引（含构建）194ms，所有类型序列完全一致，
包括同一行WhileInit/While。运行器改为一次建索引；这个离线数值不是新Sweep实测耗时。

## transient：黑字黑底，且旧warm实际上选了cold

`VerificationScripts.Transient`原来只写字体高度，没有FONTCOLOR；stage为黑，Player缺省字体色也为0。
原版截图全黑，点击仍能进入回调，证明不能以“没有字”推断菜单不存在。
旧warm日志只出现transient-choice/load/after，**没有transient-warm.lsb命令**；之前的complete只证明到达共同保存终点。
`input-survey.json`保存前后所有合成Menu参数和旧分支证据。

新Menu：Arial24，白色普通文字、黄色悬停文字，对比底色，12px边距、16px行距、两行短标签Cold load/Warm load。
点击分别为(110,128)/(110,164)，避开旧第一项上边缘。warm必须观察到预热页最后Calc（SaveScreen新mem背景）；
cold禁止访问预热页。共享日志增量解析与退出补读均检查分支。

其它合成Menu：main原有白色正文，补显式悬停颜色；defaults创建的无TEXT空Menu是缺省值实验，不作为可选菜单。
独立审计覆盖全部合成归档的有文本Menu普通/悬停对比色。隐藏Player集成测试验证两个坐标分别命中0/1项，
普通与两种悬停截图的两个行区域均存在亮色文字；截图保存在`tests*/verification-transient-menu-*/`。
没有改动通用Menu尺寸/滚动条语义。

## WMV：只改变文件放置方式的原生对照

已知：归档None的MPG/AVI/RGB-AVI原生GAL有帧；同样None的WMV+DirectShow仍停Movie，WMP完成但GAL黑。
新增默认`video-wmv-loose`：WMV只在EXE旁、VF中不存在；Sweep保留`video-wmv`归档None。
两项显式设置`UseWMP=0`，使用完全相同WMV payload和smoke.lsb，均要求slot40及有效原生GAL帧。
独立check-kit核对文件存在/缺失、内容相等、脚本相等和后端设置。

下一轮判读：若loose完成且GAL有帧、archive仍停Movie，支持本机ASF读取路径不适配自定义归档流的解释；
若两者都停，继续看本机DirectShow解码/过滤器，不能宣称“散文件已修复”。

手册CP932转UTF8摘录在`manual/`，`manual-matches.json`保留源路径：

| 来源 | 内容 |
|---|---|
| livenovel/option8.html；安装器help/Novel/option8.html | “ムービーファイルをアーカイブ化”：勾选将动画放入归档；WMV/WMA需要WMP |
| 两份menu_scenario.html | 默认DirectShow；异常时可用game.ini的UseWMP=1回退；MOVIE目录为小说脚本的默认相对路径 |
| 安装器help/LiveMaker/project.html | 列出avi/wmv/asf/mpg/mpeg影片扩展名 |

未查到“WMV必须散放”的明文禁止；采用真实文件作为下一轮默认控制，而不是把假设写成通用格式规范。
Player的`FfmpegBackend.Prepare`已将VFS读取的解压bytes写为真实临时文件供FFmpeg读取，
不共享原版DirectShow流接口，无需添加WMV散放要求。

WMP原生GAL为1色/0非黑像素；overlay为9色/10非黑像素。它们的视频表面未进入本次SaveScreen，
统计与执行完成分开记录，保留窗口PNG供目视核对。

## 开发验收与交付

默认15项、Sweep29项，共44项，两个计划预算均212秒，实际耗时待原版。
中间包和冒烟包按新SHA生成，build-info记录身份；原版只由协调者运行。
本轮没有改编译器/VM/Player生产逻辑；全资源测试包含新的Menu像素和命中检查。
build为0警告/0错误；全资源1027通过、0跳过；独立冒烟审计35归档/3855份LSB，
中间构建37归档/3861份LSB，全部通过。

证据索引：`build-candidate.log`、`tests-resources.log`、`stub-final/self-test.json`、
`check-final.json`、`audit-final.json`、`dry-final-*.log`及最终`delivery.json`。
替身28例覆盖标题过渡/永久白屏/非稳定菜单、正确/错误分支，以及原有日志、输入时序和清理测试。
并发构建时替身暴露进程枚举MainModule可为空的退出竞态，已增加空值防护，后续完整替身通过。
