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
Assert-Case ($endpoints::PluginProxyUrl -ceq ($url+'FuFuPlugin.zip')) 'main plugin asset'
$sha=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($handler.Payload))
$item=@{id='demo';name='Smoke';category='test';developer='Beta';version='1.0';download_url=($url+'demo.zip');file_hash=$sha}
$handler.Catalog=@{plugins=@($item)} | ConvertTo-Json -Depth 7
$catalog=Catalog
Assert-Case ($catalog.Total -eq 1 -and $catalog.Plugins[0].Id -eq 'demo' -and $handler.Last -ceq ($url+'plugins.json')) 'catalog deserialization'
Assert-Case ($svc.GetPluginListAsync('test','Smoke','popular',1,10).GetAwaiter().GetResult().Total -eq 1) 'search by category and keyword'
Assert-Case ($svc.GetPluginListAsync('other',$null,'popular',1,10).GetAwaiter().GetResult().Total -eq 0) 'category mismatch'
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
