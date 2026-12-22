@echo off
rem Prove dei protocolli con mouse simulati.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /platform:x64 /main:Tests /out:tests\Tests.exe /r:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll MouseJuice.cs OtherBrands.cs tests\Tests.cs && tests\Tests.exe
