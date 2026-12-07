@echo off
setlocal
cd /d "%~dp0"
dotnet build src\ClawHub.csproj -c Release -o publish
if errorlevel 1 (
    echo Build failed!
    exit /b 1
)
echo Build OK: publish\ClawHub.exe
