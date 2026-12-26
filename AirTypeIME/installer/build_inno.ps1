<#
.SYNOPSIS
    用 Inno Setup 6 编译 AirType → 搜狗输入法 桥接安装包。

.DESCRIPTION
    1. 定位 ISCC.exe（用户级安装 / Program Files 两种路径都找）
    2. 检查 airtype.iss 需要的脚本、配置与文档是否齐全
    3. 调 ISCC 编译，输出 dist\AirType-Bridge-Setup-<版本>-x64.exe

    与旧 TSF 方案不同：不再需要编译 Rust / C++ 产物、不再打 sherpa 模型、
    不需要构建戳与 ffi 版本化，装的就是几个脚本。
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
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

# ---------- 2. 检查源文件 ----------
$required = @(
    (Join-Path $Root '..\tools\sogou_bridge.py'),
    (Join-Path $Root '..\config\sogou_bridge.json'),
    (Join-Path $Root '..\docs\SOGOU_BRIDGE.md'),
    (Join-Path $Root 'tools\start_sogou_bridge.ps1'),
    (Join-Path $Root 'tools\start_bridge.cmd'),
    (Join-Path $Root 'tools\check_sogou_bridge.ps1'),
    (Join-Path $Root 'tools\uninstall_legacy_tsf.ps1'),
    (Join-Path $Root 'tools\install_vbcable.ps1'),
    (Join-Path $Root 'tools\simulate_voice.ps1'),
    (Join-Path $Root 'VERIFY.md')
)
foreach ($f in $required) {
    if (-not (Test-Path -LiteralPath $f)) { Fail "缺少源文件：$f" }
}
Log '源文件齐全（桥接脚本 / 配置 / 工具 / 文档）。' 'Green'

if (-not (Test-Path -LiteralPath $Dist)) { New-Item -ItemType Directory -Path $Dist | Out-Null }

# ---------- 3. 编译 ----------
Log '编译 Inno Setup 安装包...' 'Cyan'
& $iscc $Iss 2>&1 | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) { Fail "ISCC 编译失败（exit=$LASTEXITCODE）" }

$exe = Get-ChildItem -LiteralPath $Dist -Filter 'AirType-Bridge-Setup-*-x64.exe' -File |
       Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $exe) { Fail '编译看似成功但找不到输出 exe。' }
$size = [math]::Round($exe.Length / 1MB, 1)
Log "完成：$($exe.FullName)（$size MB）" 'Green'

# ---------- 4. 数字签名校验（可选，仅提示） ----------
$sig = Get-AuthenticodeSignature -LiteralPath $exe.FullName
if ($sig.Status -eq 'Valid') {
    Log "自带签名有效：$($sig.SignerCertificate.Subject)" 'Green'
} else {
    Log "安装包未签名或签名无效（$($sig.Status)）。" 'DarkYellow'
}
