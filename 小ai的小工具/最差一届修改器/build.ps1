param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root
try {
    dotnet build -c $Configuration -v minimal --nologo
    if ($LASTEXITCODE -ne 0) { throw "构建失败 (exit $LASTEXITCODE)" }

    $exe = Join-Path $root "bin\$Configuration\最差一届修改器.exe"
    if (-not (Test-Path $exe)) { throw "没有生成 $exe" }

    $info = Get-Item $exe
    Write-Host ""
    Write-Host ("产物: {0}" -f $info.FullName)
    Write-Host ("大小: {0:N0} 字节" -f $info.Length)
    Write-Host "用法: 先开游戏，再双击上面的 exe。"
}
finally {
    Pop-Location
}
