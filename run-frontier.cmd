@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "root=%~dp0."
set "RA2_DIR=%root%\assets\YR"
set "out=%root%\Nex.Game\bin\FrontierBuild\current"
set "game=%out%\bin\Nex.Game\beta"
if not exist "%RA2_DIR%\ra2.mix" (
    echo [NEX] Missing assets\YR\ra2.mix
    exit /b 1
)
set "site="
for %%i in (1 2 3 4 5 6 7 8 9) do if "%~1"=="%%i" set "site=%%i"
if not exist "%game%\Nex.exe" goto build
if not exist "%game%\Assets\WeatherOcean\StoneGardens.coverage" goto build
if not exist "%game%\Assets\LabMountains\0.small.dds" goto build
if not exist "%game%\Assets\IceArt\berg0.dds" goto build
for %%F in (Temperate Sandstone Alpine Glacier) do (
    if exist "%root%\Nex.Game\Assets\GroundV4\CliffFaces\Relief\%%F_Color.dds" if not exist "%game%\Assets\GroundV4\CliffFaces\Relief\%%F_Color.dds" goto build
    if exist "%root%\Nex.Game\Assets\GroundV4\CliffFaces\Relief\%%F_Profile.png" if not exist "%game%\Assets\GroundV4\CliffFaces\Relief\%%F_Profile.png" goto build
)
if /i "%~1"=="--build" goto build
goto launch
:build
dotnet build "%root%\Nex.Game\Nex.Game.csproj" -c Beta --artifacts-path "%out%" -p:NuGetAudit=false -v quiet
if errorlevel 1 exit /b 1
:launch
if not exist "%game%\Nex.exe" exit /b 1
pushd "%game%" || exit /b 1
if /i "%~1"=="--check" (
    if not exist "rules\rulesmd.beta.ini" exit /b 1
    findstr /L /C:"[Frontier]" "rules\rulesmd.beta.ini" >nul || exit /b 1
    echo [NEX] Frontier Beta ready.
) else (
    if defined site (
        start "" "Nex.exe" --mode frontier --map %site%
    ) else (
        start "" "Nex.exe" --mode frontiersetup
    )
)
popd
endlocal
