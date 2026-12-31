@echo off
setlocal
pushd "%~dp0.."
set "FW=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
set "MODE=/target:winexe /out:ForkGauge.exe"
if /i "%~1"=="side" set "MODE=/target:winexe /out:ForkGaugePreview.exe"
if /i "%~1"=="local" exit /b 2
if /i "%~1"=="check" set "MODE=/target:exe /define:PREVIEW /out:DesktopCheck.exe"
"%FW%\csc.exe" /nologo %MODE% /optimize+ /codepage:65001 /win32manifest:desktop\app.manifest /reference:"%FW%\WPF\WindowsBase.dll" /reference:"%FW%\WPF\PresentationCore.dll" /reference:"%FW%\WPF\PresentationFramework.dll" /reference:Microsoft.VisualBasic.dll /reference:System.Xaml.dll /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll /reference:System.Security.dll desktop\*.cs
if errorlevel 1 (
  popd
  exit /b 1
)
if /i "%~1"=="run" start "" "%CD%\ForkGauge.exe"
if /i "%~1"=="check" (
  DesktopCheck.exe %2
  if errorlevel 1 exit /b 1
)
popd
