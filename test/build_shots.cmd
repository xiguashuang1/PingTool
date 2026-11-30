@echo off
rem Build the screenshot generator (not part of the product).
setlocal
set "ROOT=%~dp0.."
cd /d "%ROOT%"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

set "RES="
set "INFOFILE=%TEMP%\pingtool_buildinfo.txt"
> "%INFOFILE%" echo 1.0^|test
set "RES=/resource:"%INFOFILE%",PingTool.buildinfo"
if exist "%ROOT%\sponsor\wechat.png" set "RES=%RES% /resource:"%ROOT%\sponsor\wechat.png",PingTool.sponsor.wechat"
if exist "%ROOT%\sponsor\alipay.png"  set "RES=%RES% /resource:"%ROOT%\sponsor\alipay.png",PingTool.sponsor.alipay"

echo Building make_screenshots.exe ...
"%CSC%" /nologo /target:exe /platform:anycpu /codepage:65001 /out:"%~dp0make_screenshots.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Xml.dll /reference:System.Xml.Linq.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "%ROOT%\src\Models.cs" "%ROOT%\src\TextParser.cs" "%ROOT%\src\TargetExtractor.cs" "%ROOT%\src\FileHelper.cs" "%ROOT%\src\XlsxReader.cs" "%ROOT%\src\XlsxWriter.cs" "%ROOT%\src\XlsxEditor.cs" "%ROOT%\src\IpListLoader.cs" "%ROOT%\src\WriteBack.cs" "%ROOT%\src\NicConfig.cs" "%ROOT%\src\Elevation.cs" "%ROOT%\src\Traceroute.cs" "%ROOT%\src\Sniffer.cs" "%ROOT%\src\ArpScanner.cs" "%ROOT%\src\PingEngine.cs" "%ROOT%\src\ScanRunner.cs" "%ROOT%\src\Exporter.cs" "%ROOT%\src\ConsoleUtil.cs" "%ROOT%\src\CliRunner.cs" "%ROOT%\src\Out.cs" "%ROOT%\src\HelpText.cs" "%ROOT%\src\SponsorTab.cs" "%ROOT%\src\GuiMainForm.cs" %RES% "%~dp0make_screenshots.cs"

if errorlevel 1 (
    echo [ERROR] screenshot tool build failed
    exit /b 1
)
echo [OK] make_screenshots.exe
endlocal
