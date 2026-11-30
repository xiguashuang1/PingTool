@echo off
rem Build the GUI automation test harness (not part of the product).
setlocal
set "ROOT=%~dp0.."
cd /d "%ROOT%"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

rem embed the same resources as the product build (build info + QR images)
set "RES="
set "INFOFILE=%TEMP%\pingtool_buildinfo.txt"
for /f "usebackq tokens=* delims=" %%v in ("%ROOT%\VERSION.txt") do set "VER=%%v"
if not defined VER set "VER=1.0"
> "%INFOFILE%" echo %VER%^|test
set "RES=/resource:"%INFOFILE%",PingTool.buildinfo"
if exist "%ROOT%\sponsor\wechat.png" set "RES=%RES% /resource:"%ROOT%\sponsor\wechat.png",PingTool.sponsor.wechat"
if exist "%ROOT%\sponsor\alipay.png"  set "RES=%RES% /resource:"%ROOT%\sponsor\alipay.png",PingTool.sponsor.alipay"

echo Building PingTool.Test.exe ...
"%CSC%" /nologo /target:exe /platform:anycpu /codepage:65001 /out:"%~dp0PingTool.Test.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Xml.dll /reference:System.Xml.Linq.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "%ROOT%\src\Models.cs" "%ROOT%\src\TextParser.cs" "%ROOT%\src\TargetExtractor.cs" "%ROOT%\src\FileHelper.cs" "%ROOT%\src\XlsxReader.cs" "%ROOT%\src\XlsxWriter.cs" "%ROOT%\src\XlsxEditor.cs" "%ROOT%\src\IpListLoader.cs" "%ROOT%\src\WriteBack.cs" "%ROOT%\src\PingEngine.cs" "%ROOT%\src\ArpScanner.cs" "%ROOT%\src\HelpText.cs" "%ROOT%\src\SponsorTab.cs" "%ROOT%\src\Traceroute.cs" "%ROOT%\src\NicConfig.cs" "%ROOT%\src\Elevation.cs" "%ROOT%\src\Sniffer.cs" "%ROOT%\src\ScanRunner.cs" "%ROOT%\src\Exporter.cs" "%ROOT%\src\ConsoleUtil.cs" "%ROOT%\src\CliRunner.cs" "%ROOT%\src\Out.cs" "%ROOT%\src\GuiMainForm.cs" %RES% "%~dp0TestMain.cs"

if errorlevel 1 (
    echo [ERROR] test build failed
    exit /b 1
)
echo [OK] PingTool.Test.exe
endlocal
