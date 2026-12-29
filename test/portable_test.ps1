# ทดสอบโหมดพกพา บนไดรฟ์เสมือน (VHD) ที่จำลองเป็นแฟลชไดรฟ์ด้วย /allowfixed
# ตัวอย่างไวรัสเป็นไฟล์ข้อความธรรมดาทั้งหมด ไม่มีโค้ดที่ทำอะไร
# สคริปต์นี้สั่ง "ล้างเครื่อง" จริง จึงควรรันบนเครื่องทดสอบ (CI) เท่านั้น
#   powershell -ExecutionPolicy Bypass -File test\portable_test.ps1 -Exe out\UsbGuard.exe
param([Parameter(Mandatory = $true)][string]$Exe)
$ErrorActionPreference = "Stop"

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { Write-Host "ต้องรันแบบ Administrator"; exit 2 }

$Exe = (Resolve-Path $Exe).Path
$work = Join-Path $env:ProgramData ("UsbGuardPortableTest_" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $work | Out-Null
$data = Join-Path $env:ProgramData "UsbGuard"
$log = Join-Path $data "UsbGuard.log"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$startup = [Environment]::GetFolderPath("Startup")
$script:failed = 0

function Check([string]$name, [bool]$ok) {
    if ($ok) { Write-Host "  PASS  $name" -ForegroundColor Green }
    else { Write-Host "  FAIL  $name" -ForegroundColor Red; $script:failed++ }
}
function Invoke-Diskpart([string]$cmds) {
    $tmp = Join-Path $work "diskpart.txt"
    Set-Content $tmp $cmds -Encoding ASCII
    $out = diskpart.exe /s $tmp
    if ($LASTEXITCODE -ne 0) { throw "diskpart: $out" }
}
function Run-Dirs { @(Get-ChildItem $env:ProgramData -Directory -Force | Where-Object { $_.Name -match '^UsbGuard_run_[0-9a-f]{32}$' }) }
function Portable-Procs { @(Get-CimInstance Win32_Process -Filter "Name='UsbGuard.exe'" | Where-Object { $_.ExecutablePath -like "$env:ProgramData\UsbGuard_run_*" }) }
function Wait-Until([scriptblock]$cond, [int]$seconds) {
    $end = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $end) { if (& $cond) { return $true }; Start-Sleep -Milliseconds 500 }
    return [bool](& $cond)
}
# รอเฉพาะ process แรก (-Wait ของ Start-Process จะรอสำเนาที่ถูกเปิดต่อด้วย)
function Start-Guard([string]$path, [string]$arguments) {
    $p = Start-Process $path -ArgumentList $arguments -PassThru
    $null = $p.Handle
    if (-not $p.WaitForExit(60000)) { $p.Kill(); throw "ตัวแรกไม่ยอมปิด: $path $arguments" }
    return $p.ExitCode
}
# Get-MpPreference บนเครื่อง CI ที่เพิ่งบูตบางครั้งยังไม่ตอบ: รอจนได้ค่าจริง
function Get-Pua {
    for ($i = 0; $i -lt 30; $i++) {
        $v = (Get-MpPreference -ErrorAction SilentlyContinue).PUAProtection
        if ($null -ne $v) { return $v }
        Start-Sleep 2
    }
    return "อ่านไม่ได้"
}
function Policy-Snapshot {
    $items = @(
        @("HKCU:\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun"),
        @("HKLM:\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun"),
        @("HKLM:\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoAutorun"),
        @("HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay"),
        @("HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt"),
        @("HKCU:\Software\Microsoft\Windows Script Host\Settings", "Enabled"),
        @("HKLM:\Software\Microsoft\Windows Script Host\Settings", "Enabled"))
    $text = $items | ForEach-Object { "$($_[0])|$($_[1])=" + (Get-ItemProperty -Path $_[0] -Name $_[1] -ErrorAction SilentlyContinue).($_[1]) }
    return ($text -join ";") + ";PUA=" + (Get-Pua)
}
function Check-Footprint([string]$when) {
    Check "$when : ไม่มี task UsbGuard" (-not (Get-ScheduledTask -TaskName "UsbGuard" -ErrorAction SilentlyContinue))
    Check "$when : ไม่มี HKCU\Software\UsbGuard" (-not (Test-Path "HKCU:\Software\UsbGuard"))
    Check "$when : ไม่มี Run entry ชื่อ UsbGuard" (-not (Get-ItemProperty $runKey -Name "UsbGuard" -ErrorAction SilentlyContinue))
    $now = Policy-Snapshot
    Check "$when : policy AutoRun / WSH / PUA ไม่เปลี่ยน" ($now -eq $script:policy)
    if ($now -ne $script:policy) { Write-Host "        ก่อน: $($script:policy)`n        หลัง: $now" }
}
function Log-Since([int]$lines) { if (-not (Test-Path $log)) { return "" }; return (@(Get-Content $log -Encoding UTF8) | Select-Object -Skip $lines) -join "`n" }
function Log-Lines { if (-not (Test-Path $log)) { return 0 }; return @(Get-Content $log -Encoding UTF8).Count }

