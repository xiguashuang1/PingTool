@echo off
rem ---------------------------------------------------------------
rem  Ping batch tool - build script
rem  Uses only the csc.exe shipped with Windows. No SDK, no NuGet.
rem  NOTE: keep this file pure ASCII so cmd.exe never garbles it.
rem ---------------------------------------------------------------
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] csc.exe not found
    exit /b 1
)

echo Building PingTool.exe ...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /out:"%~dp0PingTool.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Xml.dll /reference:System.Xml.Linq.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "%~dp0src\*.cs"

if errorlevel 1 (
    echo.
    echo [ERROR] build failed
    exit /b 1
)

echo.
echo [OK] %~dp0PingTool.exe
endlocal
