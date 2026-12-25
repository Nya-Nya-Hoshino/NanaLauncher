# 纳纳启动器 Beta 1

Windows x64 · 0.1.0.1 · 基于 FufuLauncher 的社区分支

## 第一次测试

1. 将整个压缩包解压到独立、可写的文件夹。启动 NanaLauncher.exe。请保留同目录下的 DLL、Assets、Strings、Plugins 等文件。
2. 新配置位于 %LOCALAPPDATA%\NanaLauncher。首次打开后按向导选择独立数据目录，保留现有芙芙的数据和安装目录。
3. 在设置中手动选取原神游戏路径。先测试普通启动、游戏公告、米游社账号和插件商城。账号操作和签到会直连对应服务，登录验证请在客户端内完成。
4. Beta 1 未附带核心插件 DLL。Plugins\FuFuPlugin\config.ini 是源码附带的配置模板。旧版二进制与此快照的配置版本有差异，尚未完成游戏兼容性验证。

## 更新

此公开发行包已预填 **Nya-Nya-Hoshino/NanaLauncher**。在「设置中心 → 版本更新」可以核对或修改来源。

在设置中心的版本更新页填写可信公开仓库的 owner/repo，保存后重启。也可以把这行内容写入应用目录的 github-repo.txt。留空可使用本地启动和直连功能。不要把令牌、密码或登录 Cookie 写进配置。

配置后从 GitHub 的最新公开 Release 读取版本和插件目录。点击 GitHub Releases 打开浏览器，下载新版 ZIP，解压到新目录，保留自己的 github-repo.txt。插件目录支持公开条目和 SHA-256 校验。账号云同步、私有商城和开发者申请服务已停用。

## 测试反馈

请记录纳纳版本、Windows 版本、触发步骤和报错内容。账号信息、Cookie 和本地个人数据请保留在自己的设备。启动异常可以查看 %LOCALAPPDATA%\NanaLauncher\CrashLog.txt。

本分支独立维护，非米哈游官方产品。原作者与许可见 LICENSE 和 Licenses 目录。
