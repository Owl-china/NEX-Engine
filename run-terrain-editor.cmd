@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "project=tools\TileDesk"
set "exe=%project%\bin\Release\net10.0-windows\Nex.TileDesk.exe"
if not exist "%project%\Maps\SK003.map" (
    dotnet run --project "%project%\Extract\Extract.csproj" -c Release -- "%CD%\assets\YR" "%CD%\%project%\Maps\SK003.map"
    if errorlevel 1 goto fail
)
if /i "%~1"=="--check" goto build
if /i "%~1"=="--build" goto build
if exist "%exe%" goto launch
:build
dotnet build "%project%\TileDesk.csproj" -c Release --nologo -v:q
if errorlevel 1 goto fail
if /i "%~1"=="--check" (
    dotnet "%project%\bin\Release\net10.0-windows\Nex.TileDesk.dll" --check
    if errorlevel 1 goto fail
    goto done
)
if /i "%~1"=="--build" shift
:launch
if "%~1"=="" (
    start "" "%exe%"
) else (
    start "" "%exe%" "%~f1"
)
:done
popd
exit /b 0
:fail
popd
if /i not "%~1"=="--check" pause
exit /b 1
