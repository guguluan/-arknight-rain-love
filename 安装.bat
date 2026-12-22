@echo off
title ak-rain 安装程序
setlocal
cd /d "%~dp0"

echo ============================================
echo   ak-rain 安装程序
echo ============================================
echo.

set "DEST=%LOCALAPPDATA%\ak-rain"
if not "%~1"=="" set "DEST=%~1"

echo 安装到: %DEST%
echo.
set /p OK="确认安装？(Y/n) "
if /i "%OK%"=="n" (
  echo 已取消。
  pause
  exit /b 1
)

echo.
echo [1/3] 复制文件...
if not exist "%DEST%" mkdir "%DEST%"
if not exist "%DEST%\music" mkdir "%DEST%\music"

copy /y "ak-rain.exe" "%DEST%\" >nul || goto :fail
copy /y "config.json" "%DEST%\" >nul || goto :fail
copy /y "music\rain.mp3" "%DEST%\music\" >nul || goto :fail
copy /y "music\guanyu.mp3" "%DEST%\music\" >nul || goto :fail
copy /y "使用说明.txt" "%DEST%\" >nul 2>nul
copy /y "Windows拦截解决.txt" "%DEST%\" >nul 2>nul
copy /y "启动.bat" "%DEST%\" >nul 2>nul
if exist "versions" xcopy /e /i /y /q "versions" "%DEST%\versions\" >nul 2>nul

echo [2/3] 解除文件锁定...
powershell -NoProfile -Command "Get-ChildItem -LiteralPath '%DEST%' -Recurse -File | Unblock-File" >nul 2>nul

echo [3/3] 创建桌面快捷方式...
powershell -NoProfile -Command $s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Desktop')+'\ak-rain.lnk'); $s.TargetPath='%DEST%\启动.bat'; $s.WorkingDirectory='%DEST%'; $s.IconLocation='%DEST%\ak-rain.exe,0'; $s.Description='ak-rain 明日方舟雨爱工具'; $s.Save() >nul 2>nul

echo.
echo ============================================
echo   安装完成
echo ============================================
echo.
echo   安装位置: %DEST%
echo   桌面快捷方式: ak-rain
echo.
echo   首次运行若被 SmartScreen 拦，
echo   点「更多信息」再点「仍要运行」即可。
echo   详见 Windows拦截解决.txt
echo.
set /p RUN="现在启动？(Y/n) "
if /i not "%RUN%"=="n" start "" "%DEST%\启动.bat"
exit /b 0

:fail
echo.
echo [错误] 文件复制失败。
echo 请检查是否有权限写入 %DEST% ，或该目录下程序正在运行。
pause
exit /b 1