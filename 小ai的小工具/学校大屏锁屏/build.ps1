<#
    教室大屏防误用锁屏系统 —— 一键打包脚本

    用法（在 PowerShell 里执行）：
        .\build.ps1                       # 发布自包含单文件版（目标机无需安装 .NET）
        .\build.ps1 -FrameworkDependent   # 发布依赖框架版（体积小，目标机需装 .NET 8 桌面运行时）
        .\build.ps1 -SkipBuild            # 跳过编译，只重新打包

    产物（两个 exe 用途完全不同，别弄反）：
        dist\学生端-教室大屏电脑\学生端-教室大屏电脑.exe   装教室大屏电脑（学生面前那台）
        dist\教师端-老师电脑\教师端-老师电脑.exe           装老师电脑（用来远程控制大屏）
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [switch]$FrameworkDependent,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'

# 两个可执行文件的名字 = 它们各自该装在哪台机器上
$studentName = '学生端-教室大屏电脑'   # 装在教室大屏上，学生面前那台
$teacherName = '教师端-老师电脑'       # 装在老师的电脑上

Write-Host ''
Write-Host '=== 教室大屏防误用锁屏系统 · 打包 ===' -ForegroundColor Cyan
Write-Host "配置: $Configuration   运行时: $Runtime" -ForegroundColor DarkGray
Write-Host "产物: $studentName.exe  /  $teacherName.exe" -ForegroundColor DarkGray

$selfContained = -not $FrameworkDependent

$commonArgs = @(
    '-c', $Configuration
    '-r', $Runtime
    "--self-contained=$($selfContained.ToString().ToLower())"
    '-p:PublishSingleFile=true'
    '-p:IncludeNativeLibrariesForSelfExtract=true'
    '-p:EnableCompressionInSingleFile=true'
    '-p:DebugType=none'
    '-p:PublishTrimmed=false'
    '--nologo'
)

function Publish-App {
    param([string]$Project, [string]$OutDir, [string]$Name)

    if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

    Write-Host ''
    Write-Host "--> 正在发布 $Name ..." -ForegroundColor Yellow
    $dotnetArgs = @('publish', $Project) + $commonArgs + @('-o', $OutDir)
    & dotnet @dotnetArgs
    if ($LASTEXITCODE -ne 0) { throw "$Name 发布失败（退出码 $LASTEXITCODE）" }

    $exe = Join-Path $OutDir "$Name.exe"
    if (-not (Test-Path $exe)) { throw "$Name 发布后找不到 $exe" }
    $size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
    Write-Host "    完成：$exe ($size MB)" -ForegroundColor Green
}

if (-not $SkipBuild) {
    Write-Host ''
    Write-Host '--> 编译整个解决方案 ...' -ForegroundColor Yellow
    & dotnet build (Join-Path $root 'ClassScreenGuard.sln') -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) { throw '编译失败' }
}

# 每次从头生成 dist，避免旧名字的 exe 残留下来让人分不清
if (Test-Path $dist) { Remove-Item -Recurse -Force $dist }
New-Item -ItemType Directory -Path $dist -Force | Out-Null

Publish-App -Project (Join-Path $root 'src\BigScreenGuard\BigScreenGuard.csproj') -OutDir (Join-Path $dist $studentName) -Name $studentName
Publish-App -Project (Join-Path $root 'src\TeacherConsole\TeacherConsole.csproj') -OutDir (Join-Path $dist $teacherName) -Name $teacherName

# 每一端都配一份只说这一端的说明，防止装错机器
Copy-Item (Join-Path $root 'docs\请先读我-学生端.txt') (Join-Path $dist "$studentName\请先读我.txt") -Force
Copy-Item (Join-Path $root 'docs\请先读我-教师端.txt') (Join-Path $dist "$teacherName\请先读我.txt") -Force
Copy-Item (Join-Path $root 'README.md') (Join-Path $dist 'README.md') -Force

Write-Host ''
Write-Host '=== 打包完成 ===' -ForegroundColor Cyan
Write-Host ''
Write-Host '  dist\' -ForegroundColor DarkGray
Write-Host "  ├─ $studentName\" -ForegroundColor White
Write-Host "  │    $studentName.exe   <- 复制到【教室大屏电脑】" -ForegroundColor White
Write-Host '  │    请先读我.txt' -ForegroundColor DarkGray
Write-Host "  └─ $teacherName\" -ForegroundColor White
Write-Host "       $teacherName.exe       <- 复制到【老师的电脑】" -ForegroundColor White
Write-Host '       请先读我.txt' -ForegroundColor DarkGray
Write-Host ''
Write-Host '  一句话分清：' -ForegroundColor Yellow
Write-Host '    教室大屏那台电脑  ->  学生端-教室大屏电脑.exe' -ForegroundColor Yellow
Write-Host '    老师的电脑        ->  教师端-老师电脑.exe' -ForegroundColor Yellow
Write-Host ''
Write-Host '  大屏电脑首次部署 5 步：' -ForegroundColor DarkGray
Write-Host '    1) 放到固定目录，例如 D:\ClassScreenGuard\，双击运行'
Write-Host '       【首次运行不会自动锁屏，会弹窗告诉你控制口令】'
Write-Host '    2) 放行防火墙：学生端-教室大屏电脑.exe --add-firewall-rule（UAC 点“是”）'
Write-Host '    3) 记事本打开 %ProgramData%\ClassScreenGuard\guardscreen.json'
Write-Host '       改 screenName（教室名）、timetable（下课时间），lockOnStartup 改 true'
Write-Host '    4) 想看效果：学生端-教室大屏电脑.exe --preview'
Write-Host '    5) 托盘菜单勾「开机自动运行」，再点「重新加载配置」'
Write-Host ''
Write-Host '  老师电脑：双击 教师端-老师电脑.exe，填入上面的控制口令，点「扫描大屏」' -ForegroundColor DarkGray
Write-Host ''
