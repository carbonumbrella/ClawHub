@echo off
setlocal
set "PATH=C:\AI\dotnet;%PATH%"
dotnet publish "%~dp0src\ClawHub.csproj" -c Release -r win-x64 -p:PublishSingleFile=true --no-self-contained -o "%~dp0publish"
if errorlevel 1 exit /b %errorlevel%

set "ISCC="
if exist "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" set "ISCC=C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "C:\Program Files\Inno Setup 6\ISCC.exe" set "ISCC=C:\Program Files\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if defined ISCC (
    "%ISCC%" "%~dp0installer\ClawHub.iss"
    if errorlevel 1 exit /b %errorlevel%
)
endlocal
