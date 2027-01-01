# 纳纳启动器 · NanaLauncher

面向 Windows x64 的原神社区启动器，基于 FufuLauncher 的 MIT 许可源码独立维护。主程序使用本地配置，米游社、HoYoLAB 等功能由客户端直接连接对应服务。版本公告和公开插件目录使用 GitHub Releases。

**[下载 Beta 3 · Windows x64](https://github.com/Nya-Nya-Hoshino/NanaLauncher/releases/download/v0.1.0.3/NanaLauncher-0.1.0.3-win-x64.zip)**　·　[更新日志](https://github.com/Nya-Nya-Hoshino/NanaLauncher/releases/latest)　·　[使用说明](BETA.md)　·　[构建与发布](NANA-DEVELOPMENT.md)

<img src="FufuLauncher/Assets/icon.png" alt="趴在纸箱上的猫猫纳西妲" width="144" />

Beta 3 采用纳西妲主题。首次启动显示内置须弥森林壁纸。切换后，可在「设置 → 图源」点击猫猫图标恢复。已有自定义图片、轮播和手动配色优先。

![须弥林间](FufuLauncher/Assets/bg.png)

## 开始测试

1. 将 ZIP **全部解压**到独立的可写目录，双击 **NanaLauncher.exe**。
2. 首次使用时指定原神安装路径。独立配置默认位于 %LOCALAPPDATA%\NanaLauncher。
3. 从「设置中心 → 版本更新」查看来源。公开测试包已配置为 `Nya-Nya-Hoshino/NanaLauncher`，无需令牌。

[美术提示词与资源](artwork/PROMPTS.md)

## GitHub 连接

点击「复制下载链接」可取得所选线路对应的 Windows x64 ZIP 地址。请从 GitHub 发布页下载同名 .sha256 文件，解压前用 PowerShell 的 Get-FileHash 对照文件摘要。

打开「设置中心 → 版本更新」，选择 GitHub 直连或自定义 HTTPS 镜像，测试连接后保存。镜像采用前缀拼接完整 GitHub 链接。插件目录和校验值走直连，下载完成后核对 SHA-256。米游社等服务独立直连。

## Beta 3 现状

- 已实测 Windows x64 启动和设置页。保留普通游戏启动、角色信息、签到和实时便笺等直连入口。账号操作与游戏内表现仍需实际测试。
- 程序从 GitHub 获取版本清单和公开插件目录。新版通过浏览器下载，原站云同步和开发者申请服务已停用。
- 发布包仅包含主插件配置模板。当前公开插件目录为空，**未捆绑核心插件 DLL**。独立组件核对记录见 [BetaSource.json](BetaSource.json)。

## 开发

使用 Windows、.NET 10 SDK 和 Windows 11 SDK。主项目位于 [FufuLauncher/FufuLauncher.csproj](FufuLauncher/FufuLauncher.csproj)，程序集使用 NanaLauncher，保留上游命名空间以兼容 WinUI。

~~~powershell
./Publish-Nana.ps1 -Repository Nya-Nya-Hoshino/NanaLauncher
./NanaBetaTests.ps1 -Package ./artifacts/v0.1.0.3/NanaLauncher-win-x64
~~~

问题反馈请附系统版本、启动器版本、复现步骤和已脱敏的错误内容。[提交反馈](https://github.com/Nya-Nya-Hoshino/NanaLauncher/issues)

来自 FufuLauncher 社区源码的独立分支，非米哈游官方产品。原作者署名及 MIT 许可见 [LICENSE](LICENSE)，第三方许可见 [Licenses](FufuLauncher/Licenses)。
