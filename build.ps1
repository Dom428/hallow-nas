# Builds HallowNAS.exe with the C# compiler that ships with Windows (.NET Framework 4.8, C# 5) - nothing to install.
#   .\build.ps1          the app
#   .\build.ps1 -Tests   also tests\NasTests.exe and the stand-ins it uses: tests\fake\ssh.exe, scp.exe and ssh-keyscan.exe (one small
#                        program, tests\FakeSsh\FakeSsh.cs, that plays a made-up NAS in a temp folder and records every command it is
#                        given). The tests copy them into their own temp folder; the app in test mode starts nothing else. No real
#                        NAS, no real ssh, no network: health pages and GitHub are a stand-in HTTP server on 127.0.0.1.
param([switch]$Tests)
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$fw\WPF"
$src = Join-Path $PSScriptRoot 'src'
$out = Join-Path $PSScriptRoot 'HallowNAS.exe'
$refs = "$wpf\PresentationFramework.dll", "$wpf\PresentationCore.dll", "$wpf\WindowsBase.dll", "$wpf\UIAutomationProvider.dll", "$wpf\UIAutomationTypes.dll", "$fw\System.Xaml.dll",
    "$fw\System.Drawing.dll", "$fw\System.Runtime.Serialization.dll", "$fw\System.Core.dll", "$fw\Microsoft.CSharp.dll",
    "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll", "$fw\System.Web.Extensions.dll", "$fw\System.Windows.Forms.dll",
    "$fw\System.Security.dll"
# app.manifest: per-monitor DPI aware v2, runs as the user (asInvoker) - Hallow NAS never asks for admin
# 1.1: the Hallow NAS agent (agent\ - its server, lib, Dockerfile, docker-compose.yml, .env.example; not its tests or local data)
# goes inside the exe as resources "agent/<path>", so Phone access installs exactly this version on the NAS
$agentDir = Join-Path $PSScriptRoot 'agent'
$agentRes = @(Get-ChildItem $agentDir -Recurse -File -Force | Where-Object { $_.FullName.Substring($agentDir.Length + 1) -notmatch '^(test|data|config|node_modules)\\' } |
    ForEach-Object { "/resource:$($_.FullName),agent/$($_.FullName.Substring($agentDir.Length + 1).Replace('\', '/'))" })
$common = @('/nologo', '/optimize+', '/langversion:5', '/codepage:65001', "/win32icon:$src\hallow.ico", "/win32manifest:$src\app.manifest",
    "/resource:$src\Theme.xaml,HallowNAS.Theme.xaml", "/resource:$src\hallow.ico,HallowNAS.hallow.ico") + $agentRes + ($refs | ForEach-Object { "/reference:$_" })
$files = Get-ChildItem $src -Filter *.cs | ForEach-Object FullName
& "$fw\csc.exe" @($common + @('/target:winexe', "/out:$out", '/main:HallowNAS.Program') + $files)
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
"Built $out ($([math]::Round((Get-Item $out).Length / 1KB)) KB)"
if ($Tests) {
    $t = Join-Path $PSScriptRoot 'tests\NasTests.exe'
    $testFiles = @(Get-ChildItem (Join-Path $PSScriptRoot 'tests') -Filter *.cs | ForEach-Object FullName)
    & "$fw\csc.exe" @($common + @('/target:exe', "/out:$t", '/main:HallowNAS.Tests.Run') + $files + $testFiles)
    if ($LASTEXITCODE -ne 0) { throw "Test build failed" }
    "Built $t"
    $fake = Join-Path $PSScriptRoot 'tests\fake'
    New-Item -ItemType Directory -Force $fake | Out-Null
    foreach ($n in 'ssh', 'scp', 'ssh-keyscan') {
        & "$fw\csc.exe" /nologo /optimize+ /langversion:5 /codepage:65001 /target:exe "/out:$fake\$n.exe" "/reference:$fw\System.Core.dll" (Join-Path $PSScriptRoot 'tests\FakeSsh\FakeSsh.cs')
        if ($LASTEXITCODE -ne 0) { throw "Stand-in build failed" }
    }
    "Built the stand-ins in $fake"
}
