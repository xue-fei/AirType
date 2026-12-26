<#
.SYNOPSIS
    清理已弃用的 AirType TSF 输入法注册（默认只报告，不改系统）。

.DESCRIPTION
    新方案把音频交给搜狗输入法，PC 端不再有自研 TSF 文本服务。
    但老版本装过的 TSF DLL 仍注册在 CTF/TIP 里，会：
      - 在输入法列表里多出一个 AirType；
      - 激活时抢占 8765 端口，导致桥接程序绑定失败。

    本脚本默认 -WhatIf 式只读；加 -Apply 且以管理员运行才真正执行：
      1. 按 InprocServer32 指向的路径调 regsvr32 /u 反注册 DLL
      2. 删除 64/32 两个视图下的 CTF TIP 注册项
      3. 提示重启 explorer 让输入法列表刷新

    旧 TSF / Rust 源码已从仓库移除，只保留在 git 历史；本脚本只清理系统注册项。

.EXAMPLE
    .\uninstall_legacy_tsf.ps1
    .\uninstall_legacy_tsf.ps1 -Apply
#>
[CmdletBinding()]
param([switch]$Apply)

$ErrorActionPreference = 'Continue'
$clsid = '{2A953F76-1683-47D8-BCA4-A4C9B3171A1F}'
$tipKeys = @(
    "HKLM:\SOFTWARE\Microsoft\CTF\TIP\$clsid",
    "HKLM:\SOFTWARE\WOW6432Node\Microsoft\CTF\TIP\$clsid"
)
$inproc = "Registry::HKEY_CLASSES_ROOT\CLSID\$clsid\InprocServer32"
$dll = ''
if (Test-Path -LiteralPath $inproc) {
    $dll = (Get-Item -LiteralPath $inproc).GetValue('')
}

Write-Host "旧 TSF 输入法 CLSID: $clsid" -ForegroundColor Cyan
Write-Host "InprocServer32: $(if ($dll) { $dll } else { '（未注册或已清理）' })"
foreach ($k in $tipKeys) { Write-Host "TIP 注册项: $k -> $(Test-Path -LiteralPath $k)" }

$hasTip = @($tipKeys | Where-Object { Test-Path -LiteralPath $_ })
if ($hasTip.Count -eq 0 -and -not $dll) {
    Write-Host '没有发现旧 TSF 注册，无需清理。' -ForegroundColor Green
    return
}

if (-not $Apply) {
    Write-Host '只读检查完成。确认无误后加 -Apply（需管理员）执行清理。' -ForegroundColor Yellow
    return
}

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw '清理注册表需要管理员权限，请在管理员 PowerShell 中重试。'
}

if ($dll -and (Test-Path -LiteralPath $dll)) {
    Write-Host "反注册 DLL: $dll" -ForegroundColor Yellow
    & regsvr32.exe /u /s "$dll"
    Write-Host "regsvr32 exit=$LASTEXITCODE"
} elseif ($dll) {
    Write-Host "DLL 文件已不在（$dll），跳过反注册，直接清注册表。" -ForegroundColor DarkYellow
}

foreach ($k in $tipKeys) {
    if (Test-Path -LiteralPath $k) {
        Write-Host "删除注册项: $k" -ForegroundColor Yellow
        Remove-Item -LiteralPath $k -Recurse -Force
    }
}

Write-Host '清理完成。若输入法列表仍有 AirType，注销并重新登录一次（或重启 explorer）。' -ForegroundColor Green
Write-Host '提示：桥接程序使用 8765 端口，清理后可直接运行 start_sogou_bridge.ps1。'
