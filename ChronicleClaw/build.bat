@echo off
chcp 65001 >nul
setlocal EnableDelayedExpansion
cd /d "%~dp0"

echo ============================================
echo  ChronicleClaw 史钳 · 编译并部署
echo ============================================

where dotnet >nul 2>nul
if errorlevel 1 (
  echo.
  echo [X] 未找到 dotnet 命令。请先安装 .NET SDK（8.0 或更新）：
  echo     https://dotnet.microsoft.com/download
  echo.
  pause
  exit /b 1
)

set "WBROOT=%~1"
if not "!WBROOT!"=="" (
  if "!WBROOT:~-1!" neq "\" set "WBROOT=!WBROOT!\"
) else (
  set "DIR=%CD%"
  for %%n in (1 2 3 4) do (
    if not defined WBROOT (
      if exist "!DIR!\worldbox_Data\Managed" set "WBROOT=!DIR!\"
      cd /d "!DIR!\.."
      set "DIR=!CD!"
    )
  )
  cd /d "%~dp0"
)

if "!WBROOT!"=="" (
  echo.
  echo [X] 未自动找到游戏根目录。请运行：
  echo     build.bat "E:\SteamLibrary\steamapps\common\worldbox"
  echo.
  pause
  exit /b 2
)

if not exist "!WBROOT!worldbox_Data\Managed" (
  echo [X] 目录看起来不是 WorldBox 游戏根目录：!WBROOT!
  pause
  exit /b 2
)

set "NML_OK=0"
if exist "!WBROOT!worldbox_Data\StreamingAssets\mods\NeoModLoader.dll" set "NML_OK=1"
if exist "!WBROOT!Mods\NML\NeoModLoader.dll" set "NML_OK=1"
if "!NML_OK!"=="0" (
  echo.
  echo [!] 在 !WBROOT! 下没找到 NeoModLoader.dll，请先按 INSTALL.md 安装 NML 并启动一次游戏。
  pause
  exit /b 2
)

echo [1/2] 编译中（游戏根目录：!WBROOT!）...
dotnet build ChronicleClaw.csproj -c Release -v minimal -p:WB="!WBROOT!"
if errorlevel 1 (
  echo.
  echo [X] 编译失败。请查看上面的报错信息。
  echo.
  pause
  exit /b 1
)

echo [2/2] 复制到 !WBROOT!Mods\ChronicleClaw ...
if not exist "!WBROOT!Mods\ChronicleClaw" mkdir "!WBROOT!Mods\ChronicleClaw"
copy /y "bin\Release\ChronicleClaw.dll" "!WBROOT!Mods\ChronicleClaw\ChronicleClaw.dll" >nul
copy /y "mod.json" "!WBROOT!Mods\ChronicleClaw\mod.json" >nul
for %%p in (icon.png crab.png crab_96.png crab_small.png) do (
  if exist "%%p" copy /y "%%p" "!WBROOT!Mods\ChronicleClaw\%%p" >nul
)

echo.
echo [OK] 完成：!WBROOT!Mods\ChronicleClaw\
echo      请完全退出游戏再启动（NML 只在启动时加载 DLL）。进世界按 F9 打开编年史窗口。
echo.
pause
