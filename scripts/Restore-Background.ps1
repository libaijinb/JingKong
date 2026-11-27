#requires -Version 5.1
<#
.SYNOPSIS
    回滚 Kill-Background.ps1 最近一次或指定备份（含服务、内核驱动、注册表开关、计划任务、启动项与 VBS）。
#>
[CmdletBinding()]
param(
    [string]$BackupPath,
    [switch]$DryRun,
    [switch]$NoElevate,
    [switch]$NonInteractive,
    [switch]$Elevated
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Continue'

function Test-IsAdmin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

$IsAdmin = Test-IsAdmin
$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }

if (-not $IsAdmin -and -not $NoElevate -and -not $DryRun -and -not $Elevated) {
    Write-Host '恢复服务、内核驱动、计划任务和启动项需要管理员权限，即将弹出 UAC。' -ForegroundColor Yellow
    $argList = @('-NoProfile','-ExecutionPolicy','Bypass','-File',('"{0}"' -f $PSCommandPath),'-Elevated')
    if ($BackupPath) { $argList += @('-BackupPath', ('"{0}"' -f $BackupPath)) }
    if ($NonInteractive) { $argList += '-NonInteractive' }
    Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argList
    exit
}

function Resolve-BackupPath {
    if ($BackupPath) { return (Resolve-Path -LiteralPath $BackupPath).Path }
    $root = Join-Path $ScriptRoot 'backups'
    $candidates = @(Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending)
    foreach ($candidate in $candidates) {
        $candidateMetadata = Join-Path $candidate.FullName 'metadata.json'
        if (-not (Test-Path -LiteralPath $candidateMetadata)) { continue }
        try {
            $candidateData = Get-Content -LiteralPath $candidateMetadata -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($candidateData.DryRun -eq $true) { continue }
            return $candidate.FullName
        } catch {
            continue
        }
    }
    throw "没有找到可恢复的非预览备份：$root。可用 -BackupPath 手动指定。"
}

try {
    $ResolvedBackup = Resolve-BackupPath
    $MetadataPath = Join-Path $ResolvedBackup 'metadata.json'
    if (-not (Test-Path -LiteralPath $MetadataPath)) { throw "备份缺少 metadata.json：$ResolvedBackup" }
    $Metadata = Get-Content -LiteralPath $MetadataPath -Raw -Encoding UTF8 | ConvertFrom-Json
} catch {
    Write-Host "读取备份失败：$($_.Exception.Message)" -ForegroundColor Red
    if (-not $NonInteractive) { Read-Host '按 Enter 关闭' | Out-Null }
    exit 1
}

$RestoreLog = Join-Path $ResolvedBackup 'restore.log'
function Write-RestoreLog {
    param([string]$Message, [string]$Level = 'INFO')
    $color = switch ($Level) { 'OK' { 'Green' } 'WARN' { 'Yellow' } 'ERROR' { 'Red' } default { 'Gray' } }
    $line = '{0} [{1}] {2}' -f (Get-Date -Format 'HH:mm:ss'), $Level, $Message
    Write-Host $line -ForegroundColor $color
    Add-Content -LiteralPath $RestoreLog -Value $line -Encoding UTF8
}

Write-Host ''
Write-Host '============================================================' -ForegroundColor Cyan
Write-Host ' Windows 后台与驱动清理回滚' -ForegroundColor Cyan
Write-Host " 备份：$ResolvedBackup" -ForegroundColor Cyan
Write-Host " 清理时间：$($Metadata.FinishedAt)    管理员：$IsAdmin    预览：$DryRun" -ForegroundColor Cyan
Write-Host '============================================================' -ForegroundColor Cyan

if ($Metadata.PSObject.Properties['RegistryTweaks']) {
    foreach ($tw in @($Metadata.RegistryTweaks)) {
        if (-not $tw -or -not $tw.Path) { continue }
        if ($DryRun) {
            Write-RestoreLog "[预览] 恢复设置：$($tw.Description)" 'WARN'
            continue
        }
        try {
            if ($tw.Existed) {
                Set-ItemProperty -LiteralPath $tw.Path -Name $tw.Name -Value $tw.OldValue -Type $tw.Type -Force
            } else {
                Remove-ItemProperty -LiteralPath $tw.Path -Name $tw.Name -ErrorAction SilentlyContinue
            }
            Write-RestoreLog "已恢复注册表设置：$($tw.Description)" 'OK'
        } catch {
            Write-RestoreLog "恢复注册表设置失败：$($_.Exception.Message)" 'WARN'
        }
    }
}

foreach ($entry in @($Metadata.StartupChanges)) {
    if (-not $entry -or -not $entry.Name) { continue }
    if ($DryRun) {
        Write-RestoreLog "[预览] 恢复启动项：$($entry.Path) -> $($entry.Name)" 'WARN'
        continue
    }
    if (-not $IsAdmin -and $entry.Path -like 'HKLM:*') { continue }
    try {
        if (-not (Test-Path -LiteralPath $entry.Path)) { New-Item -Path $entry.Path -Force | Out-Null }
        New-ItemProperty -LiteralPath $entry.Path -Name $entry.Name -Value $entry.Value -PropertyType $entry.Kind -Force | Out-Null
        Write-RestoreLog "已恢复启动项：$($entry.Name)" 'OK'
    } catch {
        Write-RestoreLog "恢复启动项 $($entry.Name) 失败：$($_.Exception.Message)" 'ERROR'
    }
}

