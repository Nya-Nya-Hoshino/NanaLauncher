<p align="center">
  <img src="NanaLauncher/Assets/icon.png" alt="趴在纸箱上的猫猫纳西妲" width="132" />
</p>

<h1 align="center">纳纳启动器 · NanaLauncher</h1>

<p align="center">
  面向 Windows x64 的原神社区启动器<br />
  本地管理游戏与账号，直连米游社和 HoYoLAB，通过 GitHub 获取更新。
</p>

<p align="center">
  <a href="https://github.com/Nya-Nya-Hoshino/NanaLauncher/releases/latest"><b>下载最新测试版</b></a>
  · <a href="BETA.md">使用说明</a>
  · <a href="NANA-DEVELOPMENT.md">开发文档</a>
  · <a href="https://github.com/Nya-Nya-Hoshino/NanaLauncher/issues">问题反馈</a>
</p>

![纳纳启动器内置壁纸，纳西妲在须弥林间阅读](NanaLauncher/Assets/bg.png)

## 快速开始

1. 在发布页下载 Windows x64 压缩包和对应的 `.sha256` 文件。核对校验值后，将压缩包完整解压到独立的可写目录。
2. 运行 `NanaLauncher.exe`，首次启动时选择游戏安装目录。启动器默认将用户数据保存在 `%LOCALAPPDATA%\NanaLauncher`。
3. 打开 **设置中心 → 版本更新**，选择 GitHub 直连或自定义 HTTPS 镜像。读取公开版本信息无需 GitHub 令牌。

启动器无需自建后端。游戏更新、签到和账号查询仍需连接相应的在线服务。原站云同步和开发者申请服务已停用。

## Beta 5 的插件

**Beta 5 已内置主插件和配套配置。** 仓库中的插件文件与商城上架清单分别维护。

| 位置 | 内容 |
| --- | --- |
| [内置插件目录](NanaLauncher/Plugins/NanaPlugin/) | 包含主插件文件 `NanaLauncher.UnlockerIsland.dll` 和 `config.ini`。 |
| [商城上架清单](ReleaseFiles/plugins.json) | 仅列出可从商城另行获取的插件。当前没有额外上架条目。 |

主插件配置标注的目标游戏版本为 7.3，游戏内兼容性尚未完整验证。组件来源见 [BetaSource.json](BetaSource.json)。

## 参与开发

使用 Windows、.NET 10 SDK 和 Windows 11 SDK。打开 [NanaLauncher.slnx](NanaLauncher.slnx) 可查看主项目与两组测试。

| 目录 | 用途 |
| --- | --- |
| [NanaLauncher](NanaLauncher/) | WinUI 主程序、服务、界面和本地化资源 |
| [NanaLauncher.Tests](NanaLauncher.Tests/) | 通用功能与本地化测试 |
| [NanaLauncher.PluginTests](NanaLauncher.PluginTests/) | 插件相关测试 |
| [ReleaseFiles](ReleaseFiles/) | 版本公告、更新说明和商城清单 |
| [artwork](artwork/PROMPTS.md) | 纳西妲主题图标、壁纸及创作记录 |

反馈问题时请附系统版本、启动器版本、复现步骤和脱敏后的错误信息。请勿上传账号凭据或完整的个人配置目录。

## 许可与致谢

纳纳启动器基于 FufuLauncher 社区源码独立维护，非米哈游官方产品。感谢原作者和社区贡献者。请参阅 [MIT 许可](LICENSE) 和 [第三方许可](NanaLauncher/Licenses/)。
