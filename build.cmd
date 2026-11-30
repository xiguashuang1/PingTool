@echo off
rem ---------------------------------------------------------------
rem  PingTool - build script
rem  Uses only the csc.exe shipped with Windows. No SDK, no NuGet.
rem
rem  NOTE: keep this file pure ASCII, otherwise cmd.exe garbles it.
rem
rem  Two things happen at build time:
rem    1) version + build time are written into the exe (see VERSION.txt)
rem    2) QR code images in sponsor\ are embedded as resources
rem       (images are NOT in the git repo, only the loading code is)
rem ---------------------------------------------------------------
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] csc.exe not found
    exit /b 1
)

rem ---- version ----
set "VER=1.0"
if exist "%~dp0VERSION.txt" (
    for /f "usebackq tokens=* delims=" %%v in ("%~dp0VERSION.txt") do set "VER=%%v"
)

rem ---- build time ----
set "BUILDTS="
for /f "usebackq delims=" %%t in (`powershell -NoProfile -Command "Get-Date -Format 'yyyy-MM-dd HH:mm'"`) do set "BUILDTS=%%t"
if not defined BUILDTS set "BUILDTS=unknown"

set "INFOFILE=%TEMP%\pingtool_buildinfo.txt"
> "%INFOFILE%" echo %VER%^|%BUILDTS%

rem ---- resources: build info + QR images (embedded only if present) ----
set "RES=/resource:"%INFOFILE%",PingTool.buildinfo"
if exist "%~dp0sponsor\wechat.png" set "RES=%RES% /resource:"%~dp0sponsor\wechat.png",PingTool.sponsor.wechat"
if exist "%~dp0sponsor\alipay.png"  set "RES=%RES% /resource:"%~dp0sponsor\alipay.png",PingTool.sponsor.alipay"

echo Building PingTool.exe  (version %VER%, %BUILDTS%) ...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /out:"%~dp0PingTool.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Xml.dll /reference:System.Xml.Linq.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll %RES% "%~dp0src\*.cs"

if errorlevel 1 (
    echo.
    echo [ERROR] build failed
    exit /b 1
)

del "%INFOFILE%" >nul 2>&1

echo.
echo [OK] %~dp0PingTool.exe
endlocal
