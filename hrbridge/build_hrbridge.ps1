param(
    [string]$Csc = '',
    [string]$WinMd = (Join-Path $PSScriptRoot 'winmd')
)

# 构建 HrBridge.exe（WinRT BLE 心率桥）。
# 参考集：Windows.WinMD + FoundationContract + UniversalApiContract 必须同时引用，
# 只引其中一部分会出现 CS0731 type-forwarder 循环。
# winmd 来自 Windows SDK / Microsoft.Windows.SDK.Contracts，用 -WinMd 指定目录。
$ErrorActionPreference = 'Stop'

if (-not $Csc) {
    $Csc = 'csc.exe'
}
if (-not (Test-Path -LiteralPath $WinMd)) {
    throw "winmd 目录不存在：$WinMd（见 docs\BUILDING.md）"
}

$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$faca = Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\System.Runtime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.dll'
$src  = Join-Path $PSScriptRoot 'HrBridge.cs'
$out  = Join-Path $PSScriptRoot 'HrBridge.exe'

& $Csc /nologo /target:exe /platform:anycpu /langversion:latest /out:$out `
  /r:"$WinMd\Windows.WinMD" /r:"$WinMd\Windows.Foundation.FoundationContract.winmd" /r:"$WinMd\Windows.Foundation.UniversalApiContract.winmd" `
  /r:"$fw\System.Runtime.WindowsRuntime.dll" /r:"$fw\System.Runtime.InteropServices.WindowsRuntime.dll" /r:"$faca" `
  $src
if ($LASTEXITCODE -ne 0) { throw "HrBridge build FAILED (exit $LASTEXITCODE)" }
Write-Output ("HrBridge.exe OK  {0} bytes" -f (Get-Item -LiteralPath $out).Length)
