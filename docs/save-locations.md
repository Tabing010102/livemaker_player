# 存档位置

Stage 1 的存档位置策略由 `SaveLocationResolver` 在创建 VFS 和 VM 前解析。模式、配置键和用户可见命令见 [调试控制台](debug-console.md#存档位置)；发布写入点和回退路径见 [发布数据目录](design/release.md#data-paths)。

解析优先级为：命令行 `--save-dir`、命令行 `--save-mode`、设置 `LM_DATA_DIR` 时的 `player-data` 隔离、当前游戏覆盖、全局默认。默认模式为 `game-data`。设置文件保留未知字段，默认模式和空的游戏覆盖省略。

游戏目录内的数据目录和存档目录是 Player 的内部文件。VFS loose 层、资源枚举和快照哈希都会排除它们。这样 F12 截图、脚本导出、存档和快照缓存不会变成游戏资源，也不会让快照因这些文件变化而失效。
