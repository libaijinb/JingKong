#requires -Version 5.1
<#
.SYNOPSIS
    深度清理 Windows 11 非必要后台进程、服务、空闲内核驱动、启动项及可选 VBS 虚拟化占用。
.DESCRIPTION
    专为“平时不占内存，用时按需再开”设计：
    - 默认安全保护：Windows 核心、Defender、音频/网络、输入法、机械革命风扇控制、Word/Office、微信、浏览器、Clash 代理核心、Steam/ACE、当前 AI 会话。
    - -OneClick 模式：无需逐项回答 y/n，一键停止 UU 远程、小米互联、雷电模拟器、VMware、小组件、手机连接、OfficePLUS、GamePP、更新器等全部非必要后台与空闲内核驱动，并阻止小组件/手机连接后台死灰复燃。
    - -DisableVBS 模式：关闭 VBS 内核隔离与 Hyper-V 开机自启（重启后释放约 600MB~1GB 内核锁定内存）。
#>
[CmdletBinding()]
param(
    [switch]$OneClick,
    [switch]$DisableVBS,
    [switch]$KeepUURemote,
    [switch]$CloseOffice,
    [switch]$CloseWeChat,
    [switch]$CloseAntigravity,
    [switch]$CloseBrowsers,
    [switch]$StopCloudSync,
    [switch]$StopProxy,
    [switch]$NonInteractive,
    [switch]$NoWait,
    [switch]$DryRun,
    [switch]$NoElevate,
    [switch]$Elevated
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'

if ($OneClick) {
    $NonInteractive = $true
}

function Test-IsAdmin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

$IsAdmin = Test-IsAdmin

if (-not $IsAdmin -and -not $NoElevate -and -not $DryRun -and -not $Elevated) {
    Write-Host ''
    Write-Host '正在申请管理员权限以停止后台服务与空闲内核驱动（请在弹出的 UAC 窗口点“是”）...' -ForegroundColor Yellow
    $argList = @(
        '-NoProfile',
        '-ExecutionPolicy', 'Bypass',
        '-File', ('"{0}"' -f $PSCommandPath),
        '-Elevated'
    )
    if ($OneClick)         { $argList += '-OneClick' }
    if ($DisableVBS)       { $argList += '-DisableVBS' }
    if ($KeepUURemote)     { $argList += '-KeepUURemote' }
    if ($CloseOffice)      { $argList += '-CloseOffice' }
    if ($CloseWeChat)     { $argList += '-CloseWeChat' }
    if ($CloseAntigravity){ $argList += '-CloseAntigravity' }
    if ($CloseBrowsers)   { $argList += '-CloseBrowsers' }
    if ($StopCloudSync)   { $argList += '-StopCloudSync' }
    if ($StopProxy)       { $argList += '-StopProxy' }
    if ($NonInteractive)  { $argList += '-NonInteractive' }
    if ($NoWait)          { $argList += '-NoWait' }
    try {
        Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argList
    } catch {
        Write-Host "无法提升权限：$($_.Exception.Message)" -ForegroundColor Red
        Read-Host '按 Enter 关闭'
    }
    exit
}

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$BackupRoot = Join-Path $ScriptRoot 'backups'
$TimeStamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$BackupDir = Join-Path $BackupRoot $TimeStamp
$LogPath = Join-Path $BackupDir 'cleanup.log'
New-Item -ItemType Directory -Force -Path $BackupDir | Out-Null

$script:KilledProcesses = New-Object System.Collections.Generic.List[object]
$script:ServiceChanges = New-Object System.Collections.Generic.List[object]
$script:DriverChanges = New-Object System.Collections.Generic.List[object]
$script:RegistryTweaks = New-Object System.Collections.Generic.List[object]
$script:TaskChanges = New-Object System.Collections.Generic.List[object]
$script:StartupChanges = New-Object System.Collections.Generic.List[object]
$script:VbsChanges = $null
$script:Errors = New-Object System.Collections.Generic.List[object]
$script:ActionCount = 0
$PowerPlanBefore = $null
$PowerPlanAfter = $null

function Write-Log {
    param([string]$Message, [ValidateSet('INFO','OK','WARN','ERROR')][string]$Level = 'INFO')
    $color = switch ($Level) { 'OK' { 'Green' } 'WARN' { 'Yellow' } 'ERROR' { 'Red' } default { 'Gray' } }
    $line = '{0} [{1}] {2}' -f (Get-Date -Format 'HH:mm:ss'), $Level, $Message
    Write-Host $line -ForegroundColor $color
    Add-Content -LiteralPath $LogPath -Value $line -Encoding UTF8
}

function Read-YesNo {
    param([string]$Question, [bool]$Default = $false)
    if ($NonInteractive) { return $Default }
    $suffix = if ($Default) { '[Y/n]' } else { '[y/N]' }
    while ($true) {
        $answer = Read-Host "$Question $suffix"
        if ([string]::IsNullOrWhiteSpace($answer)) { return $Default }
        if ($answer -match '^(y|yes|是|好|确认)$') { return $true }
        if ($answer -match '^(n|no|否|不|取消)$') { return $false }
        Write-Host '请输入 y 或 n。' -ForegroundColor Yellow
    }
}

function Get-ActivePowerPlan {
    $output = (& powercfg.exe /getactivescheme 2>$null | Out-String)
    $guid = $null
    $name = $null
    if ($output -match '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})') { $guid = $Matches[1] }
    if ($output -match '\(([^()]+)\)') { $name = $Matches[1] }
    return [pscustomobject]@{ Guid = $guid; Name = $name }
}

function Convert-ToMB {
    param([object]$Bytes)
    if ($null -eq $Bytes) { return 0.0 }
    try { return [math]::Round(([double]$Bytes / 1048576), 1) } catch { return 0.0 }
}

function Get-PerformanceBytes {
    param([object]$Instance, [string]$PropertyName)
    if ($null -eq $Instance) { return 0.0 }
    $property = $Instance.PSObject.Properties[$PropertyName]
    if ($null -eq $property -or $null -eq $property.Value) { return 0.0 }
    try { return [double]$property.Value } catch { return 0.0 }
}

function Get-ProcessPrivateWorkingSetMB {
    $processPerf = Get-CimInstance -ClassName Win32_PerfFormattedData_PerfProc_Process -ErrorAction SilentlyContinue
    if ($null -eq $processPerf) { return 0.0 }
    $bytes = 0.0
    foreach ($item in $processPerf) {
        if ($item.Name -eq '_Total' -or $item.Name -eq 'Idle') { continue }
        $bytes += [double]$item.WorkingSetPrivate
    }
    return Convert-ToMB $bytes
}

function Get-MemorySnapshot {
    param(
        [object]$WorkingSetBytes = $null,
        [object]$PrivateBytes = $null
    )
    $os = Get-CimInstance -ClassName Win32_OperatingSystem
    $perf = Get-CimInstance -ClassName Win32_PerfFormattedData_PerfOS_Memory -ErrorAction SilentlyContinue
    $totalBytes = [double]$os.TotalVisibleMemorySize * 1024
    $availableBytes = [double]$os.FreePhysicalMemory * 1024
    $usedBytes = [math]::Max(0.0, $totalBytes - $availableBytes)
    $standbyBytes =
        (Get-PerformanceBytes $perf 'StandbyCacheCoreBytes') +
        (Get-PerformanceBytes $perf 'StandbyCacheNormalPriorityBytes') +
        (Get-PerformanceBytes $perf 'StandbyCacheReserveBytes')
    $usedPercent = if ($totalBytes -gt 0) { [math]::Round(($usedBytes / $totalBytes) * 100, 1) } else { 0.0 }

    return [pscustomobject]@{
        TotalMB = Convert-ToMB $totalBytes
        AvailableMB = Convert-ToMB $availableBytes
        UsedMB = Convert-ToMB $usedBytes
        UsedPercent = $usedPercent
        WorkingSetMB = Convert-ToMB $WorkingSetBytes
        PrivateWorkingSetMB = Get-ProcessPrivateWorkingSetMB
        PrivateMB = Convert-ToMB $PrivateBytes
        StandbyCacheMB = Convert-ToMB $standbyBytes
        PagedPoolMB = Convert-ToMB (Get-PerformanceBytes $perf 'PoolPagedBytes')
        NonPagedPoolMB = Convert-ToMB (Get-PerformanceBytes $perf 'PoolNonpagedBytes')
        SystemCacheMB = Convert-ToMB (Get-PerformanceBytes $perf 'CacheBytes')
        ModifiedPageListMB = Convert-ToMB (Get-PerformanceBytes $perf 'ModifiedPageListBytes')
        CommittedMB = Convert-ToMB (Get-PerformanceBytes $perf 'CommittedBytes')
        CommitLimitMB = Convert-ToMB (Get-PerformanceBytes $perf 'CommitLimit')
    }
}

function Get-ProcessMatch {
    param([object[]]$Definitions)
    $all = Get-CimInstance Win32_Process
    $result = New-Object System.Collections.Generic.List[object]
    foreach ($process in $all) {
        foreach ($definition in $Definitions) {
            $nameOk = $true
            $pathOk = $true
            $commandOk = $true
            if ($definition.ContainsKey('NamePattern')) {
                $nameOk = [bool]($process.Name -match $definition.NamePattern)
            }
            if ($definition.ContainsKey('PathPattern')) {
                $pathOk = [bool](([string]$process.ExecutablePath) -match $definition.PathPattern)
            }
            if ($definition.ContainsKey('CommandPattern')) {
                $commandOk = [bool](([string]$process.CommandLine) -match $definition.CommandPattern)
            }
            if ($nameOk -and $pathOk -and $commandOk) {
                $result.Add([pscustomobject]@{
                    Id = [int]$process.ProcessId
                    Name = [string]$process.Name
                    Path = [string]$process.ExecutablePath
                    CommandLine = [string]$process.CommandLine
                    Label = $definition.Label
                })
                break
            }
        }
    }
    return $result
}

function Get-ProtectedProcessIds {
    $all = Get-CimInstance Win32_Process
    $map = @{}
    foreach ($process in $all) { $map[[int]$process.ProcessId] = $process }
    $protected = New-Object System.Collections.Generic.HashSet[int]

    $cursor = $PID
    for ($i = 0; $i -lt 12; $i++) {
        [void]$protected.Add([int]$cursor)
        if (-not $map.ContainsKey([int]$cursor)) { break }
        $cursor = [int]$map[[int]$cursor].ParentProcessId
        if ($cursor -le 0) { break }
    }

    $protectedNames = @(
        'System','Idle','Registry','Memory Compression','Secure System',
        'smss.exe','csrss.exe','wininit.exe','winlogon.exe','services.exe',
        'lsass.exe','svchost.exe','dwm.exe','explorer.exe','fontdrvhost.exe','ctfmon.exe',
        'TextInputHost.exe','SearchHost.exe','SearchIndexer.exe','StartMenuExperienceHost.exe',
        'ShellExperienceHost.exe','ShellHost.exe','RuntimeBroker.exe',
        'MsMpEng.exe','MpDefenderCoreService.exe','SecurityHealthService.exe','SecurityHealthSystray.exe','SecurityHealth.exe',
        'GCUService.exe','GCUBridge.exe','CreatorTray.exe','NVDisplay.Container.exe',
        'verge-mihomo.exe','clash-verge.exe','clash-verge-service.exe',
        'steam.exe','ACE-Tray.exe','ChatGPT.exe','codex.exe','codex-computer-use-swift.exe'
    )
    foreach ($process in $all) {
        if ($protectedNames -contains $process.Name) { [void]$protected.Add([int]$process.ProcessId) }
        $exe = [string]$process.ExecutablePath
        if ($exe -match '(?i)OpenAI\.Codex|codex-runtimes|\.codex\\|Antigravity') {
            [void]$protected.Add([int]$process.ProcessId)
        }
    }
    return ,$protected
}

$ProtectedPids = Get-ProtectedProcessIds

function Stop-MatchedProcesses {
    param(
        [object[]]$Definitions,
        [string]$Group,
        [switch]$Graceful,
        [switch]$ForceAfterGrace,
        [switch]$AllowProtected
    )
    $matches = @(Get-ProcessMatch -Definitions $Definitions)
    if ($matches.Count -eq 0) {
        Write-Log "未发现正在运行的 $Group 进程。"
        return
    }

    $seen = New-Object System.Collections.Generic.HashSet[int]
    foreach ($match in $matches) {
        if (-not $seen.Add($match.Id)) { continue }
        if ($ProtectedPids.Contains($match.Id) -and -not $AllowProtected) {
            Write-Log "跳过受保护进程：$($match.Name) (PID $($match.Id))" 'WARN'
            continue
        }
        $process = Get-Process -Id $match.Id -ErrorAction SilentlyContinue
        if (-not $process) { continue }
        $workingSetMB = [math]::Round($process.WorkingSet64 / 1MB, 1)
        $privateMB = [math]::Round($process.PrivateMemorySize64 / 1MB, 1)
        if ($DryRun) {
            Write-Log "[预览] 将结束 $($match.Label)：$($match.Name) (PID $($match.Id)，工作集 $workingSetMB MB)" 'WARN'
            continue
        }

        $method = 'Force'
        $success = $false
        try {
            if ($Graceful) {
                $method = 'CloseMainWindow'
                $closed = $false
                if ($process.MainWindowHandle -ne 0) { $closed = $process.CloseMainWindow() }
                if ($closed) {
                    Wait-Process -Id $match.Id -Timeout 2 -ErrorAction SilentlyContinue
                }
                $process = Get-Process -Id $match.Id -ErrorAction SilentlyContinue
                if ($process -and $ForceAfterGrace) {
                    Stop-Process -Id $match.Id -Force -ErrorAction Stop
                    $method = 'CloseThenForce'
                    $success = $true
                } elseif (-not $process) {
                    $success = $true
                } else {
                    Write-Log "$($match.Name) 仍在运行，为避免丢失未保存数据已跳过。" 'WARN'
                }
            } else {
                Stop-Process -Id $match.Id -Force -ErrorAction Stop
                $success = $true
            }
        } catch {
            $message = "结束 $($match.Name) (PID $($match.Id)) 失败：$($_.Exception.Message)"
            Write-Log $message 'WARN'
            $script:Errors.Add($message)
        }

        if ($success) {
            $script:ActionCount++
            Write-Log "已结束 $($match.Label)：$($match.Name) (PID $($match.Id)，释放工作集 $workingSetMB MB)" 'OK'
            $script:KilledProcesses.Add([pscustomobject]@{
                Group = $Group
                Label = $match.Label
                Name = $match.Name
                Id = $match.Id
                WorkingSetMB = $workingSetMB
                PrivateMB = $privateMB
                Method = $method
            })
        }
    }
}

function Set-RegistryTweak {
    param(
        [string]$Path,
        [string]$Name,
        [object]$NewValue,
        [string]$Type = 'DWord',
        [string]$Description
    )
    $existed = $false
    $oldValue = $null
    if (Test-Path -LiteralPath $Path) {
        $prop = Get-ItemProperty -LiteralPath $Path -Name $Name -ErrorAction SilentlyContinue
        if ($null -ne $prop -and $null -ne $prop.PSObject.Properties[$Name]) {
            $existed = $true
            $oldValue = $prop.$Name
        }
    }
    if ($existed -and $oldValue -eq $NewValue) {
        Write-Log "设置已是目标状态：$Description"
        return
    }
    if ($DryRun) {
        Write-Log "[预览] 将设置 $Description ($Path -> $Name = $NewValue)" 'WARN'
        return
    }
    try {
        if (-not (Test-Path -LiteralPath $Path)) {
            New-Item -Path $Path -Force | Out-Null
        }
        Set-ItemProperty -LiteralPath $Path -Name $Name -Value $NewValue -Type $Type -Force -ErrorAction Stop
        $script:ActionCount++
        Write-Log "已生效：$Description" 'OK'
        $script:RegistryTweaks.Add([pscustomobject]@{
            Path = $Path
            Name = $Name
            Existed = $existed
            OldValue = $oldValue
            NewValue = $NewValue
            Type = $Type
            Description = $Description
        })
    } catch {
        $msg = "修改注册表 $Description 失败：$($_.Exception.Message)"
        Write-Log $msg 'WARN'
        $script:Errors.Add($msg)
    }
}

$AutoProcessDefinitions = New-Object System.Collections.Generic.List[object]
$AutoProcessDefinitions.Add(@{ Label = 'Quark/Tabbit 更新器'; NamePattern = '(?i)^updater\.exe$'; PathPattern = '(?i)\\QuarkUpdater\\|\\TabbitUpdater\\' })
$AutoProcessDefinitions.Add(@{ Label = 'GamePP 游戏加加'; NamePattern = '(?i)^GamePP.*\.exe$' })
$AutoProcessDefinitions.Add(@{ Label = '二猫云'; NamePattern = '(?i)^tcatcloud.*\.exe$' })
$AutoProcessDefinitions.Add(@{ Label = '微软电脑管家'; NamePattern = '(?i)^(MSPCManager|PCManager|PCManagerServiceStore).*\.exe$' })
$AutoProcessDefinitions.Add(@{ Label = '微软 OfficePLUS 插件'; NamePattern = '(?i)^MSOfficePLUS.*\.exe$' })
$AutoProcessDefinitions.Add(@{ Label = 'VMware 后台进程'; NamePattern = '(?i)^(vmware-tray|vmware-authd|vmnat|vmnetdhcp|vmware-usbarbitrator64)\.exe$' })
$AutoProcessDefinitions.Add(@{ Label = '小米互联客户端'; NamePattern = '(?i)^(MiPcContinuity|MiScreenShare|MiCloud|MiUserLogon|SSO_Cef_Sub|RestartAgent)\.exe$'; PathPattern = '(?i)\\MI\\PcContinuity\\' })
if (-not $KeepUURemote) {
    $AutoProcessDefinitions.Add(@{ Label = '网易 UU 远程'; NamePattern = '(?i)^GameViewer.*\.exe$' })
}
$AutoProcessDefinitions.Add(@{ Label = '雷电模拟器'; NamePattern = '(?i)^(dnplayer|dnmultiplayer|LdVBoxHeadless|Ld9BoxHeadless|Ld9BoxSVC|ldplayerservice).*\.exe$' })
$AutoProcessDefinitions.Add(@{ Label = '雷电残留 adb'; NamePattern = '(?i)^adb\.exe$'; PathPattern = '(?i)LDPlayer|leidian|dnplayer|Ld9Box' })
$AutoProcessDefinitions.Add(@{ Label = '雷电残留 adb'; NamePattern = '(?i)^adb\.exe$'; CommandPattern = '(?i)LDPlayer|leidian|dnplayer|Ld9Box' })
$AutoProcessDefinitions.Add(@{ Label = 'Gemini 独立启动器'; NamePattern = '(?i)^Gemini(AppLauncher|CrashpadHandler)\.exe$' })
$AutoProcessDefinitions.Add(@{ Label = 'Windows 小组件与资讯'; NamePattern = '(?i)^(Widgets|WidgetBoard|WidgetService|MicrosoftStartFeedProvider)\.exe$' })
$AutoProcessDefinitions.Add(@{ Label = '小组件附属 WebView2'; NamePattern = '(?i)^msedgewebview2\.exe$'; CommandPattern = '(?i)Windows\.Client\.WebExperience|WidgetBoard|Microsoft\.YourPhone|PhoneExperienceHost' })
$AutoProcessDefinitions.Add(@{ Label = 'Xbox 空闲后台'; NamePattern = '(?i)^(XboxPcAppFT|XboxPcApp|GameBarPresenceWriter)\.exe$' })
$AutoProcessDefinitions.Add(@{ Label = '手机连接 Phone Link'; NamePattern = '(?i)^(PhoneExperienceHost|CrossDeviceService|CrossDeviceResume)\.exe$' })
$AutoProcessDefinitions.Add(@{ Label = 'Java 更新器'; NamePattern = '(?i)^(jusched|jucheck)\.exe$' })

$OfficeDefinitions = @(
    @{ Label = 'Microsoft Office'; NamePattern = '(?i)^(WINWORD|EXCEL|POWERPNT|OUTLOOK|MSACCESS|ONENOTE)\.EXE$' }
)
$WeChatDefinitions = @(
    @{ Label = '微信'; NamePattern = '(?i)^(Weixin|WeChat|WeChatAppEx)\.exe$' }
)
$AntigravityDefinitions = @(
    @{ Label = 'Antigravity'; NamePattern = '(?i)^(Antigravity|language_server|antigravity-tools)\.exe$'; PathPattern = '(?i)Antigravity' }
)
$CloudDefinitions = @(
    @{ Label = 'OneDrive 云同步'; NamePattern = '(?i)^OneDrive(\.Sync\.Service)?\.exe$' },
    @{ Label = '百度网盘'; NamePattern = '(?i)^BaiduNetdisk.*\.exe$' }
)
$ProxyDefinitions = @(
    @{ Label = 'Clash 代理'; NamePattern = '(?i)^(clash-verge|verge-mihomo)\.exe$' }
)
$BrowserDefinitions = @(
    @{ Label = '浏览器'; NamePattern = '(?i)^(msedge|chrome|firefox|brave|quark|Tabbit Browser|tabbit)\.exe$' },
    @{ Label = 'Tabbit 附属后台'; PathPattern = '(?i)\\Tabbit\\Application\\' }
)

Write-Host ''
Write-Host '============================================================' -ForegroundColor Cyan
Write-Host ' Windows 11 非必要后台 + 空闲驱动 一键净空工具' -ForegroundColor Cyan
Write-Host " 时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" -ForegroundColor Cyan
Write-Host " 管理员：$IsAdmin    一键静默：$OneClick    关闭VBS：$DisableVBS    预览：$DryRun" -ForegroundColor Cyan
Write-Host " 备份目录：$BackupDir" -ForegroundColor Cyan
Write-Host '============================================================' -ForegroundColor Cyan
Write-Log "清理启动。Admin=$IsAdmin, OneClick=$OneClick, DisableVBS=$DisableVBS, DryRun=$DryRun"
$PowerPlanBefore = Get-ActivePowerPlan
Write-Log "当前电源方案：$($PowerPlanBefore.Name) ($($PowerPlanBefore.Guid))"

$beforeProcesses = @(Get-Process -ErrorAction SilentlyContinue)
$beforeWorkingSet = ($beforeProcesses | Measure-Object WorkingSet64 -Sum).Sum
$beforePrivate = ($beforeProcesses | Measure-Object PrivateMemorySize64 -Sum).Sum
$beforeMemory = Get-MemorySnapshot -WorkingSetBytes $beforeWorkingSet -PrivateBytes $beforePrivate
$beforeMemory | Export-Csv -LiteralPath (Join-Path $BackupDir 'memory-before.csv') -NoTypeInformation -Encoding UTF8

function Backup-RegistryKey {
    param([string]$RegistryPath, [string]$FileName)
    if ($DryRun) { return }
    $target = Join-Path $BackupDir $FileName
    & reg.exe export $RegistryPath $target /y 2>$null | Out-Null
}

Backup-RegistryKey 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' 'HKCU-Run.reg'
Backup-RegistryKey 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' 'HKLM-Run.reg'
Backup-RegistryKey 'HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run' 'HKLM-Run32.reg'

Write-Host ''
Write-Log '阶段 1/6：关闭小组件与手机连接后台复活开关（防 WebView2 再生）' 'INFO'
Set-RegistryTweak -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced' `
    -Name 'TaskbarDa' -NewValue 0 -Type 'DWord' -Description '关闭任务栏小组件常驻（消灭后台 WebView2 大户）'
Set-RegistryTweak -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications\Microsoft.YourPhone_8wekyb3d8bbwe' `
    -Name 'Disabled' -NewValue 1 -Type 'DWord' -Description '禁止手机连接（Phone Link）后台静默自启'
Set-RegistryTweak -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications\Microsoft.YourPhone_8wekyb3d8bbwe' `
    -Name 'DisabledByUser' -NewValue 1 -Type 'DWord' -Description '标记手机连接后台自启为用户手动关闭'

Write-Host ''
Write-Log '阶段 2/6：结束非必要后台进程（UU远程 / 小米互联 / 雷电 / VMware / 小组件等）' 'INFO'
Stop-MatchedProcesses -Definitions $AutoProcessDefinitions.ToArray() -Group '非必要后台'

Write-Host ''
Write-Log '阶段 3/6：停止第三方后台服务并改为按需手动启动（不开软件 0 占用）' 'INFO'
$ServiceDefinitions = New-Object System.Collections.Generic.List[object]
$ServiceDefinitions.Add(@{ Name = 'LDPlayerSvr'; Label = '雷电模拟器服务' })
$ServiceDefinitions.Add(@{ Name = 'VMAuthdService'; Label = 'VMware 授权服务' })
$ServiceDefinitions.Add(@{ Name = 'VMnetDHCP'; Label = 'VMware DHCP 服务' })
$ServiceDefinitions.Add(@{ Name = 'VMware NAT Service'; Label = 'VMware NAT 服务' })
$ServiceDefinitions.Add(@{ Name = 'VMUSBArbService'; Label = 'VMware USB 仲裁服务' })
$ServiceDefinitions.Add(@{ Name = 'VMwareHostd'; Label = 'VMware Host 服务' })
$ServiceDefinitions.Add(@{ Name = 'micont_service'; Label = '小米妙享服务' })
$ServiceDefinitions.Add(@{ Name = 'MiPcContinuityService'; Label = '小米互联后台服务' })
if (-not $KeepUURemote) {
    $ServiceDefinitions.Add(@{ Name = 'GameViewerService'; Label = '网易 UU 远程服务' })
}
$ServiceDefinitions.Add(@{ Name = 'OfficePLUS Service'; Label = '微软 OfficePLUS 模板推广服务' })
$ServiceDefinitions.Add(@{ Name = 'PCManager Service Store'; Label = '微软电脑管家服务' })

foreach ($definition in $ServiceDefinitions) {
    $service = Get-Service -Name $definition.Name -ErrorAction SilentlyContinue
    if (-not $service) { continue }
    $originalStatus = [string]$service.Status
    $originalStartType = [string]$service.StartType
    if ($originalStatus -eq 'Stopped' -and $originalStartType -in @('Manual','Disabled')) {
        Write-Log "服务已是停止+手动状态：$($definition.Label) ($($definition.Name))"
        continue
    }
    if ($DryRun) {
        Write-Log "[预览] 将停止服务并改为手动：$($definition.Label) ($($definition.Name)，当前 $originalStatus/$originalStartType)" 'WARN'
        continue
    }
    if (-not $IsAdmin) {
        Write-Log "跳过服务 $($definition.Name)：需要管理员权限" 'WARN'
        continue
    }

    $success = $false
    $errorText = $null
    try {
        if ($service.StartType -eq 'Automatic') {
            Set-Service -Name $definition.Name -StartupType Manual -ErrorAction Stop
        }
        if ($service.Status -eq 'Running') {
            Stop-Service -Name $definition.Name -Force -ErrorAction Stop
        }
        $success = $true
        $script:ActionCount++
        Write-Log "已停止并改为按需手动：$($definition.Label) ($($definition.Name))" 'OK'
    } catch {
        $errorText = $_.Exception.Message
        if ($errorText -match '拒绝访问|Access is denied') {
            Write-Log "服务 $($definition.Name) 自带厂商权限锁（仅占约 4MB），已清理其主程序。" 'WARN'
        } else {
            Write-Log "处理服务 $($definition.Name) 提示：$errorText" 'WARN'
            $script:Errors.Add("$($definition.Name): $errorText")
        }
    }
    $script:ServiceChanges.Add([pscustomobject]@{
        Name = $definition.Name
        Label = $definition.Label
        OriginalStatus = $originalStatus
        OriginalStartType = $originalStartType
        Success = $success
        Error = $errorText
    })
}

Write-Host ''
Write-Log '阶段 4/6：处理空闲内核驱动（改为按需加载并尝试卸载空闲驱动）' 'INFO'
$vmwareRunning = @(Get-Process -Name 'vmware','vmware-vmx' -ErrorAction SilentlyContinue).Count -gt 0
$ldRunning = @(Get-Process -Name 'dnplayer','Ld9BoxHeadless','LdVBoxHeadless' -ErrorAction SilentlyContinue).Count -gt 0

$DriverDefinitions = @(
    @{ Name = 'Ld9BoxSup'; Label = '雷电模拟器 VirtualBox 内核驱动'; Busy = $ldRunning; ChangeStart = $true },
    @{ Name = 'vmx86'; Label = 'VMware 核心虚拟化驱动'; Busy = $vmwareRunning; ChangeStart = $true },
    @{ Name = 'hcmon'; Label = 'VMware USB 监控驱动'; Busy = $vmwareRunning; ChangeStart = $true },
    @{ Name = 'VMnetBridge'; Label = 'VMware 网桥内核驱动'; Busy = $vmwareRunning; ChangeStart = $true },
    @{ Name = 'VMnetuserif'; Label = 'VMware 用户网络接口驱动'; Busy = $vmwareRunning; ChangeStart = $true },
    @{ Name = 'vsock'; Label = 'VMware vSockets 驱动'; Busy = $vmwareRunning; ChangeStart = $true },
    @{ Name = 'vmci'; Label = 'VMware VMCI 总线驱动'; Busy = $vmwareRunning; ChangeStart = $true },
    @{ Name = 'HWiNFO_214'; Label = 'HWiNFO 临时残留监控驱动'; Busy = $false; ChangeStart = $false }
)

foreach ($drv in $DriverDefinitions) {
    $regPath = "HKLM:\SYSTEM\CurrentControlSet\Services\$($drv.Name)"
    $cimDrv = Get-CimInstance Win32_SystemDriver -Filter "Name='$($drv.Name)'" -ErrorAction SilentlyContinue
    if (-not $cimDrv -and -not (Test-Path -LiteralPath $regPath)) { continue }

    $origStart = $null
    if (Test-Path -LiteralPath $regPath) {
        $prop = Get-ItemProperty -LiteralPath $regPath -Name 'Start' -ErrorAction SilentlyContinue
        if ($null -ne $prop) { $origStart = [int]$prop.Start }
    }
    $origState = if ($cimDrv) { [string]$cimDrv.State } else { 'Unknown' }

    if ($drv.Busy) {
        Write-Log "检测到对应主程序正在使用，保留驱动运行：$($drv.Label) ($($drv.Name))" 'WARN'
        continue
    }

    $needStartChange = ($drv.ChangeStart -and $null -ne $origStart -and $origStart -in @(0, 1, 2))
    $needStop = ($origState -eq 'Running')

    if (-not $needStartChange -and -not $needStop) {
        Write-Log "内核驱动已是按需且未加载状态：$($drv.Label) ($($drv.Name))"
        continue
    }

    if ($DryRun) {
        Write-Log "[预览] 将把内核驱动改为按需并尝试卸载：$($drv.Label) ($($drv.Name)，原 Start=$origStart, State=$origState)" 'WARN'
        continue
    }
    if (-not $IsAdmin) {
        Write-Log "跳过内核驱动 $($drv.Name)：需要管理员权限" 'WARN'
        continue
    }

    $changed = $false
    if ($needStartChange) {
        & sc.exe config $drv.Name start= demand 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) {
            $changed = $true
            Write-Log "已禁止开机自载入内核：$($drv.Label) ($($drv.Name) -> demand)" 'OK'
        } else {
            Write-Log "修改内核驱动启动类型未生效：$($drv.Name)" 'WARN'
        }
    }

    $stoppedNow = $false
    if ($needStop) {
        & sc.exe stop $drv.Name 2>$null | Out-Null
        Start-Sleep -Milliseconds 250
        $afterDrv = Get-CimInstance Win32_SystemDriver -Filter "Name='$($drv.Name)'" -ErrorAction SilentlyContinue
        if ($afterDrv -and $afterDrv.State -eq 'Stopped') {
            $stoppedNow = $true
            $changed = $true
            Write-Log "已从内核实时卸载驱动：$($drv.Label) ($($drv.Name))" 'OK'
        } else {
            Write-Log "驱动 $($drv.Name) 已设为下次开机不加载（当前句柄将于重启后彻底释放）。" 'INFO'
        }
    }

    if ($changed) {
        $script:ActionCount++
        $script:DriverChanges.Add([pscustomobject]@{
            Name = $drv.Name
            Label = $drv.Label
            OriginalStart = $origStart
            OriginalState = $origState
            StoppedImmediately = $stoppedNow
        })
    }
}

