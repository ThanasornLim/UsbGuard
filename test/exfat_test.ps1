# ทดสอบ exFAT: สำรอง > format NTFS > คืนไฟล์ > ล็อก บนไดรฟ์เสมือน (VHD ชั่วคราว) - ไม่แตะแฟลชไดรฟ์จริง
# ต้องรันด้วย PowerShell 7 (pwsh) แบบ Administrator เพราะมี path ยาว:
#   pwsh -ExecutionPolicy Bypass -File test\exfat_test.ps1 -Exe out\UsbGuard.exe
# exit code 0 = ผ่านทั้งหมด
param([Parameter(Mandatory = $true)][string]$Exe)
$ErrorActionPreference = "Stop"
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { Write-Host "ต้องรันแบบ Administrator"; exit 2 }
$Exe = (Resolve-Path $Exe).Path
$work = Join-Path $env:ProgramData ("UsbGuardExfatTest_" + [Guid]::NewGuid().ToString("N"))
$hold = Join-Path $work "hold"
New-Item -ItemType Directory $work, $hold | Out-Null
# รันสำเนาที่อยู่บนไดรฟ์ Windows: exe บนไดรฟ์ Fixed อื่น + /allowfixed นับเป็นแบบพกพา (runner เก็บ repo ไว้ที่ D:)
Copy-Item $Exe $work
$Exe = Join-Path $work "UsbGuard.exe"
$store = Join-Path $env:ProgramData "UsbGuard\Backup"
$oldBackups = @(if (Test-Path $store) { (Get-ChildItem $store -Directory).FullName })
$script:failed = 0
$script:vhds = @()

function Check([string]$name, [bool]$ok) {
    if ($ok) { Write-Host "  PASS  $name" -ForegroundColor Green }
    else { Write-Host "  FAIL  $name" -ForegroundColor Red; $script:failed++ }
}
function Fails([scriptblock]$action) { try { & $action; return $false } catch { return $true } }

