@echo off
setlocal
cd /d "%~dp0"
dotnet build "tools\RulePanel\RulePanel.csproj" -c Release -p:NuGetAudit=false -v:q
if errorlevel 1 (pause & exit /b 1)
start "" "tools\RulePanel\bin\Release\net10.0-windows\Nex.RulePanel.exe" "%~dp0."

