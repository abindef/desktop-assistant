# ============================================================
# setup-wer-dumps.ps1
# 配置 WER LocalDumps，仅针对 DesktopAssistant.exe 抓取崩溃转储。
# 必须以管理员身份运行。
#
# 原理：Windows Error Reporting 在进程发生未处理异常 / 原生 AV /
# StackOverflow 时，会按此注册表配置自动写出 .dmp 文件。
# 只对 DesktopAssistant.exe 生效，不影响系统其他程序。
# ============================================================

$ErrorActionPreference = 'Stop'

$appData  = $env:APPDATA
$dumpDir  = Join-Path $appData 'DesktopAssistant\dumps'
$resultLog = Join-Path $appData 'DesktopAssistant\wer-dump-setup.log'

function Log([string]$msg) {
    $line = '[{0}] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $msg
    try { Add-Content -Path $resultLog -Value $line -Encoding UTF8 } catch { }
}

# 每次运行重写结果日志，便于确认本次执行结果
if (Test-Path $resultLog) { Remove-Item $resultLog -Force -ErrorAction SilentlyContinue }

# 1) 管理员权限检查
$principal = New-Object Security.Principal.WindowsPrincipal(
    [Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Log 'ERROR: NOT_ADMIN - 请以管理员身份运行本脚本'
    Write-Host 'ERROR: 请以管理员身份运行（右键 PowerShell -> 以管理员身份运行）' -ForegroundColor Red
    exit 1
}
Log 'OK: ADMIN_CONFIRMED - 管理员权限已确认'

# 2) 创建 dump 存放目录
try {
    if (-not (Test-Path $dumpDir)) {
        New-Item -Path $dumpDir -ItemType Directory -Force | Out-Null
    }
    Log "OK: DUMP_DIR=$dumpDir"
} catch {
    Log "ERROR: DUMP_DIR_FAILED - $($_.Exception.Message)"
    exit 1
}

# 3) 写入 LocalDumps（只针对 DesktopAssistant.exe）
$key = 'HKLM:\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\DesktopAssistant.exe'
try {
    if (-not (Test-Path $key)) { New-Item -Path $key -Force | Out-Null }
    New-ItemProperty -Path $key -Name 'DumpFolder' -Value $dumpDir -PropertyType ExpandString -Force | Out-Null
    New-ItemProperty -Path $key -Name 'DumpCount'  -Value 10 -PropertyType DWord -Force | Out-Null
    # DumpType: 1 = MiniDump（小，含模块列表与线程栈，定位故障模块够用）
    #           2 = FullDump（大，信息全；若 Mini 不够再改为 2）
    New-ItemProperty -Path $key -Name 'DumpType'   -Value 1 -PropertyType DWord -Force | Out-Null
    Log 'OK: REG_WRITE - LocalDumps 注册表写入成功'
} catch {
    Log "ERROR: REG_WRITE_FAILED - $($_.Exception.Message)"
    exit 1
}

# 4) 回读验证
try {
    $v = Get-ItemProperty -Path $key
    Log ("VERIFY: DumpFolder={0} DumpCount={1} DumpType={2}" -f $v.DumpFolder, $v.DumpCount, $v.DumpType)
} catch {
    Log "ERROR: VERIFY_FAILED - $($_.Exception.Message)"
    exit 1
}

Log 'DONE: 配置完成。下次 DesktopAssistant.exe 崩溃将自动生成 .dmp 到上述目录。'
Write-Host 'DONE: 配置完成，详情见 wer-dump-setup.log' -ForegroundColor Green
