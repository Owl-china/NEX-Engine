@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "ZIP=NEX-Beta-20261224-win-x64.zip"
if exist "%ZIP%" goto verify
if not exist "%ZIP%.001" goto missing
if not exist "%ZIP%.002" goto missing
if exist "%ZIP%.tmp" goto exists
echo Joining both parts. Please wait...
copy /b /-y "%ZIP%.001"+"%ZIP%.002" "%ZIP%.tmp" >nul || goto fail
set "CHECK=%ZIP%.tmp"
call :check || goto fail
ren "%ZIP%.tmp" "%ZIP%" || goto fail
goto ok
:verify
set "CHECK=%ZIP%"
call :check || goto fail
:ok
echo Verified. Extract %ZIP% and open the launcher.
popd
pause
exit /b 0
:check
echo Verifying SHA-256...
powershell.exe -NoProfile -NonInteractive -Command "if ([BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash([IO.File]::OpenRead([IO.Path]::GetFullPath($env:CHECK)))).Replace('-','') -ne 'DF12B5C1CA207AF855190FBA2F67A99FA1D2358A91B3C0AE514620A8209B049C') {exit 1}"
exit /b %errorlevel%
:missing
echo Both .001 and .002 files must be in the same folder.
goto end
:exists
echo A previous .tmp file exists. Use a new folder.
goto end
:fail
echo Check failed. Verify free space and download both parts into a new folder.
:end
popd
pause
exit /b 1

