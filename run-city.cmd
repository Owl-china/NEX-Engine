@echo off
setlocal
cd /d "%~dp0"
set "RA2_DIR=%~dp0assets\YR"
set "SITE=%~1"
if not defined SITE set "SITE=25"
if not exist "Nex.Game\bin\Beta\net10.0\Nex.exe" (
  dotnet build Nex.Game\Nex.Game.csproj -c Beta -v minimal
  if errorlevel 1 exit /b 1
)
start "" "Nex.Game\bin\Beta\net10.0\Nex.exe" --mode citygallery --map "%SITE%"
endlocal
