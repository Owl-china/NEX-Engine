@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "root=%~dp0."
if not exist "%root%\Nex.Game\Nex.Game.csproj" set "root=%USERPROFILE%\Desktop\NEX Engine"
if not exist "%root%\Nex.Game\Nex.Game.csproj" goto missing
set "RA2_DIR=%root%\assets\YR"
set "NEX_ASSETS=%root%\assets\mesh\units"
set "game=%root%\Nex.Game\bin\Beta\net10.0"
if not exist "%RA2_DIR%\ra2.mix" goto missing
if /i "%~1"=="--check" goto verify
if not exist "%game%\Nex.exe" goto build
if not exist "%game%\Assets\GroundV4\CliffFaces\A.dds" goto build
goto style

:build
echo 正在构建 NEX Beta ...
dotnet build "%root%\Nex.Game\Nex.Game.csproj" -c Beta -v quiet
if errorlevel 1 goto failed

:style
echo.
echo   NEX   /   BETA     悬崖重制
echo.
echo   A    破碎断块     蓝冰        砌石墙
echo   B    横向层岩     冰架        混凝土
echo   C    垂直岩柱     冰峰        钢板桩
echo   D    斜向片岩     斜裂冰      交叉钢梁
echo   0    原版         Q 退出
echo.
choice /c ABCD0Q /n /m "选择版本  [A B C D 0 Q]  "
if errorlevel 6 exit /b 0
if not errorlevel 1 exit /b 0
set "selected=%errorlevel%"
set "NEX_CLIFF_STYLE=A"
if "%selected%"=="2" set "NEX_CLIFF_STYLE=B"
if "%selected%"=="3" set "NEX_CLIFF_STYLE=C"
if "%selected%"=="4" set "NEX_CLIFF_STYLE=D"
if "%selected%"=="5" set "NEX_CLIFF_STYLE=0"
set "NEX_CLIFF_V2=1"
set "NEX_URBAN_HD=1"
echo.
echo   本次选择 %NEX_CLIFF_STYLE%    退出后不改变默认配置
echo.
echo   1 冰川海岸     2 城市挡墙     3 月球环形山
echo   4 温带林地     5 荒漠断层     6 雪原岩壁
echo   7 港口驳岸     8 瀑布落差     9 海蚀洞
echo   0 游戏主菜单                  Q 返回选版
echo.
choice /c 1234567890Q /n /m "选择实机取景  [1-9 0 Q]  "
if errorlevel 11 goto style
if not errorlevel 1 exit /b 0
set "slot=%errorlevel%"
set "params="
set "NEX_URBAN_VIEW="
if "%slot%"=="1" call :site 80 -94 703 303
if "%slot%"=="2" call :site 89 855 -887 316
if "%slot%"=="3" set "params=--mode lunar --map 2"
if "%slot%"=="4" call :site 42 3464 -893 286
if "%slot%"=="5" call :site 44 -809 -468 296
if "%slot%"=="6" call :site 48 -359 -737 313
if "%slot%"=="7" call :site 65 -1188 220 313
if "%slot%"=="8" call :site 7 -561 485 330
if "%slot%"=="9" call :site 113 21 124 332
pushd "%game%" || goto failed
start "" "Nex.exe" %params%
set "code=%errorlevel%"
popd
if not "%code%"=="0" goto failed
exit /b 0

:site
set "params=--mode urban --map %1"
set "NEX_URBAN_VIEW=%2,%3,%4"
exit /b 0

:verify
if not exist "%game%\Nex.exe" exit /b 2
for %%F in (A B C D IceA IceB IceC IceD Cast) do if not exist "%game%\Assets\GroundV4\CliffFaces\%%F.dds" exit /b 3
for %%F in (Temperate Sandstone Alpine Glacier) do (
    if not exist "%game%\Assets\GroundV4\CliffFaces\Relief\%%F_Color.dds" exit /b 3
    if not exist "%game%\Assets\GroundV4\CliffFaces\Relief\%%F_Profile.png" exit /b 3
)
echo NEX Beta OK
exit /b 0

:missing
if /i "%~1"=="--check" exit /b 4
echo 找不到 NEX Engine 或 assets\YR\ra2.mix。请将此文件放到项目根目录后再试。
pause
exit /b 4

:failed
echo Beta 启动失败，请检查上方提示。
pause
exit /b 1
