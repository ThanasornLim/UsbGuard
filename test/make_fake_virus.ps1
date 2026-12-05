# สร้าง "ไวรัสปลอม" สำหรับทดสอบ USB Guard  -- ไม่มีอันตรายใดๆ
# ทุกไฟล์เป็นแค่ข้อความธรรมดา ไม่มีโค้ดที่ทำงานได้จริง
# วิธีใช้:  powershell -ExecutionPolicy Bypass -File make_fake_virus.ps1 E:\
param([Parameter(Mandatory=$true)][string]$Target)

$Target = $Target.TrimEnd('\')
if (-not (Test-Path $Target)) { Write-Error "ไม่พบ $Target"; exit 1 }
$note = "FAKE TEST FILE for USB Guard - harmless text, not a real program."

# 1) ไฟล์งานจริง ถูกย้ายไปซ่อนในโฟลเดอร์ "_" (แบบไวรัสซ่อนไฟล์)
$hid = Join-Path $Target "_"
New-Item -ItemType Directory $hid -Force | Out-Null
"นี่คือไฟล์งานของคุณ (ต้องถูกกู้กลับมา)" | Set-Content "$hid\MyReport.txt" -Encoding UTF8
New-Item -ItemType Directory "$hid\Photos" -Force | Out-Null
"รูปภาพ (ต้องถูกกู้กลับมา)" | Set-Content "$hid\Photos\holiday.txt" -Encoding UTF8

# 2) ตัว "ไวรัส" ในโฟลเดอร์ซ่อน (เป็นแค่ข้อความ)
"' $note" | Set-Content "$hid\svchost.vbs"
$note | Set-Content "$hid\WindowsServices.exe"
attrib +h +s $hid

# 3) ไฟล์ install ปลอมที่เหลือให้เห็นอันเดียว
$note | Set-Content "$Target\install.exe"

# 4) Shortcut ปลอม (ชี้ไปที่ cmd แต่แค่ echo ข้อความ ไม่ทำอะไร)
$ws = New-Object -ComObject WScript.Shell
$l = $ws.CreateShortcut("$Target\USB Drive.lnk")
$l.TargetPath = "$env:WINDIR\System32\cmd.exe"
$l.Arguments  = "/c echo FAKE TEST SHORTCUT & pause"
$l.IconLocation = "$env:WINDIR\System32\shell32.dll,7"
$l.Save()

# 5) autorun.inf + ไฟล์นามสกุลซ้อน
"[autorun]`r`n; $note`r`nopen=install.exe" | Set-Content "$Target\autorun.inf"
$note | Set-Content "$Target\photo.jpg.exe"

Write-Host "สร้างไวรัสปลอมใน $Target แล้ว"
Write-Host "ที่ควรเกิดหลังสแกน: กักกัน 6 ไฟล์ (svchost.vbs, WindowsServices.exe, install.exe, USB Drive.lnk, autorun.inf, photo.jpg.exe)"
Write-Host "และโฟลเดอร์ _ พร้อม MyReport.txt / Photos ต้องกลับมามองเห็น"
