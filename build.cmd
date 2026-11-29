@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
    echo dotnet SDK not found. Install the .NET SDK.
    exit /b 1
)
rem The version grows with every commit: 1.0.<commit count>; the short hash goes to the About window
set VER=1.0.0
set SHA=
for /f %%i in ('git rev-list --count HEAD 2^>nul') do set VER=1.0.%%i
for /f %%i in ('git rev-parse --short HEAD 2^>nul') do set SHA=%%i
set INFO=%VER%
if not "%SHA%"=="" set INFO=%VER% (%SHA%)
echo Autocopy %INFO%
dotnet build Autocopy.csproj -c Release -nologo -v:minimal -p:Version=%VER% -p:InformationalVersion="%INFO%" -o dist
if errorlevel 1 (
    echo.
    echo BUILD FAILED
    exit /b 1
)
echo.
echo OK: %~dp0dist\Autocopy.exe
