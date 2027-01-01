#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Repository = 'Nya-Nya-Hoshino/NanaLauncher',
    [string]$OutputFolder = (Join-Path $PSScriptRoot 'artifacts'),
    [string]$LocalFeed
)
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'NanaLauncher'
$version = ([xml](Get-Content "$PSScriptRoot/Version.props" -Raw)).Project.PropertyGroup.LauncherVersion
if ($Repository -and $Repository -notmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}$') {
    throw 'Expected an owner/repo. Public releases need no credential.'
}
$assets = Join-Path $OutputFolder "v$version"
$dist = Join-Path $assets 'NanaLauncher-win-x64'
if (Test-Path -LiteralPath $dist) {throw "Choose an empty output directory for $dist"}
$argsList = @('publish','NanaLauncher.csproj','-c','Release','-r','win-x64','-p:Platform=x64',
    '-p:RuntimeIdentifiers=win-x64','-p:PublishReadyToRun=false','-p:PublishSingleFile=false',
    '-p:SelfContained=true','-o',$dist)
if($LocalFeed){ $argsList += "-p:RestoreSources=$((Resolve-Path $LocalFeed).Path)" }
Push-Location $source
try {
    & dotnet @argsList
    if($LASTEXITCODE -ne 0){throw "dotnet publish failed ($LASTEXITCODE)"}
} finally {Pop-Location}
foreach($file in @('NanaLauncher.exe','NanaLauncher.pri','Assets/WindowIcon.ico','Strings/zh-CN/Resources.resw','LICENSE','Update.json','Assets/Plugins/hooks-7.3.0.json','Plugins/NanaPlugin/NanaLauncher.UnlockerIsland.dll','Plugins/NanaPlugin/config.ini')){
    if(!(Test-Path (Join-Path $dist $file) -PathType Leaf)){throw "Missing $file"}
}
$mainPluginConfig = Get-Content -LiteralPath (Join-Path $dist 'Plugins/NanaPlugin/config.ini') -Raw
if($mainPluginConfig -notmatch '(?m)^\s*File\s*=\s*NanaLauncher\.UnlockerIsland\.dll\s*$' -or
   $mainPluginConfig -notmatch '(?m)^\s*GameVersion\s*=\s*7\.3\.\*\s*$'){
    throw 'Bundled main plugin config is missing File or GameVersion metadata.'
}
if($Repository){Set-Content -Encoding utf8NoBOM "$dist/github-repo.txt" -Value $Repository}
Copy-Item "$PSScriptRoot/BETA.md" -Destination $dist
Copy-Item -LiteralPath "$source/Licenses" -Destination $dist -Recurse -Force
Copy-Item "$dist/Update.json" -Destination $assets
Copy-Item "$PSScriptRoot/ReleaseFiles/*" -Destination $assets
Copy-Item "$source/Plugins/NanaPlugin/config.ini" -Destination "$assets/config.ini"
(Get-Content "$assets/config.ini" -Raw).Replace('@LauncherVersion@', $version).TrimEnd() | Set-Content "$assets/config.ini" -Encoding utf8NoBOM
$pluginArchive = Join-Path $assets 'NanaPlugin.zip'
$pluginSource = Join-Path $source 'Plugins/NanaPlugin'
if (!(Test-Path $pluginArchive)) {
    [IO.Compression.ZipFile]::CreateFromDirectory($pluginSource, $pluginArchive,
        [IO.Compression.CompressionLevel]::Optimal, $true)
}
(Get-FileHash -Algorithm SHA256 $pluginArchive).Hash.ToLowerInvariant() + '  ' + (Split-Path $pluginArchive -Leaf) |
    Set-Content -Encoding ascii "$pluginArchive.sha256"
$archive = Join-Path $assets "NanaLauncher-$version-win-x64.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($dist,$archive,[IO.Compression.CompressionLevel]::Optimal,$true)
(Get-FileHash -Algorithm SHA256 $archive).Hash.ToLowerInvariant() + '  ' + (Split-Path $archive -Leaf) |
    Set-Content -Encoding ascii "$archive.sha256"
"Local release files ready at $assets"
