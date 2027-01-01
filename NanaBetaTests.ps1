# PowerShell 7. Tests the published service with an in-memory GitHub Releases transport.
param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference = 'Stop'
$folder = (Resolve-Path $Package).Path
$lib = [Reflection.Assembly]::LoadFrom((Join-Path $folder 'NanaLauncher.dll'))
$release = $lib.GetType('FufuLauncher.Constants.NanaRelease', $true)
$store = $lib.GetType('FufuLauncher.Services.PluginStoreService', $true)
$endpoints = $lib.GetType('FufuLauncher.Constants.ApiEndpoints', $true)
Add-Type -TypeDefinition @"
using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
public sealed class TestSource : HttpMessageHandler
{
    public string Catalog;
    public string Manifest;
    public string Last;
    public int Calls;
    public byte[] Payload = new byte[] { 18, 21, 23, 5 };
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        Last = message.RequestUri.AbsoluteUri;
        Calls++;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
            Content = Last.EndsWith("Update.json") ? (HttpContent)new StringContent(Manifest) : Last.EndsWith("plugins.json") ? (HttpContent)new StringContent(Catalog) : new ByteArrayContent(Payload)
        });
    }
}
"@
function Assert-Case($Check, $Note) {
    if (!$Check) {throw "FAIL $Note"}
    "PASS $Note"
}
function Assert-Throws($Block, $Note) {
    $errorSeen = $false
    try { & $Block | Out-Null } catch { $errorSeen = $true }
    Assert-Case $errorSeen $Note
}
$hookManifest = Get-Content -Raw (Join-Path $folder 'Assets/Plugins/hooks-7.3.0.json') | ConvertFrom-Json
$bundledPlugin = Join-Path $folder 'Plugins/NanaPlugin/NanaLauncher.UnlockerIsland.dll'
$bundledConfig = Join-Path $folder 'Plugins/NanaPlugin/config.ini'
Assert-Case ([IO.File]::Exists($bundledPlugin) -and
    ((Get-FileHash -Algorithm SHA256 -LiteralPath $bundledPlugin).Hash -eq $hookManifest.sources.mainPlugin.sha256.ToUpperInvariant())) 'bundled 7.3 main plugin matches manifest'
$bundledText = Get-Content -Raw -LiteralPath $bundledConfig
Assert-Case ($bundledText -match '(?m)^\s*File\s*=\s*NanaLauncher\.UnlockerIsland\.dll\s*$' -and
    $bundledText -match '(?m)^\s*GameVersion\s*=\s*7\.3\.\*\s*$') 'bundled main plugin has injection metadata'
