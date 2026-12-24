@echo off
setlocal
set "RA2_DIR=%~dp0assets\YR"
cd /d "%~dp0"
dotnet build "Nex.Game\Nex.Game.csproj" -c Beta -v quiet -p:BaseOutputPath=bin/MountainLab/ || exit /b 1
pushd "Nex.Game\bin\MountainLab\Beta\net10.0" || exit /b 1
start "" Nex.exe --mode provingground --map 212 --weather clear
popd
endlocal
