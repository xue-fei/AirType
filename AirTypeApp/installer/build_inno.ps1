<#
.SYNOPSIS
    用 Inno Setup 6 编译 AirType → 搜狗输入法 桥接安装包（0.4.0 起为单 exe 形态）。

.DESCRIPTION
    1. 定位 ISCC.exe（用户级安装 / Program Files 两种路径都找）
    2. 若 AirTypeApp 的 Release 产物缺失或比源码旧，先用 dotnet build 重新编译
    3. 检查 airtype.iss 需要的 exe、配置与文档是否齐全
    4. 调 ISCC 编译，输出 dist\AirType-Bridge-Setup-<版本>-x64.exe

    0.4.0 起不再打包 Python 桥接与启动脚本，装的就是一个 AirType.exe。
    版本号三处必须一致：airtype.iss 的 MyAppVersion、AirTypeApp.csproj 的 <Version>、
    AirType.exe 的文件版本。本脚本编译前校验，不一致直接退出。
    （airtype.iss 里的 AfterInstall: CheckExeVersion 是安装时的第二道保险。）
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
$Root = $PSScriptRoot                      # AirTypeApp\installer
$App  = Split-Path $Root -Parent           # AirTypeApp（源码、config、docs 都在这里）
$Dist = Join-Path $Root 'dist'
$Iss  = Join-Path $Root 'airtype.iss'

function Log([string]$s, [string]$c = 'Gray') { Write-Host "[inno] $s" -ForegroundColor $c }
function Fail([string]$s) { Write-Host "[inno] 错误: $s" -ForegroundColor Red; exit 1 }

# ---------- 1. 定位 ISCC ----------
$candidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe',
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe'),
    'C:\Program Files (x86)\Inno Setup 7\ISCC.exe'
)
$iscc = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) { Fail '找不到 ISCC.exe。请先安装 Inno Setup 6。' }
Log "ISCC: $iscc" 'Cyan'

# ---------- 2. 确保 AirType.exe 是最新 ----------
$exePath = Join-Path $App 'bin\Release\net48\AirType.exe'
$csFiles = @(Get-ChildItem -LiteralPath $App -Filter '*.cs' -File -ErrorAction SilentlyContinue) +
           @(Get-ChildItem -LiteralPath $App -Filter '*.csproj' -File -ErrorAction SilentlyContinue)
$needBuild = -not (Test-Path -LiteralPath $exePath)
if (-not $needBuild) {
    $exeTime = (Get-Item -LiteralPath $exePath).LastWriteTime
    foreach ($f in $csFiles) { if ($f.LastWriteTime -gt $exeTime) { $needBuild = $true; break } }
}
if ($needBuild) {
    Log 'AirType.exe 缺失或比源码旧，先 dotnet build ...' 'Cyan'
    Push-Location $App
    try {
        & dotnet build -c Release -v minimal
        if ($LASTEXITCODE -ne 0) { Fail "dotnet build 失败（exit=$LASTEXITCODE）" }
    } finally { Pop-Location }
} else {
    Log "AirType.exe 已是最新：$exePath" 'Green'
}

# ---------- 3. 检查源文件 ----------
$required = @(
    $exePath,
    (Join-Path $Root '..\config\sogou_bridge.json'),
    (Join-Path $Root '..\docs\SOGOU_BRIDGE.md'),
    (Join-Path $Root 'tools\install_vbcable.ps1'),
    (Join-Path $Root 'tools\uninstall_legacy_tsf.ps1'),
    (Join-Path $Root 'tools\simulate_voice.ps1'),
    (Join-Path $Root 'VERIFY.md')
)
foreach ($f in $required) {
    if (-not (Test-Path -LiteralPath $f)) { Fail "缺少源文件：$f" }
}
Log '源文件齐全（exe / 配置 / 文档 / 维护脚本）。' 'Green'

# ---------- 3.5 版本一致性校验（编译期） ----------
# airtype.iss 里的 AfterInstall: CheckExeVersion 只在“安装时”执行，编译期不生效，
# 所以这里提前比对三处版本：airtype.iss 的 MyAppVersion / csproj 的 <Version> / exe 文件版本。
$issVer = $null
foreach ($line in Get-Content -LiteralPath $Iss -Encoding UTF8) {
    if ($line -match '^\s*#define\s+MyAppVersion\s+"([^"]+)"') { $issVer = $matches[1]; break }
}
if (-not $issVer) { Fail 'airtype.iss 里找不到 #define MyAppVersion "x.y.z"' }

$csprojText = Get-Content -LiteralPath (Join-Path $App 'AirTypeApp.csproj') -Raw -Encoding UTF8
$projVer = $null
if ($csprojText -match '<Version>\s*([^<\s]+)\s*</Version>') { $projVer = $matches[1] }
if (-not $projVer) { Fail 'AirTypeApp.csproj 里找不到 <Version>' }

$exeVer = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exePath).FileVersion
if (-not $exeVer) { Fail '读不到 AirType.exe 的文件版本。' }

function Test-VerPrefix([string]$full, [string]$want) {
    return $full -eq $want -or $full.StartsWith($want + '.') -or $full.StartsWith($want + '-') -or $full.StartsWith($want + '+')
}

if (-not (Test-VerPrefix $exeVer $issVer)) {
    Fail "版本不一致：airtype.iss 期望 $issVer，但 AirType.exe 文件版本是 $exeVer。请先改 csproj 的 <Version> 并重新编译。"
}
if (-not (Test-VerPrefix $projVer $issVer)) {
    Fail "版本不一致：airtype.iss 是 $issVer，AirTypeApp.csproj 是 $projVer。"
}
Log "版本一致：iss=$issVer  csproj=$projVer  exe=$exeVer" 'Green'

if (-not (Test-Path -LiteralPath $Dist)) { New-Item -ItemType Directory -Path $Dist | Out-Null }

# ---------- 4. 编译 ----------
Log '编译 Inno Setup 安装包...' 'Cyan'
& $iscc $Iss 2>&1 | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) { Fail "ISCC 编译失败（exit=$LASTEXITCODE）" }

$exe = Get-ChildItem -LiteralPath $Dist -Filter 'AirType-Bridge-Setup-*-x64.exe' -File |
       Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $exe) { Fail '编译看似成功但找不到输出 exe。' }
$size = [math]::Round($exe.Length / 1MB, 1)
Log "完成：$($exe.FullName)（$size MB）" 'Green'

# ---------- 5. 数字签名校验（可选，仅提示） ----------
$sig = Get-AuthenticodeSignature -LiteralPath $exe.FullName
if ($sig.Status -eq 'Valid') {
    Log "自带签名有效：$($sig.SignerCertificate.Subject)" 'Green'
} else {
    Log "安装包未签名或签名无效（$($sig.Status)）。" 'DarkYellow'
}
