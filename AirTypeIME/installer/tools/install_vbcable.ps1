<#
.SYNOPSIS
    安装 VB-Audio Virtual Cable（虚拟声卡），供 sogou_bridge.py 写 CABLE Input。

.DESCRIPTION
    1. 从 VB-Audio 官方站点下载 VBCABLE_Driver_Pack43.zip 到 %TEMP%\AirType
    2. 解压到同一目录
    3. 以管理员权限静默运行 VBCABLE_Setup_x64.exe -i -h（会弹一次 UAC，请点「是」）
    4. 检查驱动文件与 CABLE Input / CABLE Output 是否出现

    本脚本只负责「装驱动」，不把 VB-CABLE 打包进 AirType 安装包：
    官方许可（donationware）禁止把驱动包集成进第三方安装程序。
    装完请重启一次，再到搜狗输入法语音设置里把麦克风选为 CABLE Output。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\install_vbcable.ps1
#>
[CmdletBinding()]
param(
    [string]$ZipUrl = 'https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack43.zip'
)

$ErrorActionPreference = 'Stop'

function Log([string]$s, [string]$c = 'Gray') { Write-Host "[vbcable] $s" -ForegroundColor $c }
function Fail([string]$s) { Write-Host "[vbcable] 错误: $s" -ForegroundColor Red; exit 1 }

# ---------- 1. 是否已装 ----------
$drv = 'C:\Windows\System32\drivers\vbaudio_cable64_win7.sys'
if (Test-Path -LiteralPath $drv) {
    Log '驱动文件已存在，跳过安装。' 'Green'
} else {
    $work = Join-Path $env:TEMP 'AirType\vbcable'
    if (-not (Test-Path -LiteralPath $work)) { New-Item -ItemType Directory -Path $work -Force | Out-Null }
    $zip = Join-Path $work 'VBCABLE_Driver_Pack43.zip'
    $exe = Join-Path $work 'VBCABLE_Setup_x64.exe'

    if (-not (Test-Path -LiteralPath $zip)) {
        Log "下载官方驱动包: $ZipUrl" 'Cyan'
        try { Invoke-WebRequest -Uri $ZipUrl -OutFile $zip -UseBasicParsing }
        catch { Fail "下载失败: $($_.Exception.Message)。可手动从 https://vb-audio.com/Cable/ 下载后解压到 $work" }
    }
    if (-not (Test-Path -LiteralPath $exe)) {
        Log '解压驱动包...' 'Cyan'
        try { Expand-Archive -LiteralPath $zip -DestinationPath $work -Force }
        catch { Fail "解压失败: $($_.Exception.Message)" }
    }
    if (-not (Test-Path -LiteralPath $exe)) { Fail "找不到 $exe" }

    # ---------- 2. 提权静默安装 ----------
    Log '即将弹出 UAC，请点「是」允许安装驱动（-i -h 静默参数）。' 'Yellow'
    try {
        $p = Start-Process -FilePath $exe -ArgumentList '-i', '-h' -Verb RunAs -Wait -PassThru -ErrorAction Stop
        Log "安装程序退出码: $($p.ExitCode)" 'Cyan'
    } catch { Fail "提权启动失败: $($_.Exception.Message)。请右键 $exe 选「以管理员身份运行」。" }

    if (-not (Test-Path -LiteralPath $drv)) {
        Fail '驱动文件未出现，安装可能未完成。请手动右键 VBCABLE_Setup_x64.exe 以管理员身份运行。'
    }
    Log '驱动安装成功。' 'Green'
}

# ---------- 3. 设备检查 ----------
$names = @()
foreach ($role in 'Render', 'Capture') {
    $root = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\$role"
    if (-not (Test-Path -LiteralPath $root)) { continue }
    foreach ($dev in Get-ChildItem -LiteralPath $root -ErrorAction SilentlyContinue) {
        $prop = Join-Path $dev.PSPath 'Properties'
        if (-not (Test-Path -LiteralPath $prop)) { continue }
        $item = Get-ItemProperty -LiteralPath $prop -ErrorAction SilentlyContinue
        foreach ($p in $item.PSObject.Properties) {
            if ($p.Value -is [string] -and $p.Value -match 'CABLE') { $names += $p.Value }
        }
    }
}
$names = @($names | Select-Object -Unique)
if ($names.Count -gt 0) { $names | ForEach-Object { Log "已发现设备: $_" 'Green' } }
else { Log '尚未枚举到 CABLE 设备，重启电脑后通常会生效。' 'Yellow' }

Log '下一步：重启 → 搜狗语音输入麦克风选 CABLE Output → 运行 start_sogou_bridge.ps1' 'Cyan'
