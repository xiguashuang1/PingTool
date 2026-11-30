@echo off
rem Build the cross-validation dump helper (not part of the product).
setlocal
set "ROOT=%~dp0.."
cd /d "%ROOT%"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

echo Building xval_dump.exe ...
"%CSC%" /nologo /target:exe /platform:anycpu /codepage:65001 /out:"%~dp0xval_dump.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Xml.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll "%ROOT%\src\Models.cs" "%ROOT%\src\TextParser.cs" "%ROOT%\src\TargetExtractor.cs" "%ROOT%\src\FileHelper.cs" "%ROOT%\src\XlsxReader.cs" "%ROOT%\src\XlsxWriter.cs" "%ROOT%\src\XlsxEditor.cs" "%ROOT%\src\IpListLoader.cs" "%ROOT%\src\WriteBack.cs" "%ROOT%\src\NicConfig.cs" "%ROOT%\src\Elevation.cs" "%~dp0xval_dump.cs"

if errorlevel 1 (
    echo [ERROR] xval dump build failed
    exit /b 1
)
echo [OK] xval_dump.exe
endlocal
