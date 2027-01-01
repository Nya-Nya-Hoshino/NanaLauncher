# 纳纳启动器社区分支 · 维护与发布

Beta 5 主项目位于 NanaLauncher/NanaLauncher.csproj，C# 根命名空间、WinUI 类型和资源路径统一使用 NanaLauncher。程序集、进程名、单实例标识、本地目录、启动项采用 NanaLauncher。原启动器独立安装，手动迁移前不读取它的配置或 DLL；迁移时只复制插件、预设和可选的注入器，不复制账号配置。

## 在 Windows x64 构建

使用 .NET 10 SDK、Windows SDK 26100、MSBuild 和 WinUI 构建工具。主项目面向 .NET 8，应用和 Windows App SDK 随包分发。工作目录为本文件所在目录，在 PowerShell 7 执行。

~~~powershell
./Publish-Nana.ps1
~~~

默认发布仓库为 Nya-Nya-Hoshino/NanaLauncher。维护自己的分支时请传入 -Repository owner/repo 覆盖默认值。切勿在该参数或 github-repo.txt 中写入密钥。脚本只创建本地文件。若有 NuGet 缓存文件夹，可传入 -LocalFeed 路径。

~~~powershell
./NanaBetaTests.ps1 -Package ./artifacts/v0.1.0.5/NanaLauncher-win-x64
~~~

测试运行发布包中的托管代码，通过内存 HTTP 处理器读取模拟 GitHub 资源，覆盖仓库输入、版本检测、插件目录与哈希验证，以及 Fufu 插件迁移和注入计划。测试目录应与正在运行的正式目录分开。

插件迁移/注入计划另有独立 x64 测试工程：

~~~powershell
dotnet test NanaLauncher.PluginTests/NanaLauncher.PluginTests.csproj -c Release -p:Platform=x64 -p:RuntimeIdentifier=win-x64
~~~

若测试工程使用只装了 .NET 10 运行时的本地 SDK，工程已声明 RollForward=Major。测试不启动游戏，只验证目录迁移、PE 校验、版本规则与多 DLL 注入计划。

## 发布约定

在 Version.props 中调整四段版本号。上传到同一个公开 GitHub Release，客户端读取 releases/latest/download/ 下的同名附件。最新通道使用 GitHub 认定的 Latest release。只勾选 Pre-release 的发布不会成为该通道的 latest。公布 Beta 时可以使用专门的测试仓库，并标记为 Latest。

| 发布附件 | 用途 |
| --- | --- |
| NanaLauncher-版本-win-x64.zip 和对应 .sha256 | 便携包和离线核验值。由用户在浏览器下载替换。 |
| Update.json | 从项目生成，Version 为四段版本号。 |
| Update.html | 版本说明，支持 h1、h2 和 p 标签。 |
| plugins.json | 公开插件目录。没有可发布条目时使用空数组。 |
| announcement.json | 可选。Info 为本仓库 Release 下的公告 HTML 地址，留空无公告。 |
| CutsceneNames.json | 可选。没有本地缓存时，过场动画名称更新使用该目录。 |

Beta 5 起，便携包内置 7.3 主插件 `Plugins/NanaPlugin/NanaLauncher.UnlockerIsland.dll` 和带 `File`/`GameVersion` 的配置。主插件哈希与证据记录在 `Assets/Plugins/hooks-7.3.0.json`。发布脚本同时上传 `NanaPlugin.zip` 与 `.sha256`，供应用内主插件下载/更新使用；只有实际完成兼容性验证的包才适合发布，校验文件第一列是 64 位十六进制摘要。

Beta 版本检测只从配置的仓库读取版本号，更新按钮打开 GitHub Releases。独立旧版升级器未参加打包。LICENSE 和 BetaSource.json 保留上游项目出处。分支的使用说明见 BETA.md。

## 发布一个公开扩展

将 plugins.json 和扩展包同时放入 GitHub Release 附件。插件文件推荐使用固定版本标签路径，目录里每个 ID 应唯一。读取清单时校验发布仓库与资源路径，下载时按 file_hash 检查 SHA-256，散列不匹配会删除本次下载的损坏文件。下载校验值与清单来自同一个仓库，仓库维护者负责审核每个文件。

~~~json
{
  "plugins": [
    {
      "id": "sample",
      "name": "示例扩展",
      "developer": "维护者",
      "category": "工具",
      "description": "示例数据，请在发布前替换。",
      "version": "1.0.0",
      "game_versions": "7.3.*",
      "download_url": "https://github.com/owner/repo/releases/download/v1.0.0/sample.zip",
      "file_hash": "填写发布文件的 64 位 SHA-256 十六进制值"
    }
  ]
}
~~~

