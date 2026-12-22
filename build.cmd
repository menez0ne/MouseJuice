@echo off
rem Usa il compilatore C# gia' incluso in Windows: non serve installare nulla.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:x64 /out:MouseJuice.exe /r:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll MouseJuice.cs OtherBrands.cs
