<#
.SYNOPSIS
    AirType → 搜狗输入法 桥接环境自检（只读，不改系统）。

.DESCRIPTION
    检查：Python、桥接脚本、VB-CABLE 播放端(CABLE Input)、
    录音端(CABLE Output)、搜狗输入法进程、语音快捷键配置(默认右 Ctrl)、
    8765 端口与旧 TSF 输入法残留。
    只输出结论，不安装/不反注册/不改注册表。

.EXAMPLE
    .\check_sogou_bridge.ps1
    .\check_sogou_bridge.ps1 -Port 8767
#>
[CmdletBinding()]
param([int]$Port = 8765)

$ErrorActionPreference = 'Continue'
$rows = @()
function Add-Result([string]$Item, [string]$State, [string]$Detail) {
    $script:rows += [pscustomobject]@{ 项目 = $Item; 状态 = $State; 说明 = $Detail }
}

# ---- 1. Python ----
$py = Get-Command python -ErrorAction SilentlyContinue
if ($py) {
    $ver = (& python -c "import sys;print('%d.%d' % sys.version_info[:2])" 2>$null)
    Add-Result 'Python' 'OK' "$ver ($($py.Source))"
} else { Add-Result 'Python' '缺失' '桥接程序零第三方依赖，但需要 Python 3.8+ 解释器' }

# ---- 2. 桥接脚本 ----
$bridge = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'sogou_bridge.py'))
if (-not (Test-Path -LiteralPath $bridge)) {
    $bridge = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\tools\sogou_bridge.py'))
}
if (Test-Path -LiteralPath $bridge) { Add-Result '桥接脚本' 'OK' $bridge }
else { Add-Result '桥接脚本' '缺失' 'sogou_bridge.py 未找到' }

# ---- 3/4. 音频设备（MMDevices 注册表，只读）----
function Find-CableDevice([string]$Role, [string]$Keyword) {
    $root = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\$Role"
    if (-not (Test-Path -LiteralPath $root)) { return $null }
    foreach ($dev in Get-ChildItem -LiteralPath $root -ErrorAction SilentlyContinue) {
        $prop = Join-Path $dev.PSPath 'Properties'
        if (-not (Test-Path -LiteralPath $prop)) { continue }
        $item = Get-ItemProperty -LiteralPath $prop -ErrorAction SilentlyContinue
        foreach ($p in $item.PSObject.Properties) {
            if ($p.Value -is [string] -and $p.Value -like "*$Keyword*") { return $p.Value }
        }
    }
    return $null
}

$cableIn = Find-CableDevice 'Render' 'CABLE Input'
$cableOut = Find-CableDevice 'Capture' 'CABLE Output'
if ($cableIn) { Add-Result 'CABLE Input(播放端)' 'OK' $cableIn }
else { Add-Result 'CABLE Input(播放端)' '缺失' '安装 VB-Audio Virtual Cable；桥接程序把 PCM 写到这里' }
if ($cableOut) { Add-Result 'CABLE Output(录音端)' 'OK' $cableOut }
else { Add-Result 'CABLE Output(录音端)' '缺失' '搜狗语音输入的麦克风要选它；VB-CABLE 装好后由驱动自动出现' }

# ---- 5. 搜狗输入法进程 ----
$sg = @(Get-Process -ErrorAction SilentlyContinue |
        Where-Object { $_.ProcessName -match 'Sogou|SG(Ime|Tool|Download|Cloud)' })
if ($sg.Count -gt 0) { Add-Result '搜狗输入法' '运行中' (($sg | Select-Object -First 4 -ExpandProperty ProcessName) -join ', ') }
else { Add-Result '搜狗输入法' '未发现' '状态栏右键 → 更多工具 → 语音输入，确认组件可用' }

# ---- 6. 语音快捷键配置 ----
$cfgPath = ''
foreach ($p in @('..\config\sogou_bridge.json', '..\..\config\sogou_bridge.json')) {
    $full = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot $p))
    if (Test-Path -LiteralPath $full) { $cfgPath = $full; break }
}
if ($cfgPath) {
    $cfg = Get-Content -LiteralPath $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $hint = if ($cfg.hotkey -eq 'rctrl' -and $cfg.hotkey_mode -eq 'hold') { '按下PTT=右Ctrl按下，松开=松开' } else { '与搜狗语音快捷键保持一致' }
    Add-Result '语音快捷键' '已配置' "$($cfg.hotkey) ($($cfg.hotkey_mode))：$hint"
} else { Add-Result '语音快捷键' '缺失' '找不到 config\sogou_bridge.json，默认 rctrl(hold)' }

# ---- 7. 端口 ----
$listen = @(Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)
if ($listen.Count -gt 0) {
    $pids = ($listen | Select-Object -ExpandProperty OwningProcess -Unique) -join ','
    Add-Result "端口 $Port" '被占用' "PID=$pids；若旧 AirType TSF 输入法仍激活，先切走或清理"
} else { Add-Result "端口 $Port" '空闲' '桥接程序将监听此端口' }

# ---- 8. 旧 TSF 输入法残留 ----
$clsid = '{2A953F76-1683-47D8-BCA4-A4C9B3171A1F}'
$legacy = @(
    "HKLM:\SOFTWARE\Microsoft\CTF\TIP\$clsid",
    "HKLM:\SOFTWARE\WOW6432Node\Microsoft\CTF\TIP\$clsid"
) | Where-Object { Test-Path -LiteralPath $_ }
if ($legacy.Count -gt 0) { Add-Result '旧 TSF 输入法' '仍注册' '已弃用；用 uninstall_legacy_tsf.ps1 清理（默认只报告，-Apply 才执行）' }
else { Add-Result '旧 TSF 输入法' '无' '不需要清理' }

$rows | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
$bad = @($rows | Where-Object { $_.状态 -in @('缺失', '被占用') })
if ($bad.Count -gt 0) {
    Write-Host "结论：$($bad.Count) 项待处理（$((($bad | ForEach-Object { $_.项目 }) -join '、'))）。详见 docs/SOGOU_BRIDGE.md" -ForegroundColor Yellow
} else {
    Write-Host '结论：环境就绪。运行 start_sogou_bridge.ps1 启动桥接。' -ForegroundColor Green
}