$handler = [TestSource]::new()
$ctor = $store.GetConstructors([Reflection.BindingFlags]'Instance,NonPublic') | Where-Object {$_.GetParameters().Length -eq 1 -and $_.GetParameters()[0].ParameterType -eq [System.Net.Http.HttpMessageHandler]}
$svc = $ctor.Invoke(@($handler))
$repo = $release.GetProperty('Repository')
# Only the test process receives this fixture. No write to the user's configuration.
$mirror = $release.GetProperty('Mirror')
$mirror.SetValue($null,'')
$repo.SetValue($null,'')
function Catalog { $svc.GetPluginListAsync($null,$null,'popular',1,20).GetAwaiter().GetResult() }
Assert-Case ((Catalog).Total -eq 0 -and $handler.Calls -eq 0) 'unset repository makes no request'
foreach ($bad in @('','https://github.com/a/b','a/../b','a/..','a/b.git','a/b?token=foo','a/b#x','a/b/c')) {
    Assert-Case (!$release::ValidRepository($bad)) "reject '$bad'"
}
Assert-Case ($release::ValidRepository('Beta-Team/NanaLauncher')) 'public repository name'
$repo.SetValue($null,'Beta-Team/NanaLauncher')
$url='https://github.com/Beta-Team/NanaLauncher/releases/latest/download/'
Assert-Case ($endpoints::UpdateJsonUrl -ceq ($url+'Update.json')) 'update manifest'
Assert-Case ($endpoints::PluginProxyUrl -ceq ($url+'NanaPlugin.zip')) 'main plugin asset'
$sha=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($handler.Payload))
$item=@{id='demo';name='Smoke';category='test';developer='Beta';version='1.0';download_url=($url+'demo.zip');file_hash=$sha}
$handler.Catalog=@{plugins=@($item)} | ConvertTo-Json -Depth 7
$catalog=Catalog
Assert-Case ($catalog.Total -eq 1 -and $catalog.Plugins[0].Id -eq 'demo' -and $handler.Last -ceq ($url+'plugins.json')) 'catalog deserialization'
Assert-Case ($svc.GetPluginListAsync('test','Smoke','popular',1,10).GetAwaiter().GetResult().Total -eq 1) 'search by category and keyword'
Assert-Case ($svc.GetPluginListAsync('other',$null,'popular',1,10).GetAwaiter().GetResult().Total -eq 0) 'category mismatch'
$tagged=$item.Clone(); $tagged.game_versions='7.3.*'
$handler.Catalog=@{plugins=@($tagged)} | ConvertTo-Json -Depth 7
Assert-Case ((Catalog).Plugins[0].GameVersionRule -ceq '7.3.*') 'catalog reads game version rule'
$invalid=$item.Clone(); $invalid.game_versions='not a version rule'
$handler.Catalog=@{plugins=@($invalid)} | ConvertTo-Json -Depth 7
Assert-Throws {Catalog} 'reject malformed game version rule'
$handler.Catalog=@{plugins=@($item,$item)} | ConvertTo-Json -Depth 6
Assert-Throws {Catalog} 'duplicate IDs'
$handler.Catalog='{}'
Assert-Throws {Catalog} 'missing plugin array'
foreach ($u in @('http://github.com/Beta-Team/NanaLauncher/releases/latest/download/demo.zip','https://github.com/Another/NanaLauncher/releases/latest/download/demo.zip','https://github.com.example.com/Beta-Team/NanaLauncher/releases/latest/download/demo.zip',($url+'demo.zip?url=test'))) {
    Assert-Case (!$release::IsAsset($u)) 'reject unrelated asset'
}
Assert-Throws {$release::RequirePlugin($item.download_url,'bad')} 'invalid hash syntax'
$file=[IO.Path]::GetTempFileName()
try {
    $svc.DownloadFileAsync($item.download_url,$file,$null,$sha,$null,$null,[Threading.CancellationToken]::None).GetAwaiter().GetResult() | Out-Null
    Assert-Case ((Get-FileHash -LiteralPath $file).Hash -eq $sha) 'public plugin payload SHA-256'
    Assert-Throws {$svc.DownloadFileAsync($item.download_url,$file,$null,('0'*64),$null,$null,[Threading.CancellationToken]::None).GetAwaiter().GetResult()} 'wrong digest rejected'
    Assert-Case (!(Test-Path -LiteralPath $file)) 'corrupt download removed'
} finally {
    if (Test-Path -LiteralPath $file) {Remove-Item -LiteralPath $file}
}

