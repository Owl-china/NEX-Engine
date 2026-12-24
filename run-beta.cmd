@echo off
rem NEX Engine beta (development) - build and launch
setlocal
set "RA2_DIR=%~dp0assets\YR"
if not exist "%RA2_DIR%\ra2.mix" (
  echo [NEX] Missing assets\YR\ra2.mix
  exit /b 1
)
cd /d "%~dp0"
echo [NEX] building Beta ...
dotnet build "Nex.Game\Nex.Game.csproj" -c Beta -v minimal
if errorlevel 1 (
  echo [NEX] Beta build failed
  exit /b 1
)
pushd "Nex.Game\bin\Beta\net10.0"
start "" Nex.exe
popd
endlocal
