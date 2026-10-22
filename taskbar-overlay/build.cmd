@echo off
rem Builds TaskbarOverlay.exe with the C# compiler bundled in Windows (.NET Framework 4.x). No SDK needed.
setlocal
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
cd /d "%~dp0"
if not exist bin mkdir bin
"%FW%\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /out:bin\TaskbarOverlay.exe ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" /r:"%FW%\WPF\WindowsBase.dll" ^
  src\TaskbarOverlay.cs
