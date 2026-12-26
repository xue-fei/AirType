<#
.SYNOPSIS
    编译并烧录 ESP32-S3 SuperMini 的 AirMic Node 固件。

.DESCRIPTION
    1. 检查 PlatformIO（python -m platformio）
    2. 列出串口；未指定 -Port 时自动挑一个非 COM1 的 USB 串口
    3. 可选先编译（-Build），再执行 -t upload
    4. 带 -Monitor 时烧完立刻开串口日志（Ctrl+C 退出）

    ESP32-S3 SuperMini 是原生 USB-C（无 USB 转串口芯片）。
    若上传卡在 Connecting....，按住板上 BOOT 键再按一下 RESET 进入下载模式后重试。

.EXAMPLE
    .\flash.ps1                        # 自动选串口，直接烧已编译的固件
    .\flash.ps1 -Port COM5 -Build      # 先编译再烧
    .\flash.ps1 -Port COM5 -Monitor    # 烧完看日志
#>
[CmdletBinding()]
param(
    [string]$Port = '',
    [switch]$Build,
    [switch]$Monitor
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot

function Log([string]$s, [string]$c = 'Gray') { Write-Host "[flash] $s" -ForegroundColor $c }
function Fail([string]$s) { Write-Host "[flash] 错误: $s" -ForegroundColor Red; exit 1 }

# ---------- 1. 工具链 ----------
# PATH 里的 python 未必是装了 PlatformIO 的那个（常见：系统 Python 3.10
# 与 WorkBuddy 内置 Python 3.13 并存），逐个探测后统一用选中的解释器。
$pyCandidates = @()
$c = Get-Command python -ErrorAction SilentlyContinue
if ($c) { $pyCandidates += $c.Source }
$wbRoot = Join-Path $env:USERPROFILE '.workbuddy\binaries\python\versions'
if (Test-Path -LiteralPath $wbRoot) {
    $pyCandidates += @(Get-ChildItem -LiteralPath $wbRoot -Directory |
                       ForEach-Object { Join-Path $_.FullName 'python.exe' })
}
$py = $null
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'   # 避免候选解释器的 stderr 变成终止错误
foreach ($cand in $pyCandidates) {
    if (-not (Test-Path -LiteralPath $cand)) { continue }
    & $cand -m platformio --version 2>&1 | Out-Null
    if ($LASTEXITCODE -eq 0) { $py = $cand; break }
}
$ErrorActionPreference = $prevEap
if (-not $py) { Fail 'PlatformIO 未就绪。先运行: python -m pip install platformio pyserial' }
Log "PlatformIO 已就绪 ($py)" 'Green'

# ---------- 2. 串口 ----------
$portsJson = & $py -c "import json,serial.tools.list_ports as p; print(json.dumps([{'port':x.device,'desc':x.description,'hwid':x.hwid} for x in p.comports()]))"
if ($LASTEXITCODE -ne 0) { Fail '枚举串口失败，确认已安装 pyserial' }
# ConvertFrom-Json 在 5.1 里把 JSON 数组作为单个对象输出，需 foreach 显式展开，
# 否则 $ports[0].port 是 Array 而不是字符串，自动选口会失效。
$ports = @()
foreach ($item in ($portsJson | ConvertFrom-Json)) { $ports += $item }
if ($ports.Count -eq 0) { Fail '没有发现任何串口。请用 USB-C 数据线把 ESP32-S3 SuperMini 接到电脑（线要支持数据）。' }

Log '当前串口:' 'Cyan'
$ports | ForEach-Object { Log ("  {0}  {1}" -f $_.port, $_.desc) }

if (-not $Port) {
    $cand = @($ports | Where-Object { $_.port -ne 'COM1' -and ($_.hwid -match 'USB|VID_303A|VID_1A86|VID_10C4' -or $_.desc -match 'USB|JTAG|Serial') })
    if ($cand.Count -eq 1) { $Port = $cand[0].port; Log "自动选择端口: $Port" 'Green' }
    elseif ($cand.Count -gt 1) { Fail ("多个候选串口，请用 -Port 指定: " + (($cand | ForEach-Object { $_.port }) -join ', ')) }
    else { Fail '没找到 USB 串口。插上设备后重试，或用 -Port 手动指定。' }
}

# ---------- 3. 编译 ----------
if ($Build) {
    Log '编译 supermini 固件...' 'Cyan'
    & $py -m platformio run -d $Root -e supermini
    if ($LASTEXITCODE -ne 0) { Fail '编译失败' }
    Log '编译成功' 'Green'
}

$fw = Join-Path $Root '.pio\build\supermini\firmware.bin'
if (-not (Test-Path -LiteralPath $fw)) { Fail "找不到 $fw，请先加 -Build 编译" }
$size = [math]::Round((Get-Item -LiteralPath $fw).Length / 1KB, 0)
Log "固件: $fw ($size KB)" 'Cyan'

# ---------- 4. 烧录 ----------
Log "烧录到 $Port ...（若一直 Connecting，请按住 BOOT 再点一下 RESET）" 'Cyan'
& $py -m platformio run -d $Root -e supermini -t upload --upload-port $Port
if ($LASTEXITCODE -ne 0) { Fail '烧录失败' }
Log '烧录完成' 'Green'

if ($Monitor) {
    Log '打开串口日志（Ctrl+C 退出）' 'Cyan'
    & $py -m platformio device monitor -d $Root -b 115200 --port $Port
} else {
    Log '查看日志: python -m platformio device monitor -d . -b 115200' 'Cyan'
    Log '首次使用：设备会开 AirMic-XXXXXX 热点，浏览器打开 http://192.168.4.1/ 配 Wi-Fi 与 PC 地址。' 'Cyan'
}