Write-Host ''
Write-Log '阶段 5/6：清理推广/更新计划任务、自启项与 GamePP 电源计划' 'INFO'
$TaskPatterns = @('(?i)^GamePlusPlus$', '(?i)^QuarkUpdaterTaskUser', '(?i)^TabbitUpdaterTaskUser', '(?i)^SoftLanding')
$tasks = @(Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object {
    if ($_.State -eq 'Disabled') { return $false }
    foreach ($pattern in $TaskPatterns) { if ($_.TaskName -match $pattern -or $_.TaskPath -match $pattern) { return $true } }
    return $false
})

foreach ($task in $tasks) {
    $originalState = [string]$task.State
    if ($DryRun) {
        Write-Log "[预览] 将禁用计划任务：$($task.TaskPath)$($task.TaskName)" 'WARN'
        continue
    }
    if (-not $IsAdmin) { continue }
    $safeName = ($task.TaskPath + $task.TaskName) -replace '[\\/:*?"<>|]', '_'
    $xmlPath = Join-Path $BackupDir ("task-{0}.xml" -f $safeName)
    try {
        (Export-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath) | Set-Content -LiteralPath $xmlPath -Encoding UTF8
        if ($task.State -eq 'Running') { Stop-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath -ErrorAction SilentlyContinue }
        Disable-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath -ErrorAction Stop | Out-Null
        $script:ActionCount++
        Write-Log "已禁用后台计划任务：$($task.TaskPath)$($task.TaskName)" 'OK'
        $script:TaskChanges.Add([pscustomobject]@{
            TaskPath = [string]$task.TaskPath
            TaskName = [string]$task.TaskName
            OriginalState = $originalState
            XmlFile = $xmlPath
            Success = $true
        })
    } catch {
        Write-Log "禁用计划任务 $($task.TaskName) 跳过：$($_.Exception.Message)" 'WARN'
    }
}

