<#
.SYNOPSIS
    启动 AirType → 搜狗输入法 音频桥接服务。

.DESCRIPTION
    找到 python 与 sogou_bridge.py（安装目录布局与源码布局都能用），
    把参数透传给桥接程序。服务在前台运行，Ctrl+C 退出。

    启动前建议先跑 check_sogou_bridge.ps1 确认 VB-CABLE 已装、端口没被占。
    默认快捷键 = 右 Ctrl 长按说话（按下 PTT 触发电脑右 Ctrl 按下，松开则松开）。

.EXAMPLE
    .\start_sogou_bridge.ps1
    .\start_sogou_bridge.ps1 -DryRun
    .\start_sogou_bridge.ps1 -Hotkey f2 -HotkeyMode toggle
#>
[CmdletBinding()]
param(
    [string]$Config = '',
    [string]$Bind = '',
    [int]$Port = 0,
    [string]$Hotkey = '',
    [ValidateSet('toggle', 'hold')][string]$HotkeyMode = '',
    [string]$DeviceKeyword = '',
    [switch]$DryRun,
    [switch]$ListDevices
)

$ErrorActionPreference = 'Stop'

function Find-File([string[]]$Candidates) {
    foreach ($p in $Candidates) {
        $full = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot $p))
        if (Test-Path -LiteralPath $full) { return $full }
    }
    return ''
}

$script = Find-File @('sogou_bridge.py', '..\..\tools\sogou_bridge.py')
if (-not $script) { throw '找不到 sogou_bridge.py（应位于 tools 目录）' }

if (-not $Config) { $Config = Find-File @('..\config\sogou_bridge.json', '..\..\config\sogou_bridge.json') }

$extra = @()
$py = Get-Command python -ErrorAction SilentlyContinue
if ($py) { $python = $py.Source }
else {
    $py3 = Get-Command py -ErrorAction SilentlyContinue
    if ($py3) { $python = $py3.Source; $extra = @('-3') }
    else { throw '找不到 Python 3（桥接程序零第三方依赖，只需 python 解释器）' }
}

$arguments = @()
$arguments += $extra
$arguments += $script
if ($ListDevices) { $arguments += '--list-devices' }
if ($Config) { $arguments += @('--config', $Config) }
if ($Bind) { $arguments += @('--bind', $Bind) }
if ($Port -gt 0) { $arguments += @('--port', "$Port") }
if ($Hotkey) { $arguments += @('--hotkey', $Hotkey) }
if ($HotkeyMode) { $arguments += @('--hotkey-mode', $HotkeyMode) }
if ($DeviceKeyword) { $arguments += @('--device-keyword', $DeviceKeyword) }
if ($DryRun) { $arguments += '--dry-run' }

Write-Host "[bridge] $python $($arguments -join ' ')" -ForegroundColor Cyan
& $python @arguments
exit $LASTEXITCODE
