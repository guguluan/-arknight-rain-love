@echo off
rem Build with the compiler that ships inside .NET Framework 4.8.
rem No Visual Studio / .NET SDK required.
rem Target is winexe: double-clicking gives a tray icon, no console window.
setlocal
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set CSC=%FW%\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [ERROR] csc.exe not found - .NET Framework 4.8 is required.
  exit /b 1
)
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 ^
  /out:ak-rain.exe ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll ^
  /r:System.Web.Extensions.dll ^
  /r:System.Windows.Forms.dll ^
  /r:"%FW%\System.Xaml.dll" ^
  /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\WindowsBase.dll" ^
  src\*.cs
if errorlevel 1 (
  echo [ERROR] build failed
  exit /b 1
)
echo [OK] ak-rain.exe built