# Exercise the actual Update.json reader without contacting an external account.
$detect = [Activator]::CreateInstance($lib.GetType('FufuLauncher.Services.DevBuildDetectionService',$true))
$updater = $lib.GetType('FufuLauncher.Services.UpdateService',$true)
$updates = $updater.GetConstructors()[0].Invoke(@($null,$detect))
$field = $updater.GetField('_httpClient',[Reflection.BindingFlags]'Instance,NonPublic')
$field.SetValue($updates,[System.Net.Http.HttpClient]::new($handler))
function Probe { $updates.ProbeUpdateAsync([Threading.CancellationToken]::None).GetAwaiter().GetResult() }
$handler.Manifest='{"Version":"99.0.0.0","updateInfoUrl":"https://example.org/untrusted.html"}'
$check=Probe
Assert-Case ($check.Succeeded -and $check.HasUpdate -and $check.UpdateInfoUrl -ceq ($url+'Update.html') -and $handler.Last -ceq ($url+'Update.json')) 'new version and pinned changelog'
$handler.Manifest='{"Version":"0.0.0.1"}'
$check=Probe
Assert-Case ($check.Succeeded -and !$check.HasUpdate) 'older version'
$handler.Manifest='{"Version":"bad"}'
Assert-Case (!(Probe).Succeeded) 'malformed update rejected'
$repo.SetValue($null,'')
$before=$handler.Calls
$null=Probe
Assert-Case ($handler.Calls -eq $before) 'unconfigured updates make no network requests'

# The mirror can only wrap canonical public release assets.
$repo.SetValue($null,'Beta-Team/NanaLauncher')
$testMirror='https://mirror.example.org/prefix'
Assert-Case ($release::ValidMirror($testMirror)) 'HTTPS mirror prefix'
foreach ($invalid in @('http://mirror.example.org','https://user:password@example.org','https://mirror.example.org/?key=value','https://localhost','https://127.0.0.1','https://mirror.example.org/#x','https://mirror.example.org/../x','https://mirror.example.org/https://github.com')) {
    Assert-Case (!$release::ValidMirror($invalid)) 'invalid or credential-bearing prefix rejected'
}
Assert-Case ($release::Route($url+'Update.json') -ceq ($url+'Update.json')) 'direct route by default'
$mirror.SetValue($null,$testMirror)
Assert-Case ($release::Route($url+'Update.json') -ceq ($testMirror+'/'+$url+'Update.json')) 'prefix only wraps a public asset'
foreach ($outside in @('https://www.miyoushe.com','https://github.com/other/other/releases/latest/download/z.zip','https://github.com/other/other/issues',($url+'z.zip?token=demo'))) {
    Assert-Case ($release::Route($outside) -ceq $outside) 'other hosts, repositories, pages and queries stay direct'
}
$handler.Manifest='{"Version":"99.0.0.0"}'
$check=Probe
Assert-Case ($check.Succeeded -and $handler.Last -ceq ($testMirror+'/'+$url+'Update.json')) 'mirrored version request'
$handler.Catalog='{"plugins":[]}'
$null=Catalog
Assert-Case ($handler.Last -ceq ($url+'plugins.json')) 'plugin hash manifest is always direct'
$mirror.SetValue($null,'')
$repo.SetValue($null,'')

Assert-Case ($release::PackageUrl('Beta-Team/NanaLauncher','','0.1.0.2') -ceq 'https://github.com/Beta-Team/NanaLauncher/releases/download/v0.1.0.2/NanaLauncher-0.1.0.2-win-x64.zip') 'direct ZIP is pinned to the numeric version'
Assert-Case ($release::PackageUrl('Beta-Team/NanaLauncher',$testMirror,'0.1.0.2') -ceq ($testMirror+'/'+$release::PackageUrl('Beta-Team/NanaLauncher','','0.1.0.2'))) 'mirrored ZIP uses the selected route'
Assert-Case ($release::PackageUrl('Beta-Team/NanaLauncher',$testMirror,'2.1') -ceq '') 'invalid version cannot produce a download link'
Assert-Case ($release::PackageUrl('Beta-Team/NanaLauncher',$testMirror,'0.1.0.2/../../file') -ceq '') 'reject malformed ZIP paths'

