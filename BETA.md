# 纳纳启动器 Beta 5

Beta 5 发行包已内置 7.3 主插件 `FufuLauncher.UnlockerIsland.dll` 及其配置。其它插件（例如 FPS 悬浮窗）、预设和可选的 `Launcher.dll` 仍可通过插件管理顶部的「从 Fufu 迁移」从本机 FufuLauncher 导入。缺省位置是 `E:\Game\Fufu\FufuLauncher`，也可在对话框中指定。迁移只覆盖同名插件，替换前先备份；不会读取 Fufu 的账号、Cookie 或登录配置。

Windows x64 · 0.1.0.5 · 基于 FufuLauncher 的社区分支

## 第一次测试

1. 将整个压缩包解压到独立、可写的文件夹。启动 NanaLauncher.exe。请保留同目录下的 DLL、Assets、Strings、Plugins 等文件。
2. 新配置位于 %LOCALAPPDATA%\NanaLauncher。首次打开后按向导选择独立数据目录，保留现有芙芙的数据和安装目录。
3. 在设置中手动选取原神游戏路径。先测试普通启动、游戏公告、米游社账号和插件商城。账号操作和签到会直连对应服务，登录验证请在客户端内完成。
4. Beta 5 已内置 7.3 主插件，`Plugins\FuFuPlugin\config.ini` 带有 `File` 与 `GameVersion = 7.3.*`。其它插件（例如 FPS）可从本机 FufuLauncher 迁移；迁移器也会为它们补上版本元数据。
5. 到「设置中心 → 游戏设置」手动选取原神目录。启动前可检查插件卡片上的适用版本提示。游戏更新到新的大版本后，主插件会因 `GameVersion` 规则被禁用，等待维护者验证新的钩子构建。

## 迁移与注入

- 迁移源只接受本机路径。迁移器只处理 `Plugins` 下带 DLL 的子目录、预设和可选的 `Launcher.dll`，会跳过日志与无效的 `offset.json`。
- 迁移到同名目录前会先备份；主插件已随包提供，FPS 等其它插件可以从 Fufu 导入。缺失或无效的 DLL 不会进入注入计划。预设和 `active_state.json` 会复制到纳纳自己的数据目录，替换前同样备份。
- 注入默认使用随启动器提升权限运行的受管注入器：挂起目标进程，逐个 `LoadLibraryW`，核对远端模块列表后再恢复主线程。若用户主动迁移了经过结构校验的 Fufu `Launcher.dll`，则优先使用该原生注入器；缺失或校验不通过时自动回到受管注入器。
- 7.3 主插件的钩子依据记录在 `Assets/Plugins/hooks-7.3.0.json`。游戏更新后先运行 `tools/plugin_maintenance.py` 对照新版本、插件哈希和配置节，再决定是否更新插件及兼容规则。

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
