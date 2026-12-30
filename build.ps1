# 构建 HMD Launcher（Windows 单文件 exe）
# 需要：.NET 6 SDK（https://dotnet.microsoft.com/download/dotnet/6.0）
# 说明：.NET 6 是最后一个支持 Windows 7 SP1 的 .NET 版本，请勿改用 .NET 7/8 SDK 构建发布版。
param(
    [string]$OutputDir = "publish"
)

$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot

# 若仓库中以 base64 文本保存了新版图标资源，先还原为二进制（Windows 构建需要）
foreach ($asset in @("app.ico", "app.png")) {
    $b64 = Join-Path $PSScriptRoot "src\$asset.b64"
    $dst = Join-Path $PSScriptRoot "src\$asset"
    if (Test-Path -LiteralPath $b64) {
        $text = (Get-Content -Raw -LiteralPath $b64).Trim()
        [IO.File]::WriteAllBytes($dst, [Convert]::FromBase64String($text))
    }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Error "未找到 dotnet 命令，请先安装 .NET 6 SDK（6.0.4xx）。"
    exit 1
}

if (Test-Path -LiteralPath $OutputDir) {
    Remove-Item -LiteralPath $OutputDir -Recurse -Force
}

dotnet publish .\HMD-Launcher.csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -o $OutputDir

$built = Join-Path $OutputDir "HMDLauncher.exe"
if (-not (Test-Path -LiteralPath $built)) {
    Write-Error "构建失败：没有找到 $built"
    exit 1
}

Copy-Item -LiteralPath $built -Destination (Join-Path $PSScriptRoot "HMD Launcher.exe") -Force
Write-Host ""
Write-Host "构建完成：$(Join-Path $PSScriptRoot 'HMD Launcher.exe')"