function Invoke-Diskpart([string]$cmds) {
    $tmp = Join-Path $work "diskpart.txt"
    Set-Content $tmp $cmds -Encoding ascii
    $out = diskpart.exe /s $tmp
    if ($LASTEXITCODE -ne 0) { throw "diskpart: $out" }
}
function Get-FreeLetter {
    foreach ($c in "RSTUVWXYZ".ToCharArray()) { if (-not (Test-Path "$($c):\")) { return "$c" } }
    throw "ไม่มี drive letter ว่าง"
}
function New-Vhd([string]$fs, [int]$mb = 512, [string]$label = "") {
    $path = Join-Path $work ([Guid]::NewGuid().ToString("N") + ".vhd")
    $letter = Get-FreeLetter
    $script:vhds += $path
    Invoke-Diskpart "create vdisk file=`"$path`" maximum=$mb type=expandable`r`nselect vdisk file=`"$path`"`r`nattach vdisk`r`ncreate partition primary`r`nformat fs=$fs label=EXTEST quick`r`nassign letter=$letter"
    Start-Sleep 3
    if ($label) { Set-Volume -DriveLetter $letter -NewFileSystemLabel $label }
    return @{ Path = $path; Drive = "$($letter):"; Letter = $letter }
}
function Dismount($v) { Invoke-Diskpart "select vdisk file=`"$($v.Path)`"`r`ndetach vdisk" }
function Attach($v) {
    Invoke-Diskpart "select vdisk file=`"$($v.Path)`"`r`nattach vdisk"; Start-Sleep 3
    $part = Get-DiskImage -ImagePath $v.Path | Get-Disk | Get-Partition | Where-Object { $_.Type -ne "Reserved" } | Select-Object -First 1
    if ("$($part.DriveLetter)" -ne $v.Letter) { $part | Set-Partition -NewDriveLetter $v.Letter; Start-Sleep 2 }
}
function Fs([string]$drive) { return [IO.DriveInfo]::new($drive).DriveFormat }

function Quote([string[]]$a) { return ($a | ForEach-Object { if ($_ -match " ") { "`"$_`"" } else { $_ } }) }
function Start-Guard([string[]]$a) {
    $o = Join-Path $work ([Guid]::NewGuid().ToString("N") + ".out")
    $p = Start-Process $Exe -ArgumentList (Quote $a) -PassThru -NoNewWindow -RedirectStandardOutput $o
    $null = $p.Handle
    Write-Host "  > UsbGuard $a"
    return @{ Process = $p; Out = $o }
}
function Wait-Guard($g) {
    if (-not $g.Process.WaitForExit(900000)) { $g.Process.Kill(); throw "UsbGuard ค้าง" }
    $text = [string](Get-Content $g.Out -Raw -Encoding utf8 -ErrorAction SilentlyContinue)
    Write-Host ("        exit $($g.Process.ExitCode): " + $text.Trim().Replace("`n", "`n        "))
    return @{ Code = $g.Process.ExitCode; Text = $text }
}
function Guard([string[]]$a) { return Wait-Guard (Start-Guard $a) }

# หยุดโปรแกรมที่ขั้น $stage แล้วรัน $action
function Guard-At([string[]]$a, [string]$stage, [scriptblock]$action, [switch]$Kill) {
    Remove-Item "$hold\*" -Force -ErrorAction SilentlyContinue
    Set-Content "$hold\$stage.hold" ""
    $g = Start-Guard ($a + @("/hold", $hold))
    for ($i = 0; $i -lt 3000 -and -not (Test-Path "$hold\$stage.at"); $i++) {
        if ($g.Process.HasExited) { break }
        Start-Sleep -Milliseconds 200
    }
    Check "โปรแกรมไปถึงขั้น $stage" (Test-Path "$hold\$stage.at")
    if (Test-Path "$hold\$stage.at") { & $action }
    if ($Kill) { $g.Process.Kill(); $g.Process.WaitForExit() }
    Remove-Item "$hold\$stage.hold" -Force -ErrorAction SilentlyContinue
    return Wait-Guard $g
}

# รูปถ่ายของทุกไฟล์/โฟลเดอร์: ชื่อ ขนาด hash attribute เวลา
function Snapshot([string]$root) {
    $list = [Collections.Generic.List[string]]::new()
    $pending = [Collections.Generic.Queue[IO.DirectoryInfo]]::new()
    $pending.Enqueue([IO.DirectoryInfo]::new($root))
    $base = [IO.DirectoryInfo]::new($root).FullName.TrimEnd('\')
    while ($pending.Count) {
        foreach ($i in $pending.Dequeue().GetFileSystemInfos()) {
            $rel = $i.FullName.Substring($base.Length + 1)
            if ($rel -in "System Volume Information", '$RECYCLE.BIN', "autorun.inf") { continue }
            $info = "$rel|$([int]$i.Attributes -band 0x27)|$($i.CreationTimeUtc.Ticks)|$($i.LastWriteTimeUtc.Ticks)"
            if ($i -is [IO.DirectoryInfo]) { $pending.Enqueue($i); $list.Add("D|$info") }
            else { $list.Add("F|$info|$($i.Length)|$((Get-FileHash -LiteralPath $i.FullName -Algorithm SHA256).Hash)") }
        }
    }
    $list.Sort([StringComparer]::Ordinal)
    return $list -join "`n"
}
function Same([string]$name, [string]$before, [string]$after) {
    Check $name ($before -ceq $after)
    if ($before -cne $after) { Compare-Object ($before -split "`n") ($after -split "`n") | Select-Object -First 10 | Out-String | Write-Host }
}

function New-Fixture([string]$d) {
    Set-Content "$d\a.txt" "hello"
    New-Item -ItemType Directory "$d\docs\sub", "$d\empty folder", "$d\งาน ลูกค้า" | Out-Null
    Set-Content "$d\docs\sub\c.bin" ("x" * 3000000)
    Set-Content -LiteralPath "$d\งาน ลูกค้า\รายงาน 1.txt" "thai"
    [IO.File]::WriteAllBytes("$d\zero.bin", [byte[]]::new(0))
    Set-Content "$d\ro.txt" "ro"; (Get-Item "$d\ro.txt").IsReadOnly = $true
    Set-Content "$d\hidden.txt" "hidden"
    New-Item -ItemType Directory "$d\sysdir" | Out-Null; Set-Content "$d\sysdir\in.txt" "in"
    $long = "$d\" + ((("d" * 60) + "\") * 5)
    [IO.Directory]::CreateDirectory($long) | Out-Null
    [IO.File]::WriteAllText("${long}long.txt", "long")
    # เวลาเก่า เพื่อพิสูจน์ว่าไม่ได้กลายเป็นเวลาตอนคืนไฟล์
    (Get-Item "$d\a.txt").LastWriteTimeUtc = ([DateTime]"2020-01-02T03:04:06Z").ToUniversalTime()
    (Get-Item "$d\a.txt").CreationTimeUtc = ([DateTime]"2019-05-06T07:08:10Z").ToUniversalTime()
    (Get-Item "$d\docs").LastWriteTimeUtc = ([DateTime]"2018-01-01T00:00:00Z").ToUniversalTime()
}

function New-Backups { @(if (Test-Path $store) { Get-ChildItem $store -Directory | Where-Object { $_.FullName -notin $oldBackups } | Sort-Object CreationTimeUtc, Name }) }
function Last-Backup { return (New-Backups | Select-Object -Last 1).FullName }
function Phase([string]$folder) { return ((Get-Content "$folder\state.txt" -Encoding utf8) -match "^phase=")[0].Substring(6) }
function Clear-Backups { New-Backups | ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Recurse -Force -File | ForEach-Object { $_.Attributes = "Normal" }; Remove-Item -LiteralPath $_.FullName -Recurse -Force } }

# ต้องหยุดก่อน format: ออกด้วย error ที่ตรงเหตุ, ยังเป็น exFAT, ไฟล์ไม่เปลี่ยน, ชุดสำรองไม่เคยเข้าขั้น format
function Check-Stopped($v, $r, [string]$before, [string]$reason) {
    Check "ล้มเหลว (exit ไม่ใช่ 0)" ($r.Code -ne 0)
    Check "เหตุผลคือ: $reason" ($r.Text.Contains($reason))
    Check "ยังเป็น exFAT" ((Fs $v.Drive) -eq "exFAT")
    Same "ต้นทางไม่เปลี่ยน" $before (Snapshot "$($v.Drive)\")
    Check "ชุดสำรองไม่เคยเข้าขั้น format" (-not (New-Backups | Where-Object { (Test-Path "$($_.FullName)\state.txt") -and (Phase $_.FullName) -notin "copying", "verified" }))
}
# สแกนก่อนถ่ายรูป: การสแกนเดิมของโปรแกรมแก้ attribute ซ่อน และสร้างวัคซีน autorun.inf
function Scanned-Snapshot($v) { $null = Guard @("/scan", "$($v.Drive)\"); return Snapshot "$($v.Drive)\" }

try {
    Write-Host "`n== ครบขั้นตอน =="
    $v = New-Vhd "exfat" 512 "ทดสอบ KEEP"; $d = $v.Drive
    New-Fixture $d
    $lock = @("/lock", $d, "/allowfixed", "/reformat")
    $before = Scanned-Snapshot $v

    $r = Guard @("/lock", $d, "/allowfixed", "/convert")
    Check "ไม่ใส่ /reformat ต้องถูกปฏิเสธ" ($r.Code -ne 0 -and (Fs $d) -eq "exFAT")
    Same "ไฟล์ไม่เปลี่ยน" $before (Snapshot "$d\")
    Check-Stopped $v (Guard ($lock + "/portable")) $before "portable"
    Check "ไม่ใส่ /allowfixed ต้องถูกปฏิเสธ (VHD เป็น Fixed)" ((Guard @("/lock", $d, "/reformat")).Code -ne 0 -and (Fs $d) -eq "exFAT")

    $script:source = ""
    $r = Guard-At $lock "preflight" {
        (Get-Item "$d\hidden.txt" -Force).Attributes = "Hidden,Archive"
        (Get-Item "$d\sysdir" -Force).Attributes = "Directory,System,Hidden"
        $script:source = Snapshot "$d\"
    }
    Check "lock + reformat สำเร็จ" ($r.Code -eq 0)
    Check "เป็น NTFS" ((Fs $d) -eq "NTFS")
    Check "ชื่อไดรฟ์เหมือนเดิม" ([IO.DriveInfo]::new($d).VolumeLabel -ceq "ทดสอบ KEEP")
    Check "สถานะ locked" ((Guard @("/lockstatus", $d, "/allowfixed")).Text.Trim() -eq "locked")
    Check "มีไฟล์ซ่อน/ระบบ/อ่านอย่างเดียวในรูปถ่าย" ($script:source -match "hidden\.txt\|34\|" -and $script:source -match "sysdir\|6\|" -and $script:source -match "ro\.txt\|33\|")
    Same "ไฟล์ ขนาด hash attribute เวลา ตรงกันทั้งหมด" $script:source (Snapshot "$d\")
    Check "เขียนไม่ได้" (Fails { [IO.File]::WriteAllText("$d\new.txt", "x") })
    Check "แก้ไฟล์เดิมไม่ได้" (Fails { [IO.File]::AppendAllText("$d\a.txt", "x") })
    $b = Last-Backup
    Check "ชุดสำรองยังอยู่ สถานะ restored" ($b -and (Phase $b) -eq "restored")
    Same "ไฟล์ในชุดสำรองตรงกับต้นฉบับ" $script:source (Snapshot "$b\files")
    $acl = Get-Acl -LiteralPath $b
    $allowed = @("S-1-5-32-544", "S-1-5-18", [Security.Principal.WindowsIdentity]::GetCurrent().User.Value)
    $who = $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) | ForEach-Object { $_.IdentityReference.Value }
    Check "ชุดสำรองอ่านได้เฉพาะ Administrators / SYSTEM / ผู้ใช้ปัจจุบัน" ($acl.AreAccessRulesProtected -and -not ($who | Where-Object { $_ -notin $allowed }))
    Check "unlock สำเร็จ" ((Guard @("/unlock", $d, "/allowfixed")).Code -eq 0)
    Check "เขียนได้ตามปกติ" (-not (Fails { [IO.File]::WriteAllText("$d\after.txt", "1"); [IO.File]::Delete("$d\after.txt") }))
    Check "คืนไฟล์จากชุดที่ครบแล้วถูกปฏิเสธ" ((Guard @("/restore", $d, $b, "/allowfixed")).Code -ne 0)
    Dismount $v

    Write-Host "`n== ต้องหยุดก่อน format =="
    Clear-Backups
    $v = New-Vhd "exfat" 700; $d = $v.Drive
    New-Fixture $d
    $lock = @("/lock", $d, "/allowfixed", "/reformat")
    $before = Scanned-Snapshot $v

    Write-Host "-- พื้นที่ไม่พอ"
    $small = New-Vhd "ntfs" 150
    Check-Stopped $v (Guard ($lock + @("/backup", "$($small.Drive)\backup"))) $before "พื้นที่ว่างในเครื่องไม่พอ"
    Dismount $small

    Write-Host "-- ไฟล์ถูกเปิดแบบ exclusive"
    $h = [IO.File]::Open("$d\docs\sub\c.bin", "Open", "ReadWrite", "None")
    try { $r = Guard $lock } finally { $h.Close() }
    Check-Stopped $v $r $before "อ่านไฟล์ไม่ได้"

    Write-Host "-- ชุดสำรองเสีย"
    $r = Guard-At $lock "copied" { $f = "$(Last-Backup)\files\a.txt"; [IO.File]::WriteAllText($f, "HELLO`r`n") }
    Check-Stopped $v $r $before "ชุดสำรองไม่ตรงกับต้นฉบับ"

    Write-Host "-- ต้นทางเปลี่ยนหลังก๊อป"
    $r = Guard-At $lock "copied" { Set-Content "$d\added.txt" "new" }
    Check "ล้มเหลว เพราะไฟล์เปลี่ยน" ($r.Code -ne 0 -and $r.Text.Contains("เปลี่ยนไประหว่างสำรอง"))
    Check "ยังเป็น exFAT และไฟล์ใหม่ยังอยู่" ((Fs $d) -eq "exFAT" -and (Test-Path "$d\added.txt"))
    Remove-Item "$d\added.txt"
    $before = Snapshot "$d\"
    $r = Guard-At $lock "confirm" { Add-Content "$d\docs\sub\c.bin" "more" }
    Check "ล้มเหลว เมื่อไฟล์ถูกแก้ตอนรอยืนยัน" ($r.Code -ne 0 -and $r.Text.Contains("เปลี่ยนไประหว่างสำรอง"))
    Check "ยังเป็น exFAT" ((Fs $d) -eq "exFAT")
    $before = Snapshot "$d\"

    Write-Host "-- มีไฟล์เปิดค้างตอนจะ format"
    $script:h = $null
    try { $r = Guard-At $lock "confirm" { $script:h = [IO.File]::Open("$d\a.txt", "Open", "Read", "ReadWrite") } }
    finally { if ($script:h) { $script:h.Close() } }
    Check-Stopped $v $r $before "เปิดไฟล์ในไดรฟ์อยู่"

    Write-Host "-- โปรแกรมอื่นเขียนแล้วปิดไฟล์ ระหว่างรอ format"
    $r = Guard-At $lock "confirm" {
        $w = [IO.File]::Open("$d\late.txt", "Create", "Write", "ReadWrite")
        Remove-Item "$hold\confirm.hold" -Force
        Start-Sleep 5
        $w.Write([byte[]](1, 2, 3), 0, 3); $w.Close()
    }
    Check "ล้มเหลว ไม่ format ทับไฟล์ที่เพิ่งเขียน" ($r.Code -ne 0 -and (Fs $d) -eq "exFAT" -and (Get-Item "$d\late.txt").Length -eq 3)
    Remove-Item "$d\late.txt"
    $before = Snapshot "$d\"

    Write-Host "-- ชุดสำรองหายระหว่างรอยืนยัน"
    Check-Stopped $v (Guard-At $lock "confirm" { Remove-Item "$(Last-Backup)\files\zero.bin" -Force }) $before "ชุดสำรองไม่ตรงกับต้นฉบับ"

    Write-Host "-- กดยกเลิก"
    Check-Stopped $v (Guard-At $lock "confirm" { Set-Content "$hold\cancel" "" }) $before "ยกเลิก"

    Write-Host "-- สลับเป็นไดรฟ์อื่นที่ตัวอักษรเดิม"
    $other = New-Vhd "exfat" 700; Set-Content "$($other.Drive)\other.txt" "other"
    $otherBefore = Snapshot "$($other.Drive)\"
    Dismount $other
    $other.Letter = $v.Letter; $other.Drive = $v.Drive
    $r = Guard-At $lock "confirm" { Dismount $v; Attach $other }
    Check "ล้มเหลว เพราะไม่ใช่ไดรฟ์เดิม" ($r.Code -ne 0 -and ($r.Text.Contains("ไม่ใช่ตัวเดิม") -or $r.Text.Contains("ไม่เหมือนตอนเริ่ม")))
    Check "ไดรฟ์ตัวใหม่ยังเป็น exFAT" ((Fs $d) -eq "exFAT")
    Same "ไดรฟ์ตัวใหม่ไม่ถูกแตะ" $otherBefore (Snapshot "$d\")
    Dismount $other; Attach $v
    Same "ไดรฟ์ตัวเดิมไม่ถูกแตะ" $before (Snapshot "$d\")
    Dismount $v

    Write-Host "`n== คืนไฟล์ล้มเหลวหลัง format =="
    Clear-Backups
    $v = New-Vhd "exfat"; $d = $v.Drive
    New-Fixture $d
    $before = Scanned-Snapshot $v
    $r = Guard-At @("/lock", $d, "/allowfixed", "/reformat") "restore" { Set-Content "$d\a.txt" "someone else" }
    $b = Last-Backup
    Check "ล้มเหลว เพราะไม่เขียนทับไฟล์ที่ต่าง" ($r.Code -ne 0 -and $r.Text.Contains("ไม่เขียนทับ"))
    Check "ไฟล์ที่ต่างยังเป็นของเดิม" ((Get-Content "$d\a.txt") -eq "someone else")
    Check "ไม่ล็อก" ((Guard @("/lockstatus", $d, "/allowfixed")).Text.Trim() -eq "unlocked")
    Check "ชุดสำรองยังอยู่ สถานะ formatted" ((Phase $b) -eq "formatted")
    Same "ชุดสำรองครบ" $before (Snapshot "$b\files")
    Remove-Item "$d\a.txt"
    $r = Guard @("/restore", $d, $b, "/allowfixed")
    Check "คืนไฟล์อีกครั้งสำเร็จและล็อก" ($r.Code -eq 0 -and (Guard @("/lockstatus", $d, "/allowfixed")).Text.Trim() -eq "locked")
    Same "ไฟล์ตรงกันหลังคืนต่อ" $before (Snapshot "$d\")
    Check "unlock" ((Guard @("/unlock", $d, "/allowfixed")).Code -eq 0)
    Dismount $v

    Write-Host "`n== ปิดโปรแกรมกลางการคืนไฟล์ =="
    Clear-Backups
    $v = New-Vhd "exfat"; $d = $v.Drive
    New-Fixture $d
    $before = Scanned-Snapshot $v
    $null = Guard-At @("/lock", $d, "/allowfixed", "/reformat") "restored-1" { } -Kill
    $b = Last-Backup
    Check "สถานะ formatted หลังถูกปิด" ((Phase $b) -eq "formatted")
    Check "ยังคืนไม่ครบ" ((Snapshot "$d\") -cne $before)
    $x = New-Vhd "exfat"
    Check "คืนลงไดรฟ์ exFAT ถูกปฏิเสธ" ((Guard @("/restore", $x.Drive, $b, "/allowfixed")).Code -ne 0 -and (Fs $x.Drive) -eq "exFAT")
    Dismount $x
    Check "คืนต่อสำเร็จ" ((Guard @("/restore", $d, $b, "/allowfixed")).Code -eq 0)
    Same "ไฟล์ตรงกันหลังคืนต่อ" $before (Snapshot "$d\")
    Check "ไม่มีไฟล์ชั่วคราวค้าง" (-not (Get-ChildItem "$d\" -Recurse -Force -Filter "~usbguard_*" -ErrorAction SilentlyContinue))

    Write-Host "`n== ลบชุดสำรอง =="
    # เรียก DriveReformat.Delete ของ exe โดยตรง (ปุ่มในหน้าต่างเรียกตัวเดียวกัน)
    $del = Join-Path $work "delete.ps1"
    Set-Content $del -Encoding utf8BOM @'
param($exe, $folder, $root)
$a = [Reflection.Assembly]::LoadFile($exe)
$flags = [Reflection.BindingFlags]"Public,NonPublic,Static,Instance"
$backup = $a.GetType("UsbGuard.Backup").GetMethod("Load", $flags).Invoke($null, @([string]$folder))
try { $null = $a.GetType("UsbGuard.DriveReformat").GetMethod("Delete", $flags).Invoke($null, @($backup, [string]$root)); exit 0 }
catch { Write-Host $_.Exception.InnerException.Message; exit 1 }
'@
    function Try-Delete([string]$folder, [string]$root) { powershell.exe -NoProfile -ExecutionPolicy Bypass -File $del $Exe $folder $root | Out-Host; return $LASTEXITCODE -eq 0 }
    Check "ลบชุดที่อยู่นอกที่เก็บไม่ได้" (-not (Try-Delete $b $work) -and (Test-Path $b))
    $state = Get-Content "$b\state.txt" -Raw -Encoding utf8
    Set-Content "$b\state.txt" ($state -replace "phase=restored", "phase=formatted") -Encoding utf8NoBOM -NoNewline
    Check "ลบชุดที่ยังคืนไม่ครบไม่ได้" (-not (Try-Delete $b $store) -and (Test-Path "$b\files\a.txt"))
    Set-Content "$b\state.txt" $state -Encoding utf8NoBOM -NoNewline
    Check "ลบชุดที่ครบแล้วได้ (มีไฟล์ read-only และ path ยาว)" ((Try-Delete $b $store) -and -not (Test-Path $b))
    Dismount $v

    Write-Host "`n== ไฟล์ใหญ่กว่า 4 GB =="
    Clear-Backups
    $free = [IO.DriveInfo]::new($work).AvailableFreeSpace
    if ($free -lt 20GB) { Write-Host "  SKIP  พื้นที่ว่างไม่พอ ($([int]($free / 1GB)) GB) ยังไม่ได้ทดสอบ" }
    else {
        $v = New-Vhd "exfat" 6000; $d = $v.Drive
        $f = [IO.File]::Create("$d\big.bin")
        $block = [byte[]]::new(1MB); [Random]::new(1).NextBytes($block)
        for ($i = 0; $i -lt 4200; $i++) { $block[0] = $i % 251; $f.Write($block, 0, $block.Length) }
        $f.Close()
        $before = Scanned-Snapshot $v
        Check "lock + reformat ไฟล์ 4.1 GB" ((Guard @("/lock", $d, "/allowfixed", "/reformat")).Code -eq 0)
        Same "ไฟล์ 4.1 GB ตรงกัน" $before (Snapshot "$d\")
        Dismount $v
    }
}
catch { Write-Host "ผิดพลาด: $_`n$($_.ScriptStackTrace)" -ForegroundColor Red; $script:failed++ }
finally {
    Get-Process UsbGuard -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe } | Stop-Process -Force
    foreach ($p in $script:vhds) { try { Invoke-Diskpart "select vdisk file=`"$p`"`r`ndetach vdisk" } catch { } }
    try { Clear-Backups } catch { }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:failed -gt 0) { Write-Host "`nไม่ผ่าน $($script:failed) ข้อ" -ForegroundColor Red; exit 1 }
Write-Host "`nผ่านทั้งหมด" -ForegroundColor Green
exit 0
