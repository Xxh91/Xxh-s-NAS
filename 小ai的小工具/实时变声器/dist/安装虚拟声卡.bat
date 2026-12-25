@echo off
chcp 65001 >nul
title 安装 VB-CABLE 虚拟声卡
setlocal EnableDelayedExpansion

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo.
    echo   正在请求管理员权限，请在弹窗中点「是」...
    echo.
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

set "HERE=%~dp0"
set "SETUP="
if exist "%HERE%vbcable\VBCABLE_Setup_x64.exe" set "SETUP=%HERE%vbcable\VBCABLE_Setup_x64.exe"
if not defined SETUP if exist "%HERE%tools\vbcable\VBCABLE_Setup_x64.exe" set "SETUP=%HERE%tools\vbcable\VBCABLE_Setup_x64.exe"
if not defined SETUP if exist "%HERE%..\tools\vbcable\VBCABLE_Setup_x64.exe" set "SETUP=%~dp0..\tools\vbcable\VBCABLE_Setup_x64.exe"

cls
echo ============================================================
echo    VB-CABLE 虚拟声卡 一键安装
echo ============================================================
echo.

if not defined SETUP (
    echo   [错误] 找不到 VBCABLE_Setup_x64.exe
    echo.
    echo   请手动到 https://vb-audio.com/Cable/ 下载 VBCABLE_Driver_Pack
    echo   解压后运行里面的 VBCABLE_Setup_x64.exe
    echo.
    pause
    exit /b 1
)

echo   安装包位置: %SETUP%
echo.
echo   ------------------------------------------------------------
echo    接下来会弹出 VB-Audio 的安装窗口，请这样做：
echo.
echo      1. 点窗口右下角的  [ Install Driver ]
echo      2. 弹出驱动签名 / 安全确认时，选 [ 安装 ] 或 [ 仍然安装 ]
echo      3. 看到 "Installation done" 后关闭窗口
echo      4. ★ 必须重启电脑 ★  驱动重启后才生效
echo   ------------------------------------------------------------
echo.
echo   装好并重启之后：
echo      - 回到变声器点「刷新设备」
echo      - 右上角状态会变成绿色的「虚拟声卡就绪」
echo      - 然后在微信 / 腾讯会议里把麦克风选成 CABLE Output
echo.
pause
echo.
echo   正在启动安装程序...
start "" "%SETUP%"
echo.
echo   安装程序已启动。装完记得重启电脑。
echo.
pause
endlocal
