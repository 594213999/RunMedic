#Requires -Version 5.1
<#
  RunMedic 构建脚本
  ---------------------------------------------------------------
  只需系统中存在 .NET Framework 4.x 与 C# 编译器（Roslyn）。
  编译产物：dist\RunMedic.exe（单文件，无外部依赖）

  用法：
    .\build.ps1              编译 Release
    .\build.ps1 -Run         编译后立即运行
    .\build.ps1 -Clean       清理产物
#>
[CmdletBinding()]
param(
    [switch]$Run,
    [switch]$Clean
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Definition
$Src  = Join-Path $Root 'src'
$Dist = Join-Path $Root 'dist'
$Obj  = Join-Path $Root 'build'

if ($Clean) {
    foreach ($d in @($Dist, $Obj)) {
        if (Test-Path $d) { Remove-Item $d -Recurse -Force }
    }
    Write-Host '已清理。' -ForegroundColor Green
    return
}

function Find-Csc {
    # 1) Visual Studio / Build Tools 里的 Roslyn（支持现代 C#）
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $paths = & $vswhere -prerelease -products * -requires Microsoft.Net.Component.4.TargetingPack `
                            -find 'MSBuild\**\Bin\Roslyn\csc.exe' 2>$null
        if ($paths) { return @($paths)[0] }
        $paths = & $vswhere -prerelease -products * -find 'MSBuild\**\Bin\Roslyn\csc.exe' 2>$null
        if ($paths) { return @($paths)[0] }
    }
    # 2) 固定位置的 Build Tools
    $candidates = @(
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe",
        "$env:ProgramFiles\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe",
        "$env:ProgramFiles\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe",
        "$env:ProgramFiles\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe",
        "$env:ProgramFiles\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe"
    )
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    # 3) 兜底：Framework 自带 csc（只支持 C# 5，本工程已避免使用新语法）
    $fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    if (Test-Path $fw) {
        Write-Warning '未找到 Roslyn，回退到 .NET Framework 自带 csc（C# 5）。'
        return $fw
    }
    throw '找不到 csc.exe。请安装 .NET Framework 4.x 或 Visual Studio Build Tools。'
}

$Csc = Find-Csc
Write-Host "编译器: $Csc" -ForegroundColor Cyan

$FwDir = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
New-Item -ItemType Directory -Path $Dist -Force | Out-Null
New-Item -ItemType Directory -Path $Obj  -Force | Out-Null

$sources = Get-ChildItem -Path $Src -Recurse -Filter *.cs | ForEach-Object { $_.FullName }
if (-not $sources) { throw "src 下没有 .cs 文件" }
Write-Host "源文件: $($sources.Count) 个" -ForegroundColor Cyan

$OutExe = Join-Path $Dist 'RunMedic.exe'
$Args = @(
    '-nologo',
    '-target:winexe',
    "-out:$OutExe",
    '-platform:anycpu',
    '-optimize+',
    '-deterministic',
    "-win32manifest:$(Join-Path $Src 'app.manifest')",
    "-win32icon:$(Join-Path $Src 'app.ico')",
    "-resource:$(Join-Path $Src 'Core\Catalog.cs'),RunMedic.Catalog.cs",
    "-r:$FwDir\System.dll",
    "-r:$FwDir\System.Core.dll",
    "-r:$FwDir\System.Drawing.dll",
    "-r:$FwDir\System.Windows.Forms.dll",
    "-r:$FwDir\System.Management.dll",
    "-r:$FwDir\System.Security.dll",
    "-r:$FwDir\System.Xml.dll",
    "-r:$FwDir\System.IO.Compression.dll",
    "-r:$FwDir\System.IO.Compression.FileSystem.dll"
) + $sources

Write-Host '正在编译…' -ForegroundColor Cyan
& $Csc $Args
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

$fi = Get-Item $OutExe
Write-Host ''
Write-Host ("编译成功: {0}" -f $fi.FullName) -ForegroundColor Green
Write-Host ("大小: {0:N0} KB" -f ($fi.Length / 1KB)) -ForegroundColor Green

if ($Run) {
    Write-Host '启动…' -ForegroundColor Cyan
    Start-Process -FilePath $OutExe
}