$guard = $lib.GetType('FufuLauncher.Services.HashValidationService', $true)
$testDir = [IO.Directory]::CreateTempSubdirectory('nana-guard-')
try {
    $root = $testDir.FullName
    $null = [IO.Directory]::CreateDirectory("$root/Assets/Launcher")
    $hashFile = "$root/Assets/Launcher/hash.txt"
    $exe = "$root/CaptureApp.exe"
    [IO.File]::WriteAllBytes($hashFile,[byte[]](239,187,191))
    Assert-Case (!$guard::CaptureErrorAsync($root).GetAwaiter().GetResult()) 'absent optional helper with BOM-only placeholder'
    Set-Content $exe 'sample'
    Assert-Case ($guard::CaptureErrorAsync($root).GetAwaiter().GetResult() -like '*SHA-512*') 'block unexpected helper with empty manifest'
    Set-Content $hashFile @('header',('z'*128))
    Assert-Case ($guard::CaptureErrorAsync($root).GetAwaiter().GetResult() -like '*SHA-512*') 'block malformed checksum'
    Set-Content $hashFile @('header',(Get-FileHash $exe -Algorithm SHA512).Hash)
    Assert-Case (!$guard::CaptureErrorAsync($root).GetAwaiter().GetResult()) 'valid helper hash'
    Add-Content $exe 'changed'
    Assert-Case ($guard::CaptureErrorAsync($root).GetAwaiter().GetResult() -like '*校验不通过*') 'block changed helper'
    Remove-Item -LiteralPath $exe
    Assert-Case ($guard::CaptureErrorAsync($root).GetAwaiter().GetResult() -like '*缺失*') 'detect missing expected helper'
} finally {
    if ($testDir.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and $testDir.Name.StartsWith('nana-guard-')) {
        Remove-Item -LiteralPath $testDir.FullName -Recurse -Force
    }
}

function New-TestPe {
    param([switch]$Dll)
    $bytes = [byte[]]::new(1024)
    $bytes[0] = 0x4d
    $bytes[1] = 0x5a
    [BitConverter]::GetBytes([int]0x80).CopyTo($bytes, 0x3c)
    $bytes[0x80] = 0x50
    $bytes[0x81] = 0x45
    [BitConverter]::GetBytes([uint16]0x8664).CopyTo($bytes, 0x84)
    [BitConverter]::GetBytes([uint16]0xf0).CopyTo($bytes, 0x94)
    $characteristics = if ($Dll) { [uint16]0x2022 } else { [uint16]0x0022 }
    [BitConverter]::GetBytes($characteristics).CopyTo($bytes, 0x96)
    [BitConverter]::GetBytes([uint16]0x20b).CopyTo($bytes, 0x98)
    [BitConverter]::GetBytes([int]0x1000).CopyTo($bytes, 0xd0)
    return ,$bytes
}

