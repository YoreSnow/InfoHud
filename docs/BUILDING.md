# 构建说明

InfoHud 是 ADOFAI 的 UMM 模组，**不支持 ADOFAI 3.4.0 以前的版本；3.4.0 与 3.4.2 已验证可用**。仓库不包含任何游戏程序集
（版权属于游戏），需要从你本机安装的游戏里取。

## 1. 准备引用

复制游戏 `A Dance of Fire and Ice_Data\Managed\` 下的这些文件到 `refs\Managed\`：

```
Assembly-CSharp.dll
UnityEngine.dll
UnityEngine.CoreModule.dll
UnityEngine.IMGUIModule.dll
UnityEngine.InputLegacyModule.dll
UnityEngine.TextRenderingModule.dll
UnityEngine.AudioModule.dll
UnityEngine.UI.dll
UnityEngine.UIModule.dll
UnityEngine.ImageConversionModule.dll
UnityEngine.UnityWebRequestModule.dll
UnityEngine.UnityWebRequestAudioModule.dll
Newtonsoft.Json.dll
netstandard.dll
RDTools.dll
UnityModManager\UnityModManager.dll
UnityModManager\0Harmony.dll
```

`UnityModManager.dll` 与 `0Harmony.dll` 都在游戏的 `Managed\UnityModManager\` 里（装过 UMM 才有）。编译需要 `0Harmony.dll`（输入闸门用）。

## 2. 准备 Roslyn csc

需要 **Roslyn 版 csc.exe**（C# 7 以上；.NET Framework 自带的旧 csc 编不过）。任选一种：

- Visual Studio 2022 自带：`...\MSBuild\Current\Bin\Roslyn\csc.exe`
- NuGet 包 `Microsoft.Net.Compilers.Toolset`
- 已有 `csc.exe` 在 PATH 里

## 3. 构建

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 `
  -Refs .\refs\Managed `
  -Csc "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe"
```

产物：`build\InfoHud.dll`。

## 4. 可选组件

### 心率桥 HrBridge.exe

```powershell
powershell -ExecutionPolicy Bypass -File .\hrbridge\build_hrbridge.ps1 `
  -Csc "<roslyn csc.exe>" -WinMd "<Windows SDK winmd 目录>"
```

需要三个 winmd（Windows SDK / `Microsoft.Windows.SDK.Contracts` 里提取）：

```
Windows.WinMD
Windows.Foundation.FoundationContract.winmd
Windows.Foundation.UniversalApiContract.winmd
```

### 原生文件选择框 AdoFilePick.exe

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\AdoFilePick\build.ps1 -Csc "<roslyn csc.exe>"
```

产物放在 `tools\AdoFilePick\build\AdoFilePick.exe`，发布时和 `InfoHud.dll` 放在同一目录。

## 5. 测试

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\run_tests.ps1 `
  -Refs .\refs\Managed -Csc "<roslyn csc.exe>"
```

测试包括回放文件读写、设置默认值、原生文件选择框结构体、预设码往返（PresetProbe，需要先 `build`），以及一批「源码守卫」
（检查某些关键写法没有被改回去）。

## 6. 安装

把 `InfoHud.dll`、`Info.json`、`HrBridge.exe`、`AdoFilePick.exe` 放进
`A Dance of Fire and Ice\Mods\InfoHud\`，重启游戏。日志在
`A Dance of Fire and Ice_Data\Managed\UnityModManager\Log.txt`。
