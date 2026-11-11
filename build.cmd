@echo off
setlocal
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe

"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /out:DeskHud.exe ^
 /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll ^
 src\Program.cs src\HudForm.cs src\SystemStats.cs src\GpuStats.cs src\PingStats.cs src\MetricsLog.cs src\TodoStore.cs src\Config.cs src\HidBattery.cs

if errorlevel 1 (
  echo.
  echo Build failed.
  exit /b 1
)
echo Built: DeskHud.exe
