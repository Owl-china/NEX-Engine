@echo off
setlocal
set "RA2_DIR=%~dp0assets\YR"
pushd "%~dp0Nex.Game\bin\Beta\net10.0" || exit /b 1
start "" "Nex.exe" --mode provingground --map 179 --reveal 1 --weather clear
popd
endlocal
