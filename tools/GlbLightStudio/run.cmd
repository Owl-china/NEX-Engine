@echo off
setlocal
pushd "%~dp0"
dotnet build "Studio.csproj" -c Beta --artifacts-path "%~dp0local\build" -p:NuGetAudit=false -p:UseSharedCompilation=false --nologo
if errorlevel 1 (
    popd
    pause
    exit /b 1
)
start "" "%~dp0local\build\bin\Studio\beta\NEX.LightStudio.exe" --workspace "%~dp0." %*
popd
