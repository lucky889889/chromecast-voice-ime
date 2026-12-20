<#
.SYNOPSIS
    一键编译并打包 Chromecast 内置大模型语音输入法（Windows x64 绿色免安装版）
.DESCRIPTION
    1. 检查 .NET 10 SDK（若缺失可自动引导 winget 安装或提示下载）
    2. 运行单元测试（含内置大模型语音输入法测试套件）
    3. 发布单目录自包含 Windows x64 绿色包（无需目标电脑安装 .NET 10 或 VB-CABLE）
    4. 压缩输出 dist\ChromecastVoiceIME-win-x64.zip
#>
param(
    [switch]$SkipTests,
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $RepoRoot

Write-Host "=== Chromecast AI Voice IME (Windows x64) 构建脚本 ===" -ForegroundColor Cyan

# 1. 检查 dotnet SDK
$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnetCmd) {
    Write-Host "[提示] 未检测到 dotnet CLI。请先安装 .NET 10 SDK：" -ForegroundColor Yellow
    Write-Host "  winget install Microsoft.DotNet.SDK.10" -ForegroundColor White
    Write-Host "  或下载: https://dotnet.microsoft.com/download/dotnet/10.0" -ForegroundColor White
    exit 1
}

$sdks = & dotnet --list-sdks
if (-not ($sdks -match "^10\.0\.")) {
    Write-Host "[提示] 当前已安装的 SDK 不包含 .NET 10：" -ForegroundColor Yellow
    Write-Host ($sdks -join "`n")
    Write-Host "请运行: winget install Microsoft.DotNet.SDK.10" -ForegroundColor White
    exit 1
}

# 允许使用本机已安装的任意 10.0.x 最新 SDK，避免被 global.json 锁死具体小版本
$globalJsonPath = Join-Path $RepoRoot "global.json"
$originalGlobalJson = $null
if (Test-Path $globalJsonPath) {
    $originalGlobalJson = Get-Content $globalJsonPath -Raw
    $patched = $originalGlobalJson -replace '"rollForward"\s*:\s*"disable"', '"rollForward": "latestFeature"'
    Set-Content -Path $globalJsonPath -Value $patched -NoNewline
}

try {
    Write-Host "`n[1/3] 还原依赖..." -ForegroundColor Green
    & dotnet restore RemoteBuddy.sln

    if (-not $SkipTests) {
        Write-Host "`n[2/3] 运行单元测试（含 BuiltInVoiceImeTests）..." -ForegroundColor Green
        & dotnet test src\RemoteBuddy.Tests\RemoteBuddy.Tests.csproj -c Release --filter "FullyQualifiedName~BuiltInVoiceImeTests|FullyQualifiedName~VoiceInputToolCatalogTests|FullyQualifiedName~LocalizationTests"
    }

    Write-Host "`n[3/3] 发布 Windows x64 绿色免安装包..." -ForegroundColor Green
    $outDir = Join-Path $RepoRoot "dist\ChromecastVoiceIME-win-x64"
    $zipPath = Join-Path $RepoRoot "dist\ChromecastVoiceIME-win-x64.zip"
    if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

    $selfContainedArg = if ($FrameworkDependent) { "false" } else { "true" }
    & dotnet publish src\RemoteBuddy.App\RemoteBuddy.App.csproj `
        -c Release `
        -r win-x64 `
        --self-contained $selfContainedArg `
        -p:PublishSingleFile=false `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:SkipRuntimeNotices=true `
        -o $outDir

    # 复制快速上手说明进绿色包根目录
    $guidePath = Join-Path $RepoRoot "docs\CHROMECAST-VOICE-IME-README.md"
    if (Test-Path $guidePath) {
        Copy-Item $guidePath (Join-Path $outDir "使用说明.md") -Force
    }

    Compress-Archive -Path "$outDir\*" -DestinationPath $zipPath -Force
    Write-Host "`n✅ 构建完成！" -ForegroundColor Green
    Write-Host "绿色免安装目录: $outDir" -ForegroundColor Cyan
    Write-Host "便携压缩包路径: $zipPath" -ForegroundColor Cyan
    Write-Host "运行方式: 右键 RemoteBuddy.App.exe -> 以管理员身份运行（首次用于启用 Chromecast 按键 ETW）" -ForegroundColor Yellow
}
finally {
    if ($null -ne $originalGlobalJson) {
        Set-Content -Path $globalJsonPath -Value $originalGlobalJson -NoNewline
    }
}
