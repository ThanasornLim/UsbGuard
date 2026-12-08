# ออก release ใหม่บน GitHub: build -> zip -> SHA-256 -> gh release create
# ใช้: powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Notes "สิ่งที่เปลี่ยน..."   (เพิ่ม -Draft ถ้ายังไม่อยากประกาศ)
# ก่อนรัน: แก้ AppInfo.Version ใน src\UsbGuard.cs แล้ว commit + push โค้ดให้เรียบร้อย
param([string]$Notes = "", [string]$NotesFile = "", [switch]$Draft)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

$src = Get-Content src\UsbGuard.cs -Raw -Encoding UTF8
if ($src -notmatch 'Version = "([0-9.]+)"') { throw "หา AppInfo.Version ไม่เจอ" }
$ver = $Matches[1]; $tag = "v$ver"
Write-Host "Release $tag"

cmd /c "gh release view $tag >nul 2>&1"
if ($LASTEXITCODE -eq 0) { throw "มี release $tag อยู่แล้ว ให้เพิ่มเวอร์ชันใน src\UsbGuard.cs ก่อน" }
if (git status --porcelain) { throw "มีไฟล์ที่ยังไม่ได้ commit ให้ commit + push ก่อน" }

# build แยกโฟลเดอร์ release จะได้ไม่ชนกับตัวที่เปิดใช้งานอยู่ใน dist\
$exe = "dist\release\UsbGuard.exe"
cmd /c ".\build.bat $exe"; if ($LASTEXITCODE -ne 0) { throw "build ไม่ผ่าน" }
$v = (Get-Item $exe).VersionInfo.FileVersion
if ($v -ne $ver) { throw "เวอร์ชันใน exe ($v) ไม่ตรงกับ $ver" }

# zip สำหรับดาวน์โหลดเอง
$stage = Join-Path $env:TEMP "UsbGuard_release\UsbGuard"
Remove-Item (Split-Path $stage) -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $stage | Out-Null
Copy-Item $exe $stage
@"
USB Guard $tag - ป้องกันและล้างไวรัสจากแฟลชไดรฟ์

วิธีใช้
1. ดับเบิลคลิก UsbGuard.exe แล้วกด Yes (โปรแกรมต้องใช้สิทธิ์ admin)
2. ถ้า Windows ขึ้นว่า "Windows protected your PC" ให้กด More info แล้วกด Run anyway
3. โปรแกรมจะอยู่ที่ไอคอนโล่มุมขวาล่าง และเปิดเองทุกครั้งที่เปิดเครื่อง
4. เสียบแฟลชไดรฟ์ได้เลย โปรแกรมจะสแกนและล้างไวรัสให้อัตโนมัติ

ดูรายละเอียดเพิ่มเติมได้ที่ปุ่ม "วิธีใช้" ในโปรแกรม
รองรับ Windows 10 / 11

https://github.com/ThanasornLim/UsbGuard
Credit by Win and the Gank
"@ | Out-File "$stage\อ่านก่อนใช้.txt" -Encoding utf8
$zip = "dist\release\UsbGuard-$tag.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path $stage -DestinationPath $zip

# SHA-256 ที่ตัวอัปเดตในโปรแกรมใช้ตรวจไฟล์
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
"$hash  UsbGuard.exe" | Out-File "dist\release\UsbGuard.exe.sha256" -Encoding ascii -NoNewline
Write-Host "SHA-256: $hash"

$ghArgs = @("release", "create", $tag, $exe, "dist\release\UsbGuard.exe.sha256", $zip, "--title", "USB Guard $tag")
if ($NotesFile) { $ghArgs += @("--notes-file", $NotesFile) } else { $ghArgs += @("--notes", $(if ($Notes) { $Notes } else { "USB Guard $tag" })) }
if ($Draft) { $ghArgs += "--draft" }
gh @ghArgs
if ($LASTEXITCODE -ne 0) { throw "gh release create ไม่สำเร็จ" }
Write-Host "เสร็จ: https://github.com/ThanasornLim/UsbGuard/releases/tag/$tag"
