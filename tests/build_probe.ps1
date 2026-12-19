param(
    [string]$Csc = 'csc.exe',
    [string]$Refs = (Join-Path $PSScriptRoot '..\refs\Managed')
)

# 编译预设探针（tests\probe_preset.cs → tests\probe_preset.exe）
# 用法： powershell -ExecutionPolicy Bypass -File .\tests\build_probe.ps1 -Csc <roslyn csc.exe> -Refs .\refs\Managed
$ErrorActionPreference = 'Stop'

$src = Join-Path $PSScriptRoot 'probe_preset.cs'
$out = Join-Path $PSScriptRoot 'probe_preset.exe'
& $Csc /nologo /target:exe /langversion:latest /out:$out `
  /r:"$Refs\UnityEngine.dll" /r:"$Refs\UnityEngine.CoreModule.dll" `
  /r:"$Refs\UnityModManager\UnityModManager.dll" /r:"$Refs\Assembly-CSharp.dll" `
  /r:"$Refs\netstandard.dll" $src
if ($LASTEXITCODE -ne 0) { throw "编译失败（exit $LASTEXITCODE）" }
Write-Output "OK $out"
