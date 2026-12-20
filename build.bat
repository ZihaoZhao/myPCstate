@echo off
chcp 65001 >nul
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" goto nocsc
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /utf8output /win32icon:"%~dp0app.ico" /out:"%~dp0FloatMonitor.exe" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll "%~dp0src\FloatMonitor.cs"
if errorlevel 1 goto failed
echo [OK] 编译完成: %~dp0FloatMonitor.exe
exit /b 0
:nocsc
echo [X] 找不到 csc.exe，请确认系统已安装 .NET Framework 4.x
exit /b 1
:failed
echo [X] 编译失败
exit /b 1
