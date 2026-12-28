# ทดสอบ ล็อก / ปลดล็อก บนไดรฟ์เสมือน (VHD ชั่วคราว) - ไม่แตะแฟลชไดรฟ์จริง
# รันใน PowerShell แบบ Administrator:
#   powershell -ExecutionPolicy Bypass -File test\lock_test.ps1
# exit code 0 = ผ่านทั้งหมด
param([string]$Exe = "")
$ErrorActionPreference = "Stop"

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { Write-Host "ต้องรันแบบ Administrator"; exit 2 }

$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path $env:TEMP ("UsbGuardLockTest_" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $work | Out-Null
$script:failed = 0
$script:vhds = @()

function Check([string]$name, [bool]$ok) {
    if ($ok) { Write-Host "  PASS  $name" -ForegroundColor Green }
    else { Write-Host "  FAIL  $name" -ForegroundColor Red; $script:failed++ }
}
function Fails([scriptblock]$action) { try { & $action; return $false } catch { return $true } }
function Works([scriptblock]$action) { try { & $action; return $true } catch { Write-Host "        $_"; return $false } }

function Invoke-Diskpart([string]$cmds) {
    $tmp = Join-Path $work "diskpart.txt"
    Set-Content $tmp $cmds -Encoding ASCII
    $out = diskpart.exe /s $tmp
    if ($LASTEXITCODE -ne 0) { throw "diskpart: $out" }
}
function Get-FreeLetter {
    foreach ($c in "RSTUVWXYZ".ToCharArray()) { if (-not (Test-Path "$($c):\")) { return "$c" } }
    throw "ไม่มี drive letter ว่าง"
}
function New-Vhd([string]$name, [string]$fs) {
    $path = Join-Path $work "$name.vhd"
    $letter = Get-FreeLetter
    $script:vhds += $path
    Invoke-Diskpart "create vdisk file=`"$path`" maximum=256 type=expandable`r`nselect vdisk file=`"$path`"`r`nattach vdisk`r`ncreate partition primary`r`nformat fs=$fs label=LOCKTEST quick`r`nassign letter=$letter"
    Start-Sleep 2
    return @{ Path = $path; Drive = "$($letter):" }
}
function Dismount([string]$path) { Invoke-Diskpart "select vdisk file=`"$path`"`r`ndetach vdisk" }
function Mount([string]$path) { Invoke-Diskpart "select vdisk file=`"$path`"`r`nattach vdisk"; Start-Sleep 3 }

# รัน UsbGuard.exe (โปรแกรมแบบหน้าต่าง จึงต้องสั่งให้รอและดักข้อความเอง)
function Guard([string[]]$a) {
    $o = Join-Path $work "out.txt"
    $p = Start-Process $script:Exe -ArgumentList $a -Wait -PassThru -NoNewWindow -RedirectStandardOutput $o
    $text = [string](Get-Content $o -Raw -ErrorAction SilentlyContinue)
    Write-Host "  > UsbGuard $a  (exit $($p.ExitCode))"
    return @{ Code = $p.ExitCode; Text = $text }
}
function Status([string]$drive) { return (Guard @("/lockstatus", $drive, "/allowfixed")).Text.Trim() }

# สิทธิ์ของรายการ ในรูปแบบที่เทียบกันได้
function Acl-Text([string]$path) {
    $acl = Get-Acl -LiteralPath $path
    $rules = $acl.Access | ForEach-Object { "$($_.IdentityReference)|$($_.FileSystemRights)|$($_.AccessControlType)|$($_.InheritanceFlags)|$($_.PropagationFlags)|$($_.IsInherited)" } | Sort-Object
    return "protected=$($acl.AreAccessRulesProtected);" + ($rules -join ";")
}
function Hashes([string]$drive, [string[]]$files) { return ($files | ForEach-Object { (Get-FileHash -LiteralPath "$drive\$_" -Algorithm SHA256).Hash }) -join "," }

function New-Fixture([string]$drive) {
    Set-Content "$drive\a.txt" "hello"
    New-Item -ItemType Directory "$drive\docs\sub" -Force | Out-Null
    Set-Content "$drive\docs\b.txt" "world"
    Set-Content "$drive\docs\sub\c.bin" ("x" * 100000)
}

function Test-Locked([string]$drive, [string[]]$files) {
    foreach ($dir in @("$drive\", "$drive\docs\", "$drive\docs\sub\")) {
        Check "สร้างไฟล์ไม่ได้ใน $dir" (Fails { [IO.File]::WriteAllText("${dir}new.txt", "x") })
        Check "สร้างโฟลเดอร์ไม่ได้ใน $dir" (Fails { [IO.Directory]::CreateDirectory("${dir}newdir") | Out-Null })
    }
    foreach ($f in $files) {
        $p = "$drive\$f"
        Check "แก้ไม่ได้ $f" (Fails { [IO.File]::AppendAllText($p, "x") })
        Check "ลบไม่ได้ $f" (Fails { [IO.File]::Delete($p) })
        Check "เปลี่ยนชื่อไม่ได้ $f" (Fails { [IO.File]::Move($p, "$p.renamed") })
        Check "เปลี่ยน attribute ไม่ได้ $f" (Fails { [IO.File]::SetAttributes($p, [IO.FileAttributes]::Hidden) })
        Check "อ่านได้ $f" (Works { [IO.File]::ReadAllBytes($p) | Out-Null })
    }
}
function Test-Writable([string]$drive) {
    Check "สร้าง/แก้/ลบ ได้ตามปกติ" (Works {
        [IO.File]::WriteAllText("$drive\after.txt", "1"); [IO.File]::AppendAllText("$drive\after.txt", "2")
        [IO.File]::Move("$drive\after.txt", "$drive\docs\sub\after.txt"); [IO.File]::Delete("$drive\docs\sub\after.txt") })
}

try {
    if (-not $Exe) {
        $Exe = Join-Path $work "UsbGuard.exe"
        Push-Location $root
        try { cmd /c ".\build.bat `"$Exe`""; if ($LASTEXITCODE -ne 0) { throw "build ไม่ผ่าน" } } finally { Pop-Location }
    }
    $script:Exe = $Exe

    Write-Host "`n== ไดรฟ์ระบบต้องถูกปฏิเสธ =="
    Check "ไม่ยอมล็อก $env:SystemDrive แม้ใส่ /allowfixed" ((Guard @("/lock", $env:SystemDrive, "/allowfixed")).Code -ne 0)

    Write-Host "`n== NTFS =="
    $v = New-Vhd "ntfs" "ntfs"; $d = $v.Drive
    Check "ไม่ใส่ /allowfixed ต้องถูกปฏิเสธ (VHD เป็น Fixed)" ((Guard @("/lock", $d)).Code -ne 0)
    New-Fixture $d
    # ไฟล์ที่มี allow แบบ explicit
    Set-Content "$d\explicit.txt" "explicit"
    icacls "$d\explicit.txt" /grant "*S-1-1-0:(F)" | Out-Null
    # โฟลเดอร์ที่ปิดการสืบทอดสิทธิ์
    New-Item -ItemType Directory "$d\protected" | Out-Null
    Set-Content "$d\protected\p.txt" "protected"
    icacls "$d\protected" /inheritance:d | Out-Null
    icacls "$d\protected" /grant "*S-1-1-0:(OI)(CI)(F)" | Out-Null
    # ไฟล์ที่เจ้าของเป็นบัญชีอื่น (เหมือนมาจากเครื่องอื่น)
    Set-Content "$d\other.txt" "other owner"
    icacls "$d\other.txt" /grant "*S-1-1-0:(F)" | Out-Null
    icacls "$d\other.txt" /setowner "*S-1-5-18" | Out-Null

    $files = @("a.txt", "docs\b.txt", "docs\sub\c.bin", "explicit.txt", "protected\p.txt", "other.txt")
    $entries = @("$d\") + ($files + @("docs", "docs\sub", "protected") | ForEach-Object { "$d\$_" })
    $aclBefore = @{}; foreach ($e in $entries) { $aclBefore[$e] = Acl-Text $e }
    $hashBefore = Hashes $d $files

    Check "lock สำเร็จ" ((Guard @("/lock", $d, "/allowfixed")).Code -eq 0)
    Check "สถานะ locked" ((Status $d) -eq "locked")
    Test-Locked $d $files
    Check "สร้างไฟล์ใน protected ไม่ได้" (Fails { [IO.File]::WriteAllText("$d\protected\new.txt", "x") })

    Dismount $v.Path; Mount $v.Path
    Check "ถอดแล้วเสียบใหม่ ยัง locked" ((Status $d) -eq "locked")
    Check "ถอดแล้วเสียบใหม่ ยังเขียนไม่ได้" (Fails { [IO.File]::WriteAllText("$d\new.txt", "x") })

    Check "unlock สำเร็จ" ((Guard @("/unlock", $d, "/allowfixed")).Code -eq 0)
    Check "สถานะ unlocked" ((Status $d) -eq "unlocked")
    foreach ($e in $entries) {
        $same = (Acl-Text $e) -eq $aclBefore[$e]
        Check "สิทธิ์เหมือนเดิม $e" $same
        if (-not $same) { Write-Host "        ก่อน: $($aclBefore[$e])`n        หลัง: $(Acl-Text $e)" }
    }
    Check "เนื้อไฟล์เหมือนเดิม" ((Hashes $d $files) -eq $hashBefore)
    Test-Writable $d
    Dismount $v.Path

    Write-Host "`n== FAT32 =="
    $v = New-Vhd "fat32" "fat32"; $d = $v.Drive
    New-Fixture $d
    $files = @("a.txt", "docs\b.txt", "docs\sub\c.bin")
    $hashBefore = Hashes $d $files

    Check "lock ไม่ใส่ /convert ต้องถูกปฏิเสธ" ((Guard @("/lock", $d, "/allowfixed")).Code -ne 0)
    Check "ยังเป็น FAT32" ((New-Object IO.DriveInfo $d).DriveFormat -eq "FAT32")
    Check "ไฟล์ยังเหมือนเดิม" ((Hashes $d $files) -eq $hashBefore)

    $r = Guard @("/lock", $d, "/allowfixed", "/convert")
    Write-Host $r.Text
    Check "lock + convert สำเร็จ" ($r.Code -eq 0)
    Check "กลายเป็น NTFS" ((New-Object IO.DriveInfo $d).DriveFormat -eq "NTFS")
    Check "สถานะ locked" ((Status $d) -eq "locked")
    Check "เนื้อไฟล์ตรงกันหลังแปลง (hash)" ((Hashes $d $files) -eq $hashBefore)
    Test-Locked $d $files

    Check "unlock สำเร็จ" ((Guard @("/unlock", $d, "/allowfixed")).Code -eq 0)
    Check "เนื้อไฟล์ตรงกันหลังปลดล็อก (hash)" ((Hashes $d $files) -eq $hashBefore)
    Test-Writable $d
    Check "ล็อกซ้ำไม่ต้อง /convert" ((Guard @("/lock", $d, "/allowfixed")).Code -eq 0)
    Check "ปลดล็อกอีกครั้ง" ((Guard @("/unlock", $d, "/allowfixed")).Code -eq 0)
}
catch { Write-Host "ผิดพลาด: $_" -ForegroundColor Red; $script:failed++ }
finally {
    foreach ($p in $script:vhds) { try { Dismount $p } catch { } }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:failed -gt 0) { Write-Host "`nไม่ผ่าน $($script:failed) ข้อ" -ForegroundColor Red; exit 1 }
Write-Host "`nผ่านทั้งหมด" -ForegroundColor Green
exit 0