$migration = $lib.GetType('FufuLauncher.Services.FufuMigrationService', $true)
$planner = $lib.GetType('FufuLauncher.Services.PluginInjectionPlanService', $true)
$fixture = [IO.Directory]::CreateTempSubdirectory('nana-fufu-migration-')
try {
    $ext = Join-Path $fixture.FullName 'old'
    $extPlugins = Join-Path $ext 'Plugins'
    $target = Join-Path $fixture.FullName 'new'
    $state = Join-Path $fixture.FullName 'state'
    $presets = Join-Path $target 'Data/PluginPresets'
    $null = [IO.Directory]::CreateDirectory("$extPlugins/Sample")
    $null = [IO.Directory]::CreateDirectory("$extPlugins/Old")
    $null = [IO.Directory]::CreateDirectory("$extPlugins/Presets")
    $null = [IO.Directory]::CreateDirectory($target)
    Set-Content "$extPlugins/Sample/config.ini" @('[General]','Name = Example','Description = Demo')
    Set-Content "$extPlugins/Old/config.ini" @('[General]','Name = Old','GameVersion = 7.2.*')
    Set-Content "$extPlugins/Sample/heartbeat.log" 'runtime noise'
    Set-Content "$extPlugins/Presets/sample.json" '{"Id":"sample","ConfigData":{}}'
    Set-Content "$extPlugins/offset.json" '<html>not json</html>'
    [IO.File]::WriteAllBytes("$extPlugins/Sample/sample.dll", (New-TestPe -Dll))
    [IO.File]::WriteAllBytes("$extPlugins/Old/old.dll", (New-TestPe -Dll))
    $loader = New-TestPe -Dll
    [Text.Encoding]::ASCII.GetBytes('LaunchGameAndInject_GetDefaultDllPath_ValidateGamePath').CopyTo($loader, 0x200)
    [IO.File]::WriteAllBytes("$ext/Launcher.dll", $loader)

    $inspection = $migration::InspectCore($ext, $target, $presets, '7.3.0')
    $sample = $inspection.Items | Where-Object FolderName -eq 'Sample'
    $old = $inspection.Items | Where-Object FolderName -eq 'Old'
    Assert-Case ($inspection.Items.Count -eq 2) 'lists only plugin payload candidates'
    Assert-Case ($sample.Action.ToString() -eq 'Install' -and $sample.GameVersionRule -eq '7.3.*') 'assigns migrated payload to running game version'
    Assert-Case ($old.Action.ToString() -eq 'SkipIncompatible') 'blocks declared incompatible plugin'
    Assert-Case ($inspection.LoaderAction.ToString() -eq 'Install') 'detects Fufu native injector'
    Assert-Case ($inspection.PresetFileCount -eq 1 -and !$inspection.OffsetJsonValid) 'detects presets and rejects invalid offset JSON'
    Assert-Throws { $migration::InspectCore('relative', $target, $presets, '7.3.0') } 'reject relative Fufu path'

    $plan = $planner::Build("$target/Plugins", '7.3.0', $false)
    $result = $migration::MigrateCore($inspection, $state, $true, $true)
    Assert-Case ($result.Success -and $result.MigratedItems.Count -eq 1) 'migrates compatible plugin only'
    Assert-Case ($result.LoaderCopied -and $result.PresetFilesCopied -eq 1) 'migrates loader and presets'
    Assert-Case (Test-Path "$target/Plugins/Sample/sample.dll") 'copies injectable DLL'
    Assert-Case (!(Test-Path "$target/Plugins/Sample/heartbeat.log")) 'skips plugin log noise'
    Assert-Case (!(Test-Path "$target/Plugins/offset.json")) 'does not copy invalid offset file'
    $cfg = Get-Content -Raw "$target/Plugins/Sample/config.ini"
    Assert-Case ($cfg -match 'File\s*=\s*sample\.dll' -and $cfg -match 'GameVersion\s*=\s*7\.3\.\*') 'writes Nana injection metadata into config'
    Assert-Case (Test-Path "$target/Launcher.dll") 'installs optional native loader'
    Assert-Case ([IO.File]::Exists($result.ReportPath) -and [IO.Directory]::Exists($result.BackupDirectory)) 'writes migration report and backup'
    Assert-Case (Test-Path "$presets/sample.json") 'restores Fufu presets'

    $again = $migration::InspectCore($ext, $target, $presets, '7.3.0')
    Assert-Case (($again.Items | Where-Object FolderName -eq 'Sample').Action.ToString() -eq 'SkipSame') 'migration is idempotent'
    $plan = $planner::Build("$target/Plugins", '7.3.0', $false)
    Assert-Case ($plan.IsValid -and $plan.Entries.Count -eq 1 -and $plan.Entries[0].PluginId -eq 'Sample') 'plans active migrated DLLs'
    $blockedPlan = $planner::Build("$target/Plugins", '7.4.0', $false)
    Assert-Case ($blockedPlan.Entries.Count -eq 0 -and $blockedPlan.Warnings.Count -ge 1) 'version update disables unverified plugin'
    $overridePlan = $planner::Build("$target/Plugins", '7.4.0', $true)
    Assert-Case ($overridePlan.Entries.Count -eq 1) 'explicit version override still plans plugin'
} finally {
    if ($fixture.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and $fixture.Name.StartsWith('nana-fufu-migration-')) {
        Remove-Item -LiteralPath $fixture.FullName -Recurse -Force
    }
}
