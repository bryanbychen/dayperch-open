# 第三方许可与归属

本目录适用于 Dayperch 的 .NET 10 构建。分发包含下列组件的版本时，请随附整个目录。更新依赖后应重新核对 NuGet 包元数据、许可证、通知和嵌入的时区数据。

| 组件 | 归属与随附文件 | 固定版本来源 |
|---|---|---|
| [Ical.Net 5.2.4](https://www.nuget.org/packages/Ical.Net/5.2.4) | Copyright 2007-2026 ical-org。Douglas Day、Rian Stockbower 和 ical-org Project 的声明见 [MIT 全文](Ical.Net-MIT.txt)。 | [license.md](https://github.com/ical-org/ical.net/blob/9efe46c5183a1a81b6630168564a03b3d2da8a3b/license.md) |
| [NodaTime 3.2.2](https://www.nuget.org/packages/NodaTime/3.2.2) | Jon Skeet 及贡献者。[Apache-2.0 全文](NodaTime-Apache-2.0.txt) 和 [NOTICE](NodaTime-NOTICE.txt) 包含适用的许可及 Joda Time 归属说明。 | [LICENSE.txt](https://github.com/nodatime/nodatime/blob/e56daa2599a4d1917065c015bda923e7a352a236/LICENSE.txt) · [NOTICE.txt](https://github.com/nodatime/nodatime/blob/e56daa2599a4d1917065c015bda923e7a352a236/NOTICE.txt) |
| IANA 时区数据库 2025b | NodaTime 内嵌的时区数据。上游将数据列入公有领域，另列代码例外，见 [tzdb 声明](tzdb-2025b-LICENSE.txt)。 | [2025b LICENSE](https://github.com/eggert/tz/blob/7e1145bfdb9630c127841dc8ce808a937a300938/LICENSE) |
| Unicode CLDR 45 Windows 时区映射 | 映射文件 Copyright © 1991-2013 Unicode, Inc.。另附 [Unicode License V3](CLDR-45-UNICODE-LICENSE.txt)。 | [NodaTime 数据文件](https://github.com/nodatime/nodatime/blob/e56daa2599a4d1917065c015bda923e7a352a236/data/cldr/windowsZones-45.xml) · [CLDR 原件](https://github.com/unicode-org/cldr/blob/dd5776f650183c9172abe2a57313ed41619d41fb/common/supplemental/windowsZones.xml) · [许可](https://github.com/unicode-org/cldr/blob/dd5776f650183c9172abe2a57313ed41619d41fb/LICENSE) |

Ical.Net 的上游测试目录 `Ical.Net.Tests/contrib` 未随本项目引入。NodaTime 为 Ical.Net 的传递依赖。已核对 NodaTime 3.2.2 的 net8.0 程序集所报告的时区数据版本，并比对了 504 条 Windows 时区映射。五份许可与通知文件均保留上游原文。
