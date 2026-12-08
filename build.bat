@echo off
rem Build UsbGuard.exe using the C# compiler that ships with Windows (.NET Framework 4.x)
rem Usage: build.bat [output.exe]   (default: dist\UsbGuard.exe)
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
set OUT=%~1
if "%OUT%"=="" set OUT=dist\UsbGuard.exe
for %%I in ("%OUT%") do if not exist "%%~dpI" mkdir "%%~dpI"
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /win32manifest:src\app.manifest /win32icon:src\app.ico /resource:src\app.ico,UsbGuard.app.ico /out:"%OUT%" /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll src\*.cs