$holder = $null
$vhd = Join-Path $work "stick.vhd"
$fakeOld = Join-Path $env:ProgramData ("UsbGuard_run_" + [Guid]::NewGuid().ToString("N"))
$notOurs = Join-Path $env:ProgramData "UsbGuard_run_keepme"
try {
    $script:policy = Policy-Snapshot
    Check "เริ่มต้น: ยังไม่มี HKCU\Software\UsbGuard" (-not (Test-Path "HKCU:\Software\UsbGuard"))

    $letter = "RSTUVWXYZ".ToCharArray() | Where-Object { -not (Test-Path "$($_):\") } | Select-Object -First 1
    Invoke-Diskpart "create vdisk file=`"$vhd`" maximum=100 type=expandable`r`nselect vdisk file=`"$vhd`"`r`nattach vdisk`r`ncreate partition primary`r`nformat fs=ntfs quick`r`nassign letter=$letter"
    Start-Sleep 2
    $d = "$($letter):"
    New-Item -ItemType Directory "$d\UsbGuard" | Out-Null
    $stickExe = "$d\UsbGuard\UsbGuard.exe"
    Copy-Item $Exe $stickExe

    # โฟลเดอร์ค้างจากครั้งก่อน (เจ้าของ admin) และโฟลเดอร์ชื่อคล้ายกันที่ไม่ใช่ของเรา
    New-Item -ItemType Directory $fakeOld, $notOurs | Out-Null
    icacls $fakeOld /setowner "*S-1-5-32-544" | Out-Null
    # จำลองว่าโปรแกรมที่ติดตั้งไว้กำลังเปิดอยู่
    $holder = New-Object Threading.Mutex($true, "UsbGuard_SingleInstance")

    Write-Host "`n== เปิดจากไดรฟ์ (จำลอง) =="
    Check "ตัวบนไดรฟ์ปิดตัวเอง (exit 0)" ((Start-Guard $stickExe "/allowfixed") -eq 0)
    Check "สำเนาในเครื่องเปิดขึ้นมา" (Wait-Until { @(Portable-Procs).Count -eq 1 } 30)
    $child = @(Portable-Procs)[0]
    $dir = Split-Path $child.ExecutablePath -Parent
    Write-Host "        $($child.CommandLine)"
    Check "สำเนาได้ /portable $d" ($child.CommandLine -like "*/portable $d*")
    Check "ลบโฟลเดอร์ค้างของเรา" (-not (Test-Path $fakeOld))
    Check "ไม่แตะโฟลเดอร์ที่ไม่ใช่ของเรา" (Test-Path $notOurs)
    Check "ไม่มี process ไหนรันจากไดรฟ์" (-not (Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -like "$d\*" }))

    $acl = Get-Acl $dir
    $sids = @($acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) | ForEach-Object { $_.IdentityReference.Value } | Sort-Object -Unique)
    Check "โฟลเดอร์ปิดการสืบทอดสิทธิ์" $acl.AreAccessRulesProtected
    Check "เข้าได้แค่ Administrators กับ SYSTEM ($($sids -join ','))" (($sids -join ",") -eq "S-1-5-18,S-1-5-32-544")
    Check "เจ้าของคือ Administrators" ($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -eq "S-1-5-32-544")

    $gp = Get-Process -Id $child.ProcessId
    Check "หน้าต่างพกพาขึ้น แม้โปรแกรมที่ติดตั้งเปิดอยู่" (Wait-Until { $gp.Refresh(); $gp.MainWindowHandle -ne [IntPtr]::Zero } 30)
    Start-Sleep 3
    Check-Footprint "เปิดหน้าต่าง"
    Check "ปิดหน้าต่างได้" ($gp.CloseMainWindow() -and $gp.WaitForExit(30000))
    Check "โฟลเดอร์ชั่วคราวถูกลบหลังปิด" (Wait-Until { -not (Test-Path $dir) } 90)

    Write-Host "`n== ล้างเครื่อง =="
    New-Item -ItemType Directory $startup -Force | Out-Null
    $note = "' FAKE TEST FILE for USB Guard - comment only, does nothing"
    $runVbs = Join-Path $work "run_target.vbs"; $taskVbs = Join-Path $work "task_target.vbs"; $startVbs = Join-Path $startup "zz_usbguard_test.vbs"
    Set-Content $runVbs, $taskVbs, $startVbs $note
    $badCmd = "wscript.exe `"$runVbs`""
    if (-not (Test-Path $runKey)) { New-Item $runKey -Force | Out-Null }   # เครื่อง CI ใหม่ๆ ยังไม่มี key นี้
    Set-ItemProperty $runKey -Name "zz_test_bad" -Value $badCmd
    Set-ItemProperty $runKey -Name "zz_test_good" -Value "$env:WINDIR\System32\notepad.exe"
    Register-ScheduledTask -TaskName "UsbGuardTest_bad" -Action (New-ScheduledTaskAction -Execute "wscript.exe" -Argument "`"$taskVbs`"") -Trigger (New-ScheduledTaskTrigger -Once -At (Get-Date).AddDays(30)) | Out-Null
    Register-ScheduledTask -TaskName "UsbGuardTest_good" -Action (New-ScheduledTaskAction -Execute "notepad.exe") -Trigger (New-ScheduledTaskTrigger -Once -At (Get-Date).AddDays(30)) | Out-Null

    $mark = Log-Lines
    Check "เริ่มล้าง (exit 0)" ((Start-Guard $stickExe "/allowfixed /autoclean") -eq 0)
    Check "ล้างจนจบ และลบโฟลเดอร์ชั่วคราว" (Wait-Until { (Run-Dirs).Count -eq 0 } 900)
    $text = Log-Since $mark
    Write-Host "----- log -----`n$text`n---------------"

    Check "Run entry อันตรายถูกเอาออก" (-not (Get-ItemProperty $runKey -Name "zz_test_bad" -ErrorAction SilentlyContinue))
    Check "จดค่าเดิมของ Run entry ไว้" ([string](Get-Content "$data\removed_startup.txt" -Raw) -like "*zz_test_bad*$badCmd*")
    Check "ไฟล์ที่ Run entry เรียกถูกกักกัน" (-not (Test-Path $runVbs))
    Check ".vbs ในโฟลเดอร์ Startup ถูกกักกัน" (-not (Test-Path $startVbs))
    $index = @(Get-ChildItem "$data\Quarantine" -Recurse -Filter index.txt | ForEach-Object { Get-Content $_.FullName }) -join "`n"
    Check "กักกันจดที่มาไว้" ($index -like "*$runVbs*" -and $index -like "*$startVbs*")
    Check "task อันตรายถูกปิด (ไม่ลบ)" ((Get-ScheduledTask -TaskName "UsbGuardTest_bad").State -eq "Disabled")
    Check "จด task ที่ปิดไว้" ([string](Get-Content "$data\disabled_tasks.txt" -Raw) -like "*UsbGuardTest_bad*task_target.vbs*")
    Check "Run entry ปกติยังอยู่" ([bool](Get-ItemProperty $runKey -Name "zz_test_good" -ErrorAction SilentlyContinue))
    Check "task ปกติยังเปิดอยู่" ((Get-ScheduledTask -TaskName "UsbGuardTest_good").State -ne "Disabled")
    Check "มีสรุปผล" ($text -like "*[[]สรุป[]]*")
    Check "เจอของอันตราย: ห้ามบอกว่าไม่พบไวรัส" (-not $text.Contains("ไม่พบไวรัสจากการตรวจครั้งนี้"))
    $st = Get-MpComputerStatus -ErrorAction SilentlyContinue
    Write-Host "        Defender: service=$($st.AMServiceEnabled) av=$($st.AntivirusEnabled) realtime=$($st.RealTimeProtectionEnabled) mode=$($st.AMRunningMode)"
    if (-not $st -or -not $st.RealTimeProtectionEnabled) { Check "Defender ไม่เต็มที่: ห้ามบอกว่าไม่พบไวรัส" (-not $text.Contains("ไม่พบไวรัสจากการตรวจครั้งนี้")) }
    Check-Footprint "หลังล้าง"

    Write-Host "`n== /portable X: บนเครื่องที่ไม่มี Defender (จำลอง) =="
    $mark = Log-Lines
    Check "เริ่มล้าง (exit 0)" ((Start-Guard $Exe "/portable $d /allowfixed /autoclean /nodefender") -eq 0)
    Check "จบและลบโฟลเดอร์ชั่วคราว" (Wait-Until { (Run-Dirs).Count -eq 0 } 300)
    $text = Log-Since $mark
    Check "บอกว่าไม่พบ Defender" ($text.Contains("ไม่พบ Windows Defender"))
    Check "ไม่บอกว่าไม่พบไวรัส" (-not $text.Contains("ไม่พบไวรัสจากการตรวจครั้งนี้"))
    Check "/portable ไดรฟ์ Windows ถูกปฏิเสธ" ((Start-Guard $Exe "/portable $env:SystemDrive /allowfixed /autoclean") -ne 0)
    Check "ไม่มีโฟลเดอร์ชั่วคราวค้าง" ((Run-Dirs).Count -eq 0)

    Write-Host "`n== สแกนไดรฟ์ที่มี USB Guard อยู่ที่ root =="
    Copy-Item $Exe "$d\UsbGuard.exe"
    Copy-Item $Exe "$d\usb_modified.exe"
    Add-Content "$d\usb_modified.exe" "x"
    Set-Content "$d\usbtool.exe" "FAKE TEST FILE - harmless text"
    $p = Start-Process $Exe -ArgumentList "/scan $d\" -PassThru -Wait
    Check "ตัวเองที่ root ไม่ถูกกัก (เทียบ SHA-256)" (Test-Path "$d\UsbGuard.exe")
    Check "ตัวใน UsbGuard\ ไม่ถูกกัก" (Test-Path $stickExe)
    Check "ไฟล์ชื่อคล้ายแต่เนื้อไม่ตรง ถูกกัก" (-not (Test-Path "$d\usb_modified.exe") -and -not (Test-Path "$d\usbtool.exe"))
    Check-Footprint "จบการทดสอบ"
}
catch { Write-Host "ผิดพลาด: $_" -ForegroundColor Red; Write-Host $_.ScriptStackTrace; $script:failed++ }
finally {
    Portable-Procs | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    if ($holder) { $holder.Dispose() }
    foreach ($t in "UsbGuardTest_bad", "UsbGuardTest_good") { Unregister-ScheduledTask -TaskName $t -Confirm:$false -ErrorAction SilentlyContinue }
    foreach ($v in "zz_test_bad", "zz_test_good") { Remove-ItemProperty $runKey -Name $v -ErrorAction SilentlyContinue }
    Remove-Item (Join-Path $startup "zz_usbguard_test.vbs"), $fakeOld, $notOurs -Recurse -Force -ErrorAction SilentlyContinue
    try { Invoke-Diskpart "select vdisk file=`"$vhd`"`r`ndetach vdisk" } catch { }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:failed -gt 0) { Write-Host "`nไม่ผ่าน $($script:failed) ข้อ" -ForegroundColor Red; exit 1 }
Write-Host "`nผ่านทั้งหมด" -ForegroundColor Green
exit 0