foreach ($entry in @($Metadata.ServiceChanges)) {
    if (-not $entry -or -not $entry.Name) { continue }
    if ($DryRun) {
        Write-RestoreLog "[预览] 恢复服务：$($entry.Name) -> $($entry.OriginalStartType)，原状态 $($entry.OriginalStatus)" 'WARN'
        continue
    }
    if (-not $IsAdmin) { continue }
    try {
        $service = Get-Service -Name $entry.Name -ErrorAction Stop
        if ($entry.OriginalStartType -in @('Automatic','Manual','Disabled')) {
            Set-Service -Name $entry.Name -StartupType $entry.OriginalStartType -ErrorAction Stop
        }
        if ($entry.OriginalStatus -eq 'Running' -and $service.Status -ne 'Running') {
            Start-Service -Name $entry.Name -ErrorAction Stop
        }
        Write-RestoreLog "已恢复服务：$($entry.Name)" 'OK'
    } catch {
        Write-RestoreLog "恢复服务 $($entry.Name) 跳过：$($_.Exception.Message)" 'WARN'
    }
}

if ($Metadata.PSObject.Properties['DriverChanges']) {
    foreach ($drv in @($Metadata.DriverChanges)) {
        if (-not $drv -or -not $drv.Name) { continue }
        if ($DryRun) {
            Write-RestoreLog "[预览] 恢复内核驱动：$($drv.Name) -> Start=$($drv.OriginalStart)" 'WARN'
            continue
        }
        if (-not $IsAdmin) { continue }
        $scStart = switch ($drv.OriginalStart) {
            0 { 'boot' }
            1 { 'system' }
            2 { 'auto' }
            3 { 'demand' }
            4 { 'disabled' }
            default { $null }
        }
        if ($scStart) {
            & sc.exe config $drv.Name start= $scStart 2>$null | Out-Null
        }
        if ($drv.OriginalState -eq 'Running') {
            & sc.exe start $drv.Name 2>$null | Out-Null
        }
        Write-RestoreLog "已恢复内核驱动：$($drv.Name) ($scStart)" 'OK'
    }
}

if ($Metadata.PSObject.Properties['VbsChanges'] -and $null -ne $Metadata.VbsChanges) {
    $vbs = $Metadata.VbsChanges
    if ($DryRun) {
        Write-RestoreLog "[预览] 恢复 VBS 与 Hyper-V 自启 ($($vbs.OldHypervisorLaunchType))" 'WARN'
    } elseif ($IsAdmin) {
        $dgPath = 'HKLM:\SYSTEM\CurrentControlSet\Control\DeviceGuard'
        $hvciPath = 'HKLM:\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity'
        if ($null -ne $vbs.OldEnableVbs) {
            Set-ItemProperty -LiteralPath $dgPath -Name 'EnableVirtualizationBasedSecurity' -Value ([int]$vbs.OldEnableVbs) -Type DWord -Force
        }
        if ($null -ne $vbs.OldHvciEnabled -and (Test-Path -LiteralPath $hvciPath)) {
            Set-ItemProperty -LiteralPath $hvciPath -Name 'Enabled' -Value ([int]$vbs.OldHvciEnabled) -Type DWord -Force
        }
        if ($vbs.OldHypervisorLaunchType) {
            & bcdedit.exe /set hypervisorlaunchtype $vbs.OldHypervisorLaunchType | Out-Null
        }
        Write-RestoreLog '已恢复 VBS 与 Hyper-V 启动配置（重启生效）。' 'OK'
    }
}

foreach ($entry in @($Metadata.TaskChanges)) {
    if (-not $entry -or -not $entry.TaskName) { continue }
    if ($DryRun) {
        Write-RestoreLog "[预览] 恢复计划任务：$($entry.TaskPath)$($entry.TaskName)" 'WARN'
        continue
    }
    if (-not $IsAdmin) { continue }
    try {
        if ($entry.XmlFile -and (Test-Path -LiteralPath $entry.XmlFile)) {
            $xml = Get-Content -LiteralPath $entry.XmlFile -Raw -Encoding UTF8
            Register-ScheduledTask -TaskName $entry.TaskName -TaskPath $entry.TaskPath -Xml $xml -Force | Out-Null
            Write-RestoreLog "已恢复计划任务：$($entry.TaskPath)$($entry.TaskName)" 'OK'
        }
    } catch {
        Write-RestoreLog "恢复计划任务 $($entry.TaskName) 失败：$($_.Exception.Message)" 'ERROR'
    }
}

if ($Metadata.PowerPlanBefore -and $Metadata.PowerPlanBefore.Guid) {
    if (-not $DryRun) {
        & powercfg.exe /setactive $Metadata.PowerPlanBefore.Guid | Out-Null
        Write-RestoreLog "已恢复电源方案：$($Metadata.PowerPlanBefore.Name)" 'OK'
    }
}

Write-Host ''
Write-Host '============================================================' -ForegroundColor Green
Write-Host ' 恢复完成' -ForegroundColor Green
Write-Host " 日志：$RestoreLog" -ForegroundColor Green
Write-Host '============================================================' -ForegroundColor Green
if (-not $DryRun -and -not $NonInteractive) { Read-Host '按 Enter 关闭' | Out-Null }
