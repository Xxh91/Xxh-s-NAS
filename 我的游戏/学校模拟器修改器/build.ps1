# build.ps1 - 编译「学校模拟器修改器」全功能版
# 用法: pwsh -File build.ps1 [-OutDir out]
param(
    [string]$OutDir = 'out'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Push-Location $root
try {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path $csc)) {
        $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    }
    if (-not (Test-Path $csc)) {
        throw '找不到系统自带的 csc.exe（需要 .NET Framework 4.x）'
    }

    $icon = 'game.ico'
    if (-not (Test-Path $icon)) { throw "找不到图标 $icon" }

    $files = @(
        'src\Patches\Bytes.cs'
        'src\Patches\PatchTypes.cs'
        'src\Patches\ScriptPatches.cs'
        'src\Patches\SettingsPatches.cs'
        'src\Patches\InventoryPatches.cs'
        'src\Pck.cs'
        'src\Game.cs'
        'src\Egg.cs'
        'src\Licensing.cs'
        'src\BuildOverridePack.cs'
        'src\TrainerForm.cs'
        'src\Program.cs'
    )
    foreach ($f in $files) {
        if (-not (Test-Path $f)) { throw "缺少源文件 $f" }
    }

    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    $out = Join-Path $OutDir '学校模拟器修改器.exe'

    & $csc /nologo /target:winexe /codepage:65001 "/win32icon:$icon" "/out:$out" `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll @files
    if ($LASTEXITCODE -ne 0) { throw '编译失败' }

    Write-Host ("完成: {0} ({1:N0} 字节)" -f $out, (Get-Item $out).Length)
}
finally {
    Pop-Location
}
