@echo off
rem Builds bin\ClaudeSessionOverlay.exe with the C# compiler that ships with Windows. Nothing to install.
setlocal
cd /d "%~dp0"
set NET=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist bin mkdir bin
"%NET%\csc.exe" /nologo /optimize+ /warn:4 /codepage:65001 /target:winexe /out:bin\ClaudeSessionOverlay.exe /win32icon:icon.ico /lib:"%NET%\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll src\*.cs
exit /b %ERRORLEVEL%
