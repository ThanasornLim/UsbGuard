# จำลอง Flash Drive ด้วยไฟล์ดิสก์เสมือน (VHD) - ใช้ทดสอบ USB Guard
# ต้องรันแบบ Administrator (สคริปต์จะขอสิทธิ์ให้เอง)
#
#   sim_usb.ps1 infect   = สร้างไดรฟ์ปลอม (ครั้งแรก) + ใส่ไวรัสปลอม แล้ว "ถอด" ออก
#   sim_usb.ps1 plug     = "เสียบ" ไดรฟ์ปลอม  -> USB Guard ควรสแกนทันที
#   sim_usb.ps1 unplug   = "ถอด" ไดรฟ์ปลอม
#   sim_usb.ps1 delete   = ลบไดรฟ์ปลอมทิ้ง
param([ValidateSet("infect","plug","unplug","delete")][string]$Action = "plug")

$vhd = Join-Path $PSScriptRoot "FakeUSB.vhd"

# ขอสิทธิ์ admin
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) {
    Start-Process powershell -Verb RunAs -ArgumentList "-NoExit -ExecutionPolicy Bypass -File `"$PSCommandPath`" $Action"
    exit
}

function Invoke-Diskpart([string]$cmds) {
    $tmp = [IO.Path]::GetTempFileName()
    Set-Content $tmp $cmds -Encoding ASCII
    diskpart.exe /s $tmp | Out-Null
    Remove-Item $tmp
}
function Get-SimLetter {
    $img = Get-DiskImage -ImagePath $vhd -ErrorAction SilentlyContinue
    if (-not $img -or -not $img.Attached) { return $null }
    $part = Get-Disk -Number $img.Number | Get-Partition | Where-Object DriveLetter
    if ($part) { return "$($part[0].DriveLetter):\" }
}
function Plug {
    if (-not (Test-Path $vhd)) {
        Write-Host "สร้างไดรฟ์ปลอมขนาด 64MB ..."
        Invoke-Diskpart "create vdisk file=`"$vhd`" maximum=64 type=fixed`r`nselect vdisk file=`"$vhd`"`r`nattach vdisk`r`ncreate partition primary`r`nformat fs=fat32 label=FAKEUSB quick`r`nassign"
    } else {
        Invoke-Diskpart "select vdisk file=`"$vhd`"`r`nattach vdisk"
    }
    Start-Sleep 2
    $d = Get-SimLetter
    Write-Host "เสียบไดรฟ์ปลอมแล้วที่ $d"
    return $d
}
function Unplug {
    if (Test-Path $vhd) { Invoke-Diskpart "select vdisk file=`"$vhd`"`r`ndetach vdisk" }
    Write-Host "ถอดไดรฟ์ปลอมแล้ว"
}

switch ($Action) {
    "infect" {
        $d = Plug
        if (-not $d) { Write-Error "หา drive letter ไม่เจอ"; exit 1 }
        Write-Host "ถ้า USB Guard เปิดอยู่ มันจะล้างทันที ให้ปิดก่อน (คลิกขวาไอคอนโล่ > ออก)"
        Start-Sleep 1
        & (Join-Path $PSScriptRoot "make_fake_virus.ps1") $d
        Unplug
        Write-Host "`nเปิด USB Guard แล้วรัน:  sim_usb.ps1 plug"
    }
    "plug"   { Plug | Out-Null }
    "unplug" { Unplug }
    "delete" { Unplug; Remove-Item $vhd -Force -ErrorAction SilentlyContinue; Write-Host "ลบไดรฟ์ปลอมแล้ว" }
}
