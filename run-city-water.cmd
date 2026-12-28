@echo off
setlocal
set "RA2_DIR=%~dp0assets\YR"
set "NEX_SEA_TRIAL="
set "NEX_URBAN_VIEW=180,850,143"
if not exist "%RA2_DIR%\ra2.mix" (
  echo Cannot locate the YR data folder at "%RA2_DIR%".
  pause
  exit /b 1
)
pushd "%~dp0Nex.Game\bin\Beta\net10.0" || exit /b 1
start "" "Nex.exe" --mode urban --map 91 --reveal 1 --weather clear
popd
endlocal
