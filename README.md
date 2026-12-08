# USB Guard

โปรแกรมป้องกันและล้างไวรัสจากแฟลชไดรฟ์สำหรับ Windows ตัวเล็ก ไม่หนักเครื่อง ใช้ง่ายสำหรับคนทั่วไป

<img src="src/app_preview.png" width="96" alt="USB Guard icon">

## ทำอะไรได้บ้าง
| ประเภท | อาการ | USB Guard จัดการ |
|---|---|---|
| ไวรัสซ่อนไฟล์ (Shortcut virus) | ไฟล์หาย เหลือแต่ shortcut | กักไวรัส + กู้ไฟล์กลับมา |
| ไฟล์ install / setup ปลอม | มีไฟล์แปลกโผล่ในแฟลชไดรฟ์ | กักไฟล์ |
| autorun.inf | รันเองตอนเสียบ | ปิด AutoRun + ฉีดวัคซีน |
| ไฟล์ปลอมนามสกุล | `รูป.jpg.exe` | กักไฟล์ + แสดงนามสกุลไฟล์เสมอ |
| สคริปต์ .vbs / .js / .bat | ตัวการหลักของไวรัสซ่อนไฟล์ | กักไฟล์ + บล็อก Windows Script Host |
| ไวรัสที่ฝังในเครื่องแล้ว | เสียบตัวไหนก็ติด | หยุด process + ลบ startup |
| เบราว์เซอร์ถูกแอบเปลี่ยน | เด้งไปเว็บโฆษณา | แก้ shortcut เบราว์เซอร์ |
| Adware / โปรแกรมพ่วง | โปรแกรมที่ไม่ได้ตั้งใจลง | เอาออกจาก startup + แนะนำให้ถอน |
| โปรแกรมแอบขุดเหมือง | เครื่องช้า CPU เต็ม | หยุดและกักไฟล์ |

ไวรัสร้ายแรง (ตัวขโมยรหัส, ransomware) ให้ Windows Defender ดูแล ซึ่ง USB Guard สั่งให้ตรวจซ้ำได้

## วิธีใช้
1. เปิด `UsbGuard.exe` (จะขอสิทธิ์ admin)
2. โปรแกรมอยู่ที่ถาดไอคอนมุมขวาล่าง และเปิดเองทุกครั้งที่เปิดเครื่อง
3. เสียบแฟลชไดรฟ์ → สแกนและล้างให้อัตโนมัติ พร้อมแจ้งเตือน

ไฟล์ที่จับได้ถูกย้ายไปที่ `C:\ProgramData\UsbGuard\Quarantine` (ไม่ได้ลบถาวร) และมี log ที่ `C:\ProgramData\UsbGuard\UsbGuard.log`

รองรับ Windows 10 / 11 (Windows 7 / 8 ใช้ได้บางส่วน ต้องมี .NET Framework 4.x)

## Build
ใช้ `csc.exe` ที่มากับ Windows ไม่ต้องลง Visual Studio หรือ .NET SDK
```
.\build.bat
```
ได้ไฟล์ `dist\UsbGuard.exe`

## ออกเวอร์ชันใหม่
1. แก้ `AppInfo.Version` ใน `src\UsbGuard.cs` แล้ว commit + push
2. รัน `tools\release.ps1 -Notes "สิ่งที่เปลี่ยน"` (เปิด USB Guard ค้างไว้ได้ build แยกไว้ที่ `dist\release`)
   สคริปต์จะ build, ทำ zip, คำนวณ SHA-256 และสร้าง GitHub Release ให้
3. โปรแกรมของผู้ใช้จะเจออัปเดตเองภายในวันนั้น (เช็กวันละครั้ง) แล้วตรวจ SHA-256 ก่อนติดตั้ง

## ทดสอบ
- `test\make_fake_virus.ps1 <path>` สร้างไวรัสปลอม (ไฟล์ข้อความธรรมดา ไม่มีอันตราย)
- `test\sim_usb.ps1 infect | plug | unplug | delete` จำลองแฟลชไดรฟ์ด้วยไดรฟ์เสมือน (VHD, ต้องใช้ admin)
- `UsbGuard.exe /scan <path>` สแกนโฟลเดอร์จาก command line (exit code 1 = เจอภัย)
- `tools\make_icon.ps1` สร้างไอคอนใหม่

---
Credit by Win and the Gank
