@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "root=%~dp0."
if not exist "%root%\Nex.Game\Nex.Game.csproj" set "root=%USERPROFILE%\Desktop\NEX Engine"
set "RA2_DIR=%root%\assets\YR"
set "NEX_ASSETS=%root%\assets\mesh\units"
set "game=%root%\Nex.Game\bin\VolcanicBeta"
if not exist "%RA2_DIR%\ra2.mix" goto missing
if /i "%~1"=="--check" goto check
if not exist "%game%\Nex.exe" goto build
if /i "%~1"=="--build" goto build
goto launch
:build
dotnet build "%root%\Nex.Game\Nex.Game.csproj" -c Beta -p:OutputPath=bin\VolcanicBeta -v quiet
if errorlevel 1 goto missing
:launch
set "mode=volcanic"
set "site=1"
if /i "%~1"=="drill" set "mode=volcanicdrill"
if "%~1"=="2" set "site=2"
if "%~1"=="3" set "site=3"
if "%~1"=="4" set "site=4"
if "%~1"=="5" set "site=5"
if "%~1"=="6" set "site=6"
if "%~1"=="7" set "site=7"
if "%~1"=="8" set "site=8"
if "%~1"=="9" set "site=9"
pushd "%game%" || goto missing
start "" "Nex.exe" --mode %mode% --map %site% --reveal 1 --weather clear
popd
exit /b 0
:check
if not exist "%game%\Nex.exe" exit /b 2
if not exist "%game%\rules\rulesmd.beta.ini" exit /b 3
exit /b 0
:missing
echo Cannot start NEX VolcanicBeta. Check NEX Engine and the YR data folder.
pause
exit /b 1
