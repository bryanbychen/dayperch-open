# Dayperch 1.0.0 | Windows setup and recovery

1. Download the Windows x64 self-contained ZIP and its SHA-256 file from the same GitHub Release. Compare the published value with `Get-FileHash -Algorithm SHA256 .\Dayperch-1.0.0-win-x64.zip`. The hash detects a changed file; it is not a Windows code signature.
2. Extract **all** files to a fresh folder and run `Dayperch.exe` there. This ZIP includes the .NET Desktop runtime, so it does not need a system-wide .NET installation. No installer runs, and the app does not download or install updates for you. Respect OS and organization controls.
3. Before switching versions, exit Dayperch from the tray and keep the old application folder and its compatible profile backup. The app stores data separately. Isolated trial profiles are not imported automatically. For a rollback, start the old EXE with a compatible backup; do not point an older build at newer data it cannot understand.
4. To back up saved local plans and preferences, use Help → Local backup and export to a new file. This does not include draft forms, backgrounds, subscriptions, authorization, or an entire profile. Windows-protected plans require the same Windows user and computer. Preferences are not encrypted and can contain category names. Keep backups private.
5. Inspect before recovering. Recovery puts validated files in a new **Dayperch-Recovered** folder and does not write over active data. To use recovered files, quit the app, save copies of the existing files, and replace only the corresponding files present in the new directory. If unsure which profile you are using, stop rather than guessing. To undo, quit, restore your originals, and remove only files you deliberately added during recovery.

## 中文速查

1. 在对应的 GitHub Release 下载 Windows x64 自包含 ZIP 和 SHA-256 清单，核对下载后再使用。哈希用于核对文件字节，不等于 Windows 代码签名。
2. **完整解压**到新目录，打开其中的 `Dayperch.exe`。请保留同目录文件。ZIP 已带 .NET 桌面运行时，不用额外安装 .NET；程序不会自动下载安装更新。
3. 换版前，先从托盘退出，保留旧程序目录及旧版兼容的数据备份。数据与程序分开存放，不会自动迁移隔离的预览资料。回退时请用旧 EXE 和相应的旧备份，不要让旧版直接打开它不支持的新版资料。
4. 帮助 → 本机备份，只导出已保存的本地待办、日程和偏好，不包括表单草稿、背景图、订阅、授权或整个配置。Windows 加密的计划只能在原先用户和原电脑上恢复，偏好文件可能含分类名称，备份不要公开。
5. 先检查，再恢复到新建的 **Dayperch-Recovered** 文件夹。程序不会自动覆盖当前资料。若要手动应用，先从托盘彻底退出，另存原配置的同名文件，再复制恢复目录里实际存在的文件。若不确定配置位置，不要猜。撤销时退出并放回原文件，只移除本次恢复时亲自添加的文件。
