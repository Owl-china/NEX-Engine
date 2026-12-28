@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "root=%~dp0."
if not exist "%root%\Nex.Game\Nex.Game.csproj" set "root=%USERPROFILE%\Desktop\NEX Engine"
set "RA2_DIR=%root%\assets\YR"
set "game=%root%\Nex.Game\bin\PowerAB\net10.0"
if not exist "%RA2_DIR%\ra2.mix" goto missing
cd /d "%root%" || goto missing
if /i "%~1"=="--check" goto check
if /i "%~1"=="--build" goto build
if exist "%game%\Nex.exe" goto launch
:build
dotnet build "Nex.Game\Nex.Game.csproj" -c Beta -p:OutputPath=bin/PowerAB/net10.0/ -p:IntermediateOutputPath=obj/PowerAB/net10.0/ -p:BuildInParallel=false -p:NuGetAudit=false -v minimal
if errorlevel 1 goto failed
:launch
if /i "%~1"=="--menu" (
  start "" "%game%\Nex.exe" --mode menu
  exit /b 0
)
set "pick="
for %%N in (1 2 3 4) do if "%~1"=="%%N" set "pick=--weapon %%N"
set "look="
for %%V in (A B AB) do if /i "%~2"=="%%V" set "look=--variant %%V"
start "" "%game%\Nex.exe" --mode superpowers --reveal 1 --weather clear %pick% %look%
exit /b 0
:check
if not exist "%game%\Nex.exe" exit /b 2
if not exist "%game%\Nex.Engine.dll" exit /b 3
if not exist "%root%\rules\rulesmd.beta.ini" exit /b 4
echo NEX PowerAB ready.
exit /b 0
:missing
echo Unable to locate NEX Engine and its local assets.
exit /b 5
:failed
echo Unable to build NEX PowerAB.
exit /b 6
