@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

set "DOTNET=%~dp0tools\dotnet\dotnet.exe"
if not exist "%DOTNET%" set "DOTNET=dotnet"

echo ============================================================
echo    编译 实时变声器
echo ============================================================
echo   使用 SDK: %DOTNET%
echo.

"%DOTNET%" publish "src\VoiceChanger\VoiceChanger.csproj" -c Release -o "dist" --nologo
if errorlevel 1 (
    echo.
    echo   [失败] 编译出错，请把上面的错误信息发给开发者。
    echo.
    pause
    exit /b 1
)

echo.
echo   正在收集附带文件...
if not exist "dist\vbcable" mkdir "dist\vbcable"
xcopy /y /q "tools\vbcable\*" "dist\vbcable\" >nul 2>&1
copy /y "安装虚拟声卡.bat" "dist\" >nul 2>&1
copy /y "启动变声器.bat" "dist\" >nul 2>&1
copy /y "README.md" "dist\" >nul 2>&1

echo.
echo ============================================================
echo    编译完成 -> %~dp0dist\VoiceChanger.exe
echo.
echo    第一次使用请按顺序：
echo      1. 双击 dist\安装虚拟声卡.bat   (需要 UAC 提权)
echo      2. 重启电脑
echo      3. 双击 dist\启动变声器.bat
echo ============================================================
echo.
pause
endlocal
