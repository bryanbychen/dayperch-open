# 上游审查记录

**2026-12-14 · A0**　[审查快照 61f46f2d](https://github.com/WastedDesigner/KinetikCalendar/tree/61f46f2d03b57bbae53904396d5dd033e5178466) 含两份生产 C# 文件，共 6,377 行。项目版本为 [3.1.1](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.csproj#L15-L20)。以下结果仅适用于这个快照。Dayperch 的验收条件另见[验证矩阵](validation-matrix.md)。

审查用 Roslyn 在 .NET 10 进程内编译未改动的上游源码，定义 NET，使用合成输入、回环 HTTP 和离屏绘制。未启动上游应用的主消息循环。以下两项在方法层复现，没有实际事故的崩溃栈，无法判定具体某次退出由哪项引起。

## T01　设置页的主题解析发生循环

**入口。** [打开设置](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L4165-L4177) 后，在[主题图库](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L4466-L4474) 选择一次“跟随应用主题”（App）就具备触发条件。此处要区分图库的 App 和托盘里的套件主题菜单。

**受控复核。** 仅在隔离测试进程操作，先为委托加重入保护，避免真的耗尽堆栈。

1. 未绑定时用 App 调用主题解析，得到正常结果。改为固定主题并调用 SigUI.Bind，保留它注册的原委托。
2. 包装原委托，前四次进入时继续执行，第五次记录调用栈并主动停止。每个输入单独计数，依次请求 Theme.Resolve 与 Look.Current。
3. 七个固定主题和 Auto 各进入一次。切到 App 后，第一次请求就反复进入同一组方法，触发第五次保护停止。

**原因。** [Resolve / Get](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L394-L426) 在 App 分支读取 [Look.Current](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/SuiteSupport.cs#L501-L514)，后者优先调用 [绑定委托](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L3427-L3436)。委托计算缓存键前又以同一配置调用 Resolve。

**对照。** 七个固定主题加 Auto，每轮八帧。95% 预览、95% 窗口透明度和 58% 灰度路径各 50 轮，合计 1,200 帧，离屏 Paint 未抛错。此实验没有测量真实窗口句柄、预览控件或长时资源曲线，不能排除其他故障。

**设计约束。** 系统外观和用户选择只向下生成主题快照。组件读取已解析的结果，解析器不回调窗口或读取全局当前主题。

## N01　HTTP 错误处理再次抛出异常

**受控复核。** 回环服务器依次返回无正文的 304、404、429、500。调用 Net.Download，将其产生的原异常交给 Net.Friendly，在方法边界捕获结果。

| HTTP 状态 | 观察结果 |
|---|---|
| 304 | 返回空值，表示没有更新 |
| 404、429、500 | 下载先产生 WebException，错误信息转换又抛出 ObjectDisposedException，栈顶为 HttpWebResponse.get_StatusCode |

[下载异常分支](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L532-L541) 关闭响应后重抛，[错误信息转换](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L551-L563) 再次读取响应状态。调用点包括[同步失败处理](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L596-L605)及[测试链接](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L4747-L4764)。

**设计约束。** 在处置响应前保存状态值。每个来源独立处理错误，在清理阶段释放忙标志，失败保留上次有效数据。仅验证状态码映射无法替代完整网络测试。

## 其他影响设计的证据

| 类型 | 观察 | 验收重点 |
|---|---|---|
| 源码 | [桌面模式](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L2642-L2664) 通过非激活窗口压底，[上游说明](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/README.md#L196) 提及 Win+D 可能隐藏组件。 | 分开验证层级、显示桌面和托盘找回。 |
| 方法实测 | [布局计算](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L2147-L2157) 在五周月历、普通密度、缩放 1、最大高度 200 时得到可见高度与滑块高度均为 −66。 | 小尺寸可滚动，日期和事件可达。 |
| 方法实测 | [字体判定](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L1173-L1183) 严格比较名称。测试环境能创建微软雅黑、宋体，但返回英文族名，导致中文别名判定失败。 | 分开验证别名、字形回退和混排实际显示。 |
| 方法实测 | [年度规则](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L1018-L1025) 将全年第 20 个周一按单月寻找，[RFC 5545 示例](https://www.rfc-editor.org/rfc/rfc5545.html#section-3.8.5.3) 从 1997 年起到 2027 年前未产生实例。 | 为时区、夏令时缺口、额外日期与例外建立测试数据。 |
| 静态风险 | [后台使用可变来源](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L577-L590)，[界面可同时修改地址](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L4414-L4436)。旧响应可能写入新来源，尚未实测此竞争。 | 按来源和修订号提交，延迟旧请求再编辑或删除。 |
| 源码 | [保存过程](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L287-L314) 先删后建所有源，直接保存订阅地址。[备份](https://github.com/WastedDesigner/KinetikCalendar/blob/61f46f2d03b57bbae53904396d5dd033e5178466/KinetikCalendar.cs#L4861-L4867) 导出整键。 | 分离偏好和来源，原子提交，默认备份不含秘密。 |
