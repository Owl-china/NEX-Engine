@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "editor=tools\CampaignInspector"
if exist "Nex.Game\bin\TriggerBeta\Nex.dll" goto editor
dotnet build "Nex.Game\Nex.Game.csproj" -c Beta -p:OutputPath=bin/TriggerBeta/ -p:CreateHardLinksForAdditionalFilesIfPossible=true -p:NuGetAudit=false -v:q
if errorlevel 1 goto failed
:editor
dotnet build "%editor%\Editor.csproj" -c Release -v:q --nologo
if errorlevel 1 goto failed
set "app=%editor%\bin\Release\net10.0"
dotnet "%app%\Nex.NativeGround.dll" "%app%\CampaignInspector.html"
if errorlevel 1 goto failed
if /i "%~1"=="--check" goto done
start "" "%CD%\%app%\CampaignInspector.html"
:done
popd
exit /b 0
:failed
popd
if /i not "%~1"=="--check" pause
exit /b 1
