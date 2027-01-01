# 纳纳启动器 · NanaLauncher

面向 Windows x64 的原神社区启动器，基于 FufuLauncher 的 MIT 许可源码独立维护。主程序使用本地配置，米游社、HoYoLAB 等功能由客户端直接连接对应服务。版本公告和公开插件目录使用 GitHub Releases。

**[下载最新测试版 · Windows x64](https://github.com/Nya-Nya-Hoshino/NanaLauncher/releases/latest)**　·　[更新日志](https://github.com/Nya-Nya-Hoshino/NanaLauncher/releases/latest)　·　[使用说明](BETA.md)　·　[构建与发布](NANA-DEVELOPMENT.md)

Beta 5 发行包已内置 7.3 主插件，并新增「从 Fufu 迁移」：可把本机 FufuLauncher 的 FPS 等其它插件、预设和可选原生注入器复制到纳纳目录，并在启动前按游戏版本和启用状态生成多 DLL 注入计划。缺少原生注入器时使用内置受管注入器。

<img src="FufuLauncher/Assets/icon.png" alt="趴在纸箱上的猫猫纳西妲" width="144" />

Beta 采用纳西妲主题。首次启动显示内置须弥森林壁纸。切换后，可在「设置 → 图源」点击猫猫图标恢复。已有自定义图片、轮播和手动配色优先。

![须弥林间](FufuLauncher/Assets/bg.png)

## 开始测试

1. 将 ZIP **全部解压**到独立的可写目录，双击 **NanaLauncher.exe**。
2. 首次使用时指定原神安装路径。独立配置默认位于 %LOCALAPPDATA%\NanaLauncher。
3. 从「设置中心 → 版本更新」查看来源。公开测试包已配置为 `Nya-Nya-Hoshino/NanaLauncher`，无需令牌。

[美术提示词与资源](artwork/PROMPTS.md)

## GitHub 连接

点击「复制下载链接」可取得所选线路对应的 Windows x64 ZIP 地址。请从 GitHub 发布页下载同名 .sha256 文件，解压前用 PowerShell 的 Get-FileHash 对照文件摘要。

打开「设置中心 → 版本更新」，选择 GitHub 直连或自定义 HTTPS 镜像，测试连接后保存。镜像采用前缀拼接完整 GitHub 链接。插件目录和校验值走直连，下载完成后核对 SHA-256。米游社等服务独立直连。

## Beta 5 现状

- 已构建 Windows x64 主程序并通过迁移/注入计划测试。受管注入器已用本地 x64 测试进程加载 FPS 插件；完整游戏内钩子表现需要在真实 7.3 客户端上验证。
- 程序从 GitHub 获取版本清单和公开插件目录。新版通过浏览器下载，原站云同步和开发者申请服务已停用。商城条目可声明 `game_versions`，安装前会拦截明显不兼容的构建。
- 发布包已带 7.3 主插件 `FufuLauncher.UnlockerIsland.dll` 与对应配置；FPS 等其它插件仍可从用户自己的 FufuLauncher 安装迁移。当前公开插件目录为空。独立组件核对记录见 [BetaSource.json](BetaSource.json)。
- 7.3 主插件的钩子证据、游戏/注入器 SHA-256 和维护流程见 `Assets/Plugins/hooks-7.3.0.json` 与 [开发说明](NANA-DEVELOPMENT.md)。

## 开发

使用 Windows、.NET 10 SDK 和 Windows 11 SDK。主项目位于 [FufuLauncher/FufuLauncher.csproj](FufuLauncher/FufuLauncher.csproj)，程序集使用 NanaLauncher，保留上游命名空间以兼容 WinUI。

~~~powershell
./Publish-Nana.ps1 -Repository Nya-Nya-Hoshino/NanaLauncher
./NanaBetaTests.ps1 -Package ./artifacts/v0.1.0.5/NanaLauncher-win-x64
dotnet test ./FufuLauncher.PluginTests/FufuLauncher.PluginTests.csproj -c Release -p:Platform=x64 -p:RuntimeIdentifier=win-x64
~~~

问题反馈请附系统版本、启动器版本、复现步骤和已脱敏的错误内容。[提交反馈](https://github.com/Nya-Nya-Hoshino/NanaLauncher/issues)

来自 FufuLauncher 社区源码的独立分支，非米哈游官方产品。原作者署名及 MIT 许可见 [LICENSE](LICENSE)，第三方许可见 [Licenses](FufuLauncher/Licenses)。
