# 纳纳启动器社区分支 · 维护与发布

Beta 2 主项目位于 FufuLauncher/FufuLauncher.csproj，延续原工程的 C# 命名空间以兼容 WinUI 资源与现有服务。程序集、进程名、单实例标识、本地目录、启动项采用 NanaLauncher。原启动器独立安装，Beta 不使用它的配置或 DLL。

## 在 Windows x64 构建

使用 .NET 10 SDK、Windows SDK 26100、MSBuild 和 WinUI 构建工具。主项目面向 .NET 8，应用和 Windows App SDK 随包分发。工作目录为本文件所在目录，在 PowerShell 7 执行。

~~~powershell
./Publish-Nana.ps1
~~~

默认发布仓库为 Nya-Nya-Hoshino/NanaLauncher。维护自己的分支时请传入 -Repository owner/repo 覆盖默认值。切勿在该参数或 github-repo.txt 中写入密钥。脚本只创建本地文件。若有 NuGet 缓存文件夹，可传入 -LocalFeed 路径。

~~~powershell
./NanaBetaTests.ps1 -Package ./artifacts/v0.1.0.2/NanaLauncher-win-x64
~~~

测试运行发布包中的托管代码，通过内存 HTTP 处理器读取模拟 GitHub 资源，覆盖仓库输入、版本检测、插件目录与哈希验证。测试目录应与正在运行的正式目录分开。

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

主插件的可选发布附件是 FuFuPlugin.zip、FuFuPlugin.zip.sha256 和 config.ini。只有实际完成兼容性验证的包才适合发布。校验文件的第一列是 64 位十六进制摘要。首个测试包只提供配置模板，扩展目录默认为空。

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
      "download_url": "https://github.com/owner/repo/releases/download/v1.0.0/sample.zip",
      "file_hash": "填写发布文件的 64 位 SHA-256 十六进制值"
    }
  ]
}
~~~

直接运行 Get-FileHash .\sample.zip -Algorithm SHA256 获得摘要。若插件有安装脚本，lua_install_url 和 lua_hash 也需满足相同约束。私有插件、服务端下载令牌和远程卸载脚本不适用于本版本。

## 内核组件核对

启动器上游 CI 单独检出原生插件解决方案、两个配套项目与采集组件。存档树显示前述三个 C++ 工程文件，缺少编译、依赖还原和版本一致性的实测证据。此版本只带上游配置模板。原安装目录中 1.7.2.0 的 DLL 未复制到发行包，1.7.3 的配置模板不代表随包安装了匹配的 DLL。

## 验收边界

未配置仓库时 GitHub 版本和目录读取应直接返回，不应阻塞首启。米游社登录、角色、便笺、签到、社区页面和第三方胡桃云沿用原直连客户端。涉及实际账号、游戏进程或在线发布的验收要独立进行。