`game_versions` 可省略；填写时使用 `PluginGameVersionRequirement` 规则，例如 `7.3.*`、`>=7.3 & <7.5` 或 `*`。商城安装前会读取当前游戏版本并拒绝明显不兼容的包，除非用户已在设置中启用忽略版本限制。规则格式错误会使整个插件目录校验失败。

直接运行 Get-FileHash .\sample.zip -Algorithm SHA256 获得摘要。若插件有安装脚本，lua_install_url 和 lua_hash 也需满足相同约束。私有插件、服务端下载令牌和远程卸载脚本不适用于本版本。

## Fufu 插件迁移

`FufuMigrationService` 从指定 FufuLauncher 根目录读取 `Plugins`，而不是从游戏目录读取。每个直接子目录只接受一个可确定的主 DLL：优先使用 `config.ini` 的 `General/File`，否则仅在只有一个 DLL 时自动选择；多个 DLL 且没有声明时标记为歧义并跳过。

迁移流程：

1. 扫描源插件、DLL 的 x64 PE 头、配置节和 `General/Version`。UPX 等压缩壳会隐藏版本标记，因此找不到标记时把插件绑定到迁移时的游戏次版本（例如 `7.3.*`）。FPS 通用插件使用 `*`。
2. 为暂存副本写入 `General/File` 和 `General/GameVersion`。原有配置值保留，未知键不会影响插件读取。
3. 同名目标目录先复制到数据目录的 `FufuMigration/backups/<时间>`，再整体替换；失败项不会阻止其他插件。日志、临时文件和无效的 `offset.json` 不复制。
4. 预设镜像到 Nana 的 `PluginPresets`，可选的 Fufu `Launcher.dll` 先验证 x64 与导出标记再复制。目标被占用时保留 `Launcher.dll.nana-pending` 并提示重启。
5. 写入 `FufuMigration/reports/<时间>.json`，记录源/目标、DLL 哈希、迁移项、跳过项和错误。

命令行入口便于离线验证和自动化：

~~~powershell
NanaLauncher.exe --fufu-migrate E:\Game\Fufu\FufuLauncher .\stage .\state 7.3.0 .\result.txt
~~~

## 注入与钩子维护

插件注入计划由 `PluginInjectionPlanService.Build` 生成，只选择当前启用、PE 为 x64、且版本规则允许的插件 DLL。目录内有多个 DLL 又缺少 `General/File` 时不会猜测，直接跳过并写入警告。名称冲突或损坏的 DLL 会让计划失败，启动器在创建进程前中止。

`PluginInjectionRuntime` 是内置受管注入器：创建挂起进程，逐个分配远端字符串，用 `LoadLibraryW` 的远端线程加载 DLL，检查 Toolhelp 模块列表后恢复主线程；任何一步失败都终止尚未恢复的进程。若存在迁移来的原生 `Launcher.dll`，优先走已经验证的 Fufu 注入路径。两条路径都只注入处于启用状态的插件。

`Assets/Plugins/hooks-7.3.0.json` 是 7.3 的钩子能力表，记录游戏/注入器哈希、主插件与 FPS 构建、插件自身版本检查字符串、每组配置节、钩子拥有者、地址解析策略和证据。地址由插件运行时 AOB 扫描，启动器不保存硬编码 RVA。游戏更新时：

1. 先让版本规则禁用旧的 7.3 主插件；
2. 用 `tools/plugin_maintenance.py --manifest NanaLauncher/Assets/Plugins/hooks-7.3.0.json --out report.json --upx <upx.exe>` 对照新版本、哈希、配置节和版本标记；
3. 确认新插件构建后再更新清单、迁移导入并重新测试；
4. 只有实际验证过的游戏版本才能写进插件的 `GameVersion` 与清单，不能仅凭版本号相似放行。

## 内核组件核对

启动器上游 CI 单独检出原生插件解决方案、两个配套项目与采集组件。存档树显示前述三个 C++ 工程文件，缺少编译、依赖还原和版本一致性的实测证据。Beta 5 内置的是已在本机 FufuLauncher 中运行过的 7.3 主插件二进制（哈希见钩子清单），不是由本仓库重新编译的产物；它的配置已补齐 `File` 与 `GameVersion = 7.3.*`。上游 C++ 源码或构建链的核对缺口不影响这次随包分发，后续更新仍需要重新验证。

## 验收边界

未配置仓库时 GitHub 版本和目录读取应直接返回，不应阻塞首启。米游社登录、角色、便笺、签到、社区页面和第三方胡桃云沿用原直连客户端。涉及实际账号、游戏进程或在线发布的验收要独立进行。当前自动化覆盖迁移、计划、哈希、目录规则和发布包内置主插件核验；受管注入器及迁移来的原生注入器均已用独立 x64 测试进程验证能加载 FPS 插件，完整游戏内钩子表现仍应在真实 7.3 客户端上由用户本地验证。
