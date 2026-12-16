# Dayperch

**Windows desktop calendar widget and local task planner / Windows 桌面日历组件与本机待办**

[Download 1.0 for Windows x64 (ZIP) / 下载 1.0 Windows x64 ZIP](https://github.com/bryanbychen/dayperch-open/releases/download/v1.0.0/Dayperch-1.0.0-win-x64.zip) · [SHA-256 checksum / SHA-256 校验](https://github.com/bryanbychen/dayperch-open/releases/download/v1.0.0/Dayperch-1.0.0-win-x64.zip.sha256) · [Latest release / 最新发布](https://github.com/bryanbychen/dayperch-open/releases/latest)

[English](#english) · [简体中文](#简体中文) · [English guide](docs/manual.en.md) · [使用手册](docs/manual.md)

<a name="实机截图--windows-screenshots"></a>

## Windows screenshots / 实机截图

Dayperch 1.0’s Windows UI with sample data. The standalone widget is shown on a custom demo background. / Dayperch 1.0 的 Windows 界面，使用虚构日程。独立组件放在自制演示背景上。

**Dark + Rust week view: task inbox and time blocking / 深色 Rust 周历：待办收件箱与时间块**

![Dark + Rust week view with color-coded events, a task inbox, and a scheduled task block. Rust 深色周历，同屏显示分类日程、待办收件箱和已排时间块。](docs/screenshots/windows-v1.0.0-week-view.png)

**Light + Azure desktop widget: today’s agenda and tasks / 浅色 Azure 桌面组件：今日议程与待办**

![Standalone Light + Azure desktop widget showing dates, sample events, and a task. 浅色 Azure 独立桌面组件，显示日期、示例日程和一条待办。](docs/screenshots/windows-v1.0.0-desktop-widget.png)

## English

**Dayperch is a Windows desktop calendar and planner.** Keep today's agenda in a desktop widget, organize local tasks without signing in, and read iCal subscriptions.

- **Plan your time:** switch between day, week, and month; arrange local tasks in work blocks, edit local events and notes, and use category colors.
- **Make it comfortable:** change theme, interface text size, or panel opacity, and keep several local images in the background gallery. Images are not uploaded.
- **Get started:** ten interface languages, with a Spotlight tour that uses practice data. A new profile checks iCal subscriptions every 10 minutes while the app is running. You can also refresh manually; providers may publish changes later.
- **Optional Google experiment:** off by default and requires developer mode. Only the dedicated, app-created secondary Google test calendar can be used. It does not write to iCloud or Outlook or synchronize local tasks or work blocks.
- **Back up locally:** export saved plans and preferences, not images, subscriptions, or authorization. Recovery writes to a new folder before you apply it.

### Install

Download the Windows x64 self-contained ZIP from the corresponding GitHub Release. Extract it to a new directory and open `Dayperch.exe` there. Keep the accompanying files together; this ZIP bundles .NET. Compare the ZIP's SHA-256 with the checksum for that release. See [Windows setup and recovery](docs/windows-setup-recovery.md).

Settings → About shows the running version and opens the local copy-only feedback form. Use fictional events in reports and omit private feeds, account details, credentials, and personal screenshots.

## 简体中文

**Dayperch 是 Windows 桌面日历和计划工具。** 不登录也能安排本地任务，把今天的日程留在桌面上，并读取 iCal 订阅。

- **安排时间：**按日、周、月查看日历，把待办排成工作时间块，编辑本地日程及备注，用分类颜色区分事项。
- **调整界面：**在「个性化」调整主题、字号和面板不透明度，也可导入多张本机背景图。图片不会上传。
- **上手和同步：**支持十种界面语言和聚光灯引导。新配置在运行时默认每 10 分钟检查 iCal 订阅，也能随时手动刷新。上游发布时间由来源决定。
- **Google 实验功能：**默认关闭，只在开发者模式下与应用创建的专用次级测试日历使用。不写回 iCloud 或 Outlook，也不把本机待办和工作时间块同步到云端。
- **本机备份：**导出已保存的本机计划和偏好，不包含图片、订阅或授权；恢复先写入新文件夹，不会自动覆盖当前数据。

### 安装

从对应版本的 GitHub Release 获取 Windows x64 自包含 ZIP。完整解压到新目录，打开其中的 `Dayperch.exe`；不要只移动 EXE。该 ZIP 内含运行时，不必另装 .NET。对照该版本的 SHA-256 清单验证下载。安装、核验和回退见 [Windows 安装与恢复指南](docs/windows-setup-recovery.md)。

在「设置 → 关于」可查看实际版本号，也可打开本机「反馈」预览并复制报告。报告问题请用虚构日程，不要附私人订阅链接、账号数据或截图。

## License / 许可

Dayperch's own work is distributed under the [Apache License 2.0](LICENSE). See [NOTICE](NOTICE.md), [licensing and provenance](docs/licensing.md), and [third-party notices](third-party/README.md). We acknowledge Kinetik Calendar for its inspiration. / Dayperch 自有部分按 Apache-2.0 许可分发。感谢 Kinetik Calendar 的启发。

## A note from the author

Thanks for trying Dayperch! If something feels awkward to use or there’s a feature you’d like to see, I’d love to hear from you in [GitHub Issues](https://github.com/bryanbychen/dayperch-open/issues). I appreciate every suggestion.

## 作者的话

欢迎试用 Dayperch！如果有哪里用着不顺手，或者有你希望加入的功能，欢迎到 [GitHub Issues](https://github.com/bryanbychen/dayperch-open/issues) 告诉我。感谢每一条建议。
