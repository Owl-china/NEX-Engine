@echo off
setlocal
cd /d "%~dp0"
set "PY=%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\pythonw.exe"
if not exist "%PY%" set "PY=pythonw.exe"
if exist "local\stop" del "local\stop"
start "" "%PY%" -B "%~dp0journal.py" %1
