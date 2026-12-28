@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "root=%~dp0."
set "RA2_DIR=%root%\assets\YR"
set "out=%root%\Nex.Game\bin\FrontierBuild\current"
set "game=%out%\bin\Nex.Game\beta"
if /i "%~1"=="--build" goto build
if exist "%game%\Volcanic\frontier-volcano.ini" goto ready
:build
dotnet build "%root%\Nex.Game\Nex.Game.csproj" -c Beta --artifacts-path "%out%" -p:NuGetAudit=false -v quiet
if errorlevel 1 exit /b 1
:ready
call "%root%\run-frontier.cmd" --check
if errorlevel 1 exit /b 1
if not exist "%game%\Volcanic\frontier-volcano.ini" exit /b 1
findstr /L /C:"[Ember]" "%game%\Volcanic\frontier-volcano.ini" >nul || exit /b 1
if /i "%~1"=="--check" (
    echo [NEX] Ember volcano ready.
    exit /b 0
)
pushd "%game%" || exit /b 1
start "" "Nex.exe" --mode frontier --map 4 --layout volcano
set "rc=%errorlevel%"
popd
exit /b %rc%
