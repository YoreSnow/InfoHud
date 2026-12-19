param(
    [string]$Csc = ''
)

# 构建 AdoFilePick.exe（独立进程的 Windows 原生文件选择框）。
# 它和 InfoHud.dll 放在同一目录，mod 通过 Process.Start 拉起它。
$ErrorActionPreference = 'Stop'

$root  = Split-Path -Parent $MyInvocation.MyCommand.Path
$src   = Join-Path $root 'src'
$build = Join-Path $root 'build'
if (-not (Test-Path -LiteralPath $build)) { New-Item -ItemType Directory -Path $build -Force | Out-Null }

if (-not $Csc) { $Csc = 'csc.exe' }

$out = Join-Path $build 'AdoFilePick.exe'
& $Csc /nologo /target:winexe /platform:anycpu /langversion:latest /optimize+ `
  "/out:$out" (Join-Path $src 'AdoFilePick.cs')
if ($LASTEXITCODE -ne 0) { throw "build failed (exit $LASTEXITCODE)" }

Write-Output ("OK  {0}  {1} B" -f $out, (Get-Item -LiteralPath $out).Length)
