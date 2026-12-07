@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

echo Running ClawHub compatibility probe...
echo.

"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "Unblock-File -Path '%~dp0Test-ClawHubCompat.ps1' -ErrorAction SilentlyContinue"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0Test-ClawHubCompat.ps1"

echo.
if errorlevel 1 (
    echo Probe finished with error %errorlevel%.
) else (
    echo Done. Send the generated ClawHub-Compat_*.txt file from this folder.
)
pause
