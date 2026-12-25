@echo off
chcp 65001 >nul
setlocal

set "HERE=%~dp0"
set "EXE="
if exist "%HERE%dist\VoiceChanger.exe" set "EXE=%HERE%dist\VoiceChanger.exe"
if not defined EXE if exist "%HERE%VoiceChanger.exe" set "EXE=%HERE%VoiceChanger.exe"
if not defined EXE if exist "%HERE%src\VoiceChanger\bin\Release\net8.0-windows\VoiceChanger.exe" set "EXE=%HERE%src\VoiceChanger\bin\Release\net8.0-windows\VoiceChanger.exe"

if not defined EXE (
    echo.
    echo   找不到 VoiceChanger.exe
    echo   请先运行 build.bat 编译。
    echo.
    pause
    exit /b 1
)

rem 检查 .NET 8 桌面运行时
dir /b /ad "%ProgramFiles%\dotnet\shared\Microsoft.WindowsDesktop.App\8.*" >nul 2>&1
if errorlevel 1 (
    echo.
    echo   [提示] 没有检测到 .NET 8 桌面运行时，程序可能无法启动。
    echo          下载: https://dotnet.microsoft.com/download/dotnet/8.0
    echo          选 "Desktop Runtime 8.x x64" 安装即可。
    echo.
    pause
)

start "" "%EXE%"
exit /b 0