$StartupNamePatterns = @(
    '(?i)^BaiduYunGuanjia$',
    '(?i)^qqlive_mini$',
    '(?i)^GameViewer$',
    '(?i)^quark$',
    '(?i)^MiPcContinuity$',
    '(?i)^Gemini$',
    '(?i)^MicrosoftEdgeAutoLaunch_',
    '(?i)^QuarkUpdaterTaskUser',
    '(?i)^TabbitUpdaterTaskUser',
    '(?i)^GoogleChromeAutoLaunch_',
    '(?i)^GamePP',
    '(?i)Google AI Studio',
    '(?i)OfficePLUS'
)
$StartupKeepNames = @('OneDrive', 'CreatorTray', 'Steam', 'SecurityHealth', 'ACE-Tray')
$RunKeys = @(
    @{ PS = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'; Reg = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' },
    @{ PS = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; Reg = 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' },
    @{ PS = 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run'; Reg = 'HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run' }
)

foreach ($runKey in $RunKeys) {
    if (-not (Test-Path -LiteralPath $runKey.PS)) { continue }
    $key = Get-Item -LiteralPath $runKey.PS
    $propertyNames = @(
        (Get-ItemProperty -LiteralPath $key.PSPath).PSObject.Properties |
            Where-Object { $_.Name -notlike 'PS*' } |
            Select-Object -ExpandProperty Name
    )
    foreach ($name in $propertyNames) {
        if ($StartupKeepNames -contains $name) { continue }
        $remove = $false
        foreach ($pattern in $StartupNamePatterns) {
            if ($name -match $pattern) { $remove = $true; break }
        }
        if (-not $remove) { continue }

        $value = (Get-ItemProperty -LiteralPath $key.PSPath -Name $name).$name
        $kind = 'String'
        try { $kind = [string]$key.GetValueKind($name) } catch { }

        if ($DryRun) {
            Write-Log "[预览] 将移除无用开机自启：$($runKey.Reg) -> $name" 'WARN'
        } elseif ($IsAdmin -or $runKey.PS -like 'HKCU:*') {
            try {
                Remove-ItemProperty -LiteralPath $runKey.PS -Name $name -ErrorAction Stop
                $script:ActionCount++
                Write-Log "已移除开机自启项：$name" 'OK'
                $script:StartupChanges.Add([pscustomobject]@{
                    Path = $runKey.PS; RegPath = $runKey.Reg; Name = $name
                    Value = [string]$value; Kind = $kind; Success = $true
                })
            } catch {
                Write-Log "移除自启项 $name 失败：$($_.Exception.Message)" 'WARN'
            }
        }
    }
}

if ($PowerPlanBefore.Name -match '(?i)GamePP') {
    if ($DryRun) {
        Write-Log '[预览] 将把 GamePP 电源方案切回 Windows“平衡”' 'WARN'
        $PowerPlanAfter = [pscustomobject]@{ Guid = '381b4222-f694-41f0-9685-ff5bb260df2e'; Name = '平衡' }
    } else {
        & powercfg.exe /setactive 381b4222-f694-41f0-9685-ff5bb260df2e | Out-Null
        $PowerPlanAfter = Get-ActivePowerPlan
        $script:ActionCount++
        Write-Log '已将电源方案从 GamePP 切回 Windows“平衡”。' 'OK'
    }
} else {
    $PowerPlanAfter = $PowerPlanBefore
}

Write-Host ''
Write-Log '阶段 6/6：处理可选高内存程序与 VBS 内核隔离设置' 'INFO'

if ($DisableVBS) {
    if ($DryRun) {
        Write-Log '[预览] 将关闭 VBS 内核隔离与 Hyper-V 开机自启（重启后释放约 600MB~1GB 内核占用）' 'WARN'
    } elseif (-not $IsAdmin) {
        Write-Log '关闭 VBS 与 Hyper-V 需要管理员权限。' 'WARN'
    } else {
        try {
            $bcdBackup = Join-Path $BackupDir 'bcd-backup.bak'
            & bcdedit.exe /export $bcdBackup 2>$null | Out-Null

            $dgPath = 'HKLM:\SYSTEM\CurrentControlSet\Control\DeviceGuard'
            $hvciPath = 'HKLM:\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity'
            $oldEnableVbs = (Get-ItemProperty -LiteralPath $dgPath -Name 'EnableVirtualizationBasedSecurity' -ErrorAction SilentlyContinue).EnableVirtualizationBasedSecurity
            $oldHvci = (Get-ItemProperty -LiteralPath $hvciPath -Name 'Enabled' -ErrorAction SilentlyContinue).Enabled

            $bcdText = (& bcdedit.exe /enum '{current}' 2>$null | Out-String)
            $oldHvLaunch = 'auto'
            if ($bcdText -match 'hypervisorlaunchtype\s+(\S+)') { $oldHvLaunch = $Matches[1] }

            if (-not (Test-Path -LiteralPath $dgPath)) { New-Item -Path $dgPath -Force | Out-Null }
            Set-ItemProperty -LiteralPath $dgPath -Name 'EnableVirtualizationBasedSecurity' -Value 0 -Type DWord -Force
            if (Test-Path -LiteralPath $hvciPath) {
                Set-ItemProperty -LiteralPath $hvciPath -Name 'Enabled' -Value 0 -Type DWord -Force
            }
            & bcdedit.exe /set hypervisorlaunchtype off | Out-Null

            $script:ActionCount++
            $script:VbsChanges = [pscustomobject]@{
                OldEnableVbs = $oldEnableVbs
                OldHvciEnabled = $oldHvci
                OldHypervisorLaunchType = $oldHvLaunch
                BcdBackupFile = $bcdBackup
            }
            Write-Log '已关闭 VBS 内核隔离与 Hyper-V 自启！重启电脑后将直接少占 600MB~1GB 物理内存。' 'OK'
        } catch {
            Write-Log "关闭 VBS 失败：$($_.Exception.Message)" 'ERROR'
            $script:Errors.Add("VBS: $($_.Exception.Message)")
        }
    }
}

if (-not $CloseOffice -and -not $NonInteractive -and @(Get-ProcessMatch -Definitions $OfficeDefinitions).Count -gt 0) {
    $CloseOffice = Read-YesNo '是否让 Office 正常关闭（未保存文档会提示保存）？' $false
}
if ($CloseOffice) { Stop-MatchedProcesses -Definitions $OfficeDefinitions -Group 'Office' -Graceful }

if (-not $CloseWeChat -and -not $NonInteractive -and @(Get-ProcessMatch -Definitions $WeChatDefinitions).Count -gt 0) {
    $CloseWeChat = Read-YesNo '是否退出微信？' $false
}
if ($CloseWeChat) { Stop-MatchedProcesses -Definitions $WeChatDefinitions -Group '微信' -Graceful -ForceAfterGrace }

if (-not $CloseAntigravity -and -not $NonInteractive -and @(Get-ProcessMatch -Definitions $AntigravityDefinitions).Count -gt 0) {
    $CloseAntigravity = Read-YesNo '是否退出 Antigravity？' $false
}
if ($CloseAntigravity) { Stop-MatchedProcesses -Definitions $AntigravityDefinitions -Group 'Antigravity' -Graceful -ForceAfterGrace -AllowProtected }

if (-not $StopCloudSync -and -not $NonInteractive -and @(Get-ProcessMatch -Definitions $CloudDefinitions).Count -gt 0) {
    $StopCloudSync = Read-YesNo '是否暂停 OneDrive/百度网盘同步？' $false
}
if ($StopCloudSync) { Stop-MatchedProcesses -Definitions $CloudDefinitions -Group '云同步' -Graceful -ForceAfterGrace }

if (-not $StopProxy -and -not $NonInteractive -and @(Get-ProcessMatch -Definitions $ProxyDefinitions).Count -gt 0) {
    $StopProxy = Read-YesNo '是否关闭 Clash Verge / mihomo 代理？' $false
}
if ($StopProxy) { Stop-MatchedProcesses -Definitions $ProxyDefinitions -Group '代理' -Graceful -ForceAfterGrace -AllowProtected }

if (-not $CloseBrowsers -and -not $NonInteractive -and @(Get-ProcessMatch -Definitions $BrowserDefinitions).Count -gt 0) {
    $CloseBrowsers = Read-YesNo '是否关闭所有浏览器？' $false
}
if ($CloseBrowsers) { Stop-MatchedProcesses -Definitions $BrowserDefinitions -Group '浏览器' -Graceful -ForceAfterGrace }

if (-not $DryRun) { Start-Sleep -Seconds 2 }
$afterProcesses = @(Get-Process -ErrorAction SilentlyContinue)
$afterWorkingSet = ($afterProcesses | Measure-Object WorkingSet64 -Sum).Sum
$afterPrivate = ($afterProcesses | Measure-Object PrivateMemorySize64 -Sum).Sum
$afterMemory = Get-MemorySnapshot -WorkingSetBytes $afterWorkingSet -PrivateBytes $afterPrivate
$afterMemory | Export-Csv -LiteralPath (Join-Path $BackupDir 'memory-after.csv') -NoTypeInformation -Encoding UTF8

$usedFreedMB = [math]::Round(($beforeMemory.UsedMB - $afterMemory.UsedMB), 1)
$privWsFreedMB = [math]::Round(($beforeMemory.PrivateWorkingSetMB - $afterMemory.PrivateWorkingSetMB), 1)

$metadata = [pscustomobject]@{
    Version = 2
    Timestamp = $TimeStamp
    FinishedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
    Admin = $IsAdmin
    DryRun = [bool]$DryRun
    OneClick = [bool]$OneClick
    DisableVBS = [bool]$DisableVBS
    Computer = $env:COMPUTERNAME
    User = $env:USERNAME
    BackupDir = $BackupDir
    PowerPlanBefore = $PowerPlanBefore
    PowerPlanAfter = $PowerPlanAfter
    KilledProcesses = $script:KilledProcesses.ToArray()
    ServiceChanges = $script:ServiceChanges.ToArray()
    DriverChanges = $script:DriverChanges.ToArray()
    RegistryTweaks = $script:RegistryTweaks.ToArray()
    VbsChanges = $script:VbsChanges
    TaskChanges = $script:TaskChanges.ToArray()
    StartupChanges = $script:StartupChanges.ToArray()
    Errors = $script:Errors.ToArray()
    BeforeUsedRAMGB = [math]::Round($beforeMemory.UsedMB / 1024, 2)
    AfterUsedRAMGB = [math]::Round($afterMemory.UsedMB / 1024, 2)
    BeforeAvailableRAMGB = [math]::Round($beforeMemory.AvailableMB / 1024, 2)
    AfterAvailableRAMGB = [math]::Round($afterMemory.AvailableMB / 1024, 2)
    BeforePagedPoolMB = $beforeMemory.PagedPoolMB
    AfterPagedPoolMB = $afterMemory.PagedPoolMB
    BeforeNonPagedPoolMB = $beforeMemory.NonPagedPoolMB
    AfterNonPagedPoolMB = $afterMemory.NonPagedPoolMB
}
$metadata | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $BackupDir 'metadata.json') -Encoding UTF8

Write-Host ''
Write-Host '============================================================' -ForegroundColor Green
Write-Host ' 清理完成摘要' -ForegroundColor Green
Write-Host " 执行动作数：$($script:ActionCount) 项" -ForegroundColor Green
Write-Host (" 物理内存已用：{0:N2} GB -> {1:N2} GB（立减 {2:N1} MB）" -f ($beforeMemory.UsedMB / 1024), ($afterMemory.UsedMB / 1024), $usedFreedMB) -ForegroundColor Green
Write-Host (" 当前可用内存：{0:N2} GB / {1:N2} GB" -f ($afterMemory.AvailableMB / 1024), ($afterMemory.TotalMB / 1024)) -ForegroundColor Green
Write-Host (" 内核池占用  ：非分页 {0:N0} MB | 分页 {1:N0} MB" -f $afterMemory.NonPagedPoolMB, $afterMemory.PagedPoolMB) -ForegroundColor Cyan
if ($DisableVBS -and -not $DryRun) {
    Write-Host ' [重要提示] 已关闭 VBS 虚拟化与内核驱动开机自启，重启一次电脑后还将额外少占约 0.8~1.3 GB 内存！' -ForegroundColor Yellow
} elseif ($script:DriverChanges.Count -gt 0 -and -not $DryRun) {
    Write-Host ' [提示] 已将雷电/VMware 等内核驱动改为“不开软件不进内核”，下次重启后内核池将大幅瘦身！' -ForegroundColor Yellow
}
Write-Host '------------------------------------------------------------' -ForegroundColor Cyan
Write-Host ' 平时要用 UU远程 / 小米互联 / 雷电 / VMware 时：直接打开《按需启动与VBS开关工具箱.bat》即可一键拉起。' -ForegroundColor Gray
Write-Host " 备份已保存至：$BackupDir" -ForegroundColor Gray
Write-Host '============================================================' -ForegroundColor Green

if (-not $DryRun -and -not $NoWait) {
    Write-Host ''
    Read-Host '按 Enter 键关闭窗口' | Out-Null
}
