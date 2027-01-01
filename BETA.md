# 纳纳启动器 Beta 3

Windows x64 · 0.1.0.3 · 基于 FufuLauncher 的社区分支

## 第一次测试

1. 将整个压缩包解压到独立、可写的文件夹。启动 NanaLauncher.exe。请保留同目录下的 DLL、Assets、Strings、Plugins 等文件。
2. 新配置位于 %LOCALAPPDATA%\NanaLauncher。首次打开后按向导选择独立数据目录，保留现有芙芙的数据和安装目录。
3. 在设置中手动选取原神游戏路径。先测试普通启动、游戏公告、米游社账号和插件商城。账号操作和签到会直连对应服务，登录验证请在客户端内完成。
4. Beta 3 未附带核心插件 DLL。Plugins\FuFuPlugin\config.ini 是源码附带的配置模板。旧版二进制与此快照的配置版本有差异，尚未完成游戏兼容性验证。

## 纳西妲主题与本地功能

默认使用内置须弥森林壁纸。设置里的图源面板可以用猫猫图标切回内置壁纸。自定义图片、轮播和个人配色优先。
本地版暂不支持原站启动器账号、云存档、开发者认证和私有插件。可以使用本地导入导出，项目反馈前往 GitHub Issues。

## GitHub 连接

点击「复制下载链接」可取得所选线路对应的 Windows x64 ZIP 地址。请从 GitHub 发布页下载同名 .sha256 文件，解压前用 PowerShell 的 Get-FileHash 对照文件摘要。

在「设置中心 → 版本更新」选择 GitHub 直连或自定义 HTTPS 镜像。填写可信的前缀地址，点击「测试连接」读取 Update.json，确认版本和耗时后点击「保存设置」。配置仅保存在本机 github-repo.txt，首行为仓库，第二行为可选镜像前缀。留空仓库可关闭版本和插件请求。

镜像路径为前缀、斜杠和完整 GitHub 地址。镜像用于版本清单、公告清单与公开插件文件。插件目录、校验值和发布网页仍由 GitHub 提供。米游社与游戏服务独立直连。

## 更新

此公开发行包已预填 **Nya-Nya-Hoshino/NanaLauncher**。在「设置中心 → 版本更新」可以核对或修改来源。

在设置中心的版本更新页填写可信公开仓库的 owner/repo，保存后重启。也可以把这行内容写入应用目录的 github-repo.txt。留空可使用本地启动和直连功能。不要把令牌、密码或登录 Cookie 写进配置。

配置后从 GitHub 的最新公开 Release 读取版本和插件目录。点击 GitHub Releases 打开浏览器，下载新版 ZIP，解压到新目录，保留自己的 github-repo.txt。插件目录支持公开条目和 SHA-256 校验。账号云同步、私有商城和开发者申请服务已停用。

## 测试反馈

请记录纳纳版本、Windows 版本、触发步骤和报错内容。账号信息、Cookie 和本地个人数据请保留在自己的设备。启动异常可以查看 %LOCALAPPDATA%\NanaLauncher\CrashLog.txt。

本分支独立维护，非米哈游官方产品。原作者与许可见 LICENSE 和 Licenses 目录。
