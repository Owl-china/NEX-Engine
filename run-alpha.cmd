@echo off
setlocal
set "RA2_DIR=%~dp0assets\YR"
if not exist "%RA2_DIR%\ra2.mix" (
  echo [NEX] Missing assets\YR\ra2.mix
  exit /b 1
)
cd /d "%~dp0" || exit /b 1
dotnet build "Nex.Game\Nex.Game.csproj" -c Alpha -p:NuGetAudit=false -v quiet || exit /b 1
cd /d "Nex.Game\bin\Alpha\net10.0" || exit /b 1
start "" Nex.exe
