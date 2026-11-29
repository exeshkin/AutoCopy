@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
    echo dotnet SDK not found. Install the .NET SDK or build with build-direct.cmd
    exit /b 1
)
dotnet build Autocopy.csproj -c Release -nologo -v:minimal -o dist
if errorlevel 1 (
    echo.
    echo BUILD FAILED
    exit /b 1
)
echo.
echo OK: %~dp0dist\Autocopy.exe
