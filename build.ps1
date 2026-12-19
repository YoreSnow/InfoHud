param(
    [string]$Refs = (Join-Path $PSScriptRoot 'refs\Managed'),
    [string]$Csc = '',
    [string]$Out = (Join-Path $PSScriptRoot 'build')
)

# 构建 InfoHud（ADOFAI 3.4.0）. 依赖见 docs\BUILDING.md：
#   * $Refs 里放游戏本体的托管程序集（Assembly-CSharp.dll / UnityEngine*.dll / …）
#   * $Csc 是 Roslyn 的 csc.exe（需要 C# 7+；.NET Framework 自带的旧 csc 编不过）
$ErrorActionPreference = 'Stop'

$src = Join-Path $PSScriptRoot 'src'
if (-not (Test-Path -LiteralPath $src)) { throw "Missing source directory: $src" }
if (-not (Test-Path -LiteralPath $Refs)) { throw "Missing reference directory: $Refs（见 docs\BUILDING.md）" }
if (-not (Test-Path -LiteralPath $Out)) { New-Item -ItemType Directory -Path $Out -Force | Out-Null }

function Find-Csc {
    if ($Csc) {
        if (Test-Path -LiteralPath $Csc) { return (Resolve-Path -LiteralPath $Csc).Path }
        throw "csc not found: $Csc"
    }
    $local = Join-Path $PSScriptRoot 'tools\csc\csc.exe'
    if (Test-Path -LiteralPath $local) { return $local }
    $cmd = Get-Command 'csc.exe' -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    throw "找不到 Roslyn csc.exe：用 -Csc 指定，或放到 tools\csc\csc.exe（见 docs\BUILDING.md）"
}

$csc = Find-Csc
$sources = @(Get-ChildItem -LiteralPath $src -Filter '*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) { throw "No *.cs found under $src" }

Write-Output ("Compiling {0} source file(s): {1}" -f $sources.Count, (($sources | ForEach-Object { Split-Path $_ -Leaf }) -join ', '))

$dll = Join-Path $Out 'InfoHud.dll'
& $csc /nologo /target:library /langversion:latest /out:$dll `
  /r:"$Refs\Assembly-CSharp.dll" /r:"$Refs\UnityEngine.dll" /r:"$Refs\UnityEngine.CoreModule.dll" `
  /r:"$Refs\UnityEngine.IMGUIModule.dll" /r:"$Refs\UnityEngine.InputLegacyModule.dll" `
  /r:"$Refs\UnityEngine.TextRenderingModule.dll" /r:"$Refs\UnityEngine.AudioModule.dll" `
  /r:"$Refs\UnityEngine.UI.dll" /r:"$Refs\UnityEngine.UIModule.dll" `
  /r:"$Refs\UnityEngine.ImageConversionModule.dll" /r:"$Refs\UnityEngine.UnityWebRequestModule.dll" `
  /r:"$Refs\UnityEngine.UnityWebRequestAudioModule.dll" `
  /r:"$Refs\Newtonsoft.Json.dll" /r:"$Refs\netstandard.dll" /r:"$Refs\RDTools.dll" `
  /r:"$Refs\UnityModManager\UnityModManager.dll" /r:"$Refs\UnityModManager\0Harmony.dll" `
  /resource:"$src\Icons\broadcast.png",InfoHud.Icons.broadcast.png `
  $sources
if ($LASTEXITCODE -ne 0) { throw "Compile FAILED (exit $LASTEXITCODE): $dll" }

$version = ($([IO.File]::ReadAllText((Join-Path $src 'Info.json'), [Text.Encoding]::UTF8) | ConvertFrom-Json)).Version
if ([string]::IsNullOrWhiteSpace($version)) { throw "Info.json has no Version field" }
if (-not (Test-Path -LiteralPath $dll)) { throw "Missing build output: $dll" }
Write-Output ("OK  {0}  {1} B" -f $dll, (Get-Item -LiteralPath $dll).Length)
Write-Output "Build finished, version $version"
