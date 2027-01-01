param(
    [string]$Csc = 'csc.exe',
    [string]$Refs = (Join-Path $PSScriptRoot '..\refs\Managed')
)

# InfoHud 回归测试：回放文件读写 / 设置默认值 / 原生文件选择框结构体 + 源码守卫
# 用法： powershell -ExecutionPolicy Bypass -File .\tests\run_tests.ps1 -Csc <roslyn csc.exe> -Refs .\refs\Managed
$ErrorActionPreference = 'Stop'

$csc     = $Csc
$refs = $Refs
$tests   = $PSScriptRoot
$out     = Join-Path $tests '_bin'
New-Item -ItemType Directory -Force -Path $out | Out-Null

if (!(Test-Path $csc)) { throw "找不到编译器 $csc" }
if (!(Test-Path $refs)) { throw "找不到引用目录 $refs" }

$failed = @()

function Invoke-Test {
    param([string]$Name, [string]$Source, [string[]]$References = @())

    Write-Host ""
    Write-Host "===== $Name =====" -ForegroundColor Cyan
    $exe  = Join-Path $out "$Name.exe"
    $argv = @('/nologo', '/target:exe', "/out:$exe")
    foreach ($r in $References) { $argv += "/r:$r" }
    $argv += $Source

    & $csc @argv
    if (!(Test-Path $exe)) {
        Write-Host "编译失败：$Name" -ForegroundColor Red
        $script:failed += $Name
        return
    }
    foreach ($r in $References) { Copy-Item $r $out -Force }   # 依赖 dll 放到 exe 旁边
    & $exe
    if ($LASTEXITCODE -ne 0) { $script:failed += $Name }
}

# 回放文件写出/读回/插值/损坏文件（需要 Newtonsoft.Json + netstandard）
$replayRefs = @("$refs\Newtonsoft.Json.dll", "$refs\netstandard.dll")
Invoke-Test -Name 'ReplayTest' -Source (Join-Path $tests 'hrplay\ReplayTest.cs') -References $replayRefs

# Settings.xml 缺元素时字段初始化器是否生效（决定「默认开启」能不能靠改代码做到）
Invoke-Test -Name 'SettingsLoadTest' -Source (Join-Path $tests 'hrplay\SettingsLoadTest.cs')

# comdlg32 GetOpenFileNameW 结构体布局 / flags / 过滤串编码
Invoke-Test -Name 'PickTest' -Source (Join-Path $tests 'hrpick\PickTest.cs')

Write-Host ""
# 源码守卫：下面这些写法都真实导致过用户报的 bug，改回去就会重现，所以直接卡住
Write-Host ""
Write-Host "===== SourceGuard =====" -ForegroundColor Cyan
# S3-4：桥的进程管理已拆到 HrBridgeHost.cs，守卫要把两个文件连起来看（否则会把「搬走的代码」当成删掉）
$hrRaw = Get-Content (Join-Path $PSScriptRoot '..\src\Hr.cs') -Raw -Encoding UTF8
$hrRaw += "`n" + (Get-Content (Join-Path $PSScriptRoot '..\src\HrBridgeHost.cs') -Raw -Encoding UTF8)
# 先去掉整行注释：文档注释里会引用「旧写法」当反面教材，不该被当成违规
$hrLines = $hrRaw -split "\r?\n" | Where-Object { $_.TrimStart() -notmatch '^//' }
$hrSrc = $hrLines -join "`n"
$fold = [regex]::Match($hrSrc, 'private static void OpenRecordsFolder\(\)(?s).*?(?=\r?\n        (?:private|internal|public) static )')
# Tuf.cs 源码守卫
# S3-3：Tuf 已拆成 partial 三个文件（Tuf.cs 状态 / TufApi.cs 网络与算分 / TufUi.cs 绘制），三个一起看
$tufRaw = Get-Content (Join-Path $PSScriptRoot '..\src\Tuf.cs') -Raw -Encoding UTF8
$tufRaw += "`n" + (Get-Content (Join-Path $PSScriptRoot '..\src\TufApi.cs') -Raw -Encoding UTF8)
$tufRaw += "`n" + (Get-Content (Join-Path $PSScriptRoot '..\src\TufUi.cs') -Raw -Encoding UTF8)
$tufLines = $tufRaw -split "\r?\n" | Where-Object { $_.TrimStart() -notmatch '^//' }
$tufSrc = $tufLines -join "`n"
# InfoHud.cs 只用来查「Tuf.Draw() 的调用位置」
# S3-2：设置模型已搬到 Settings.cs（字号 / 框样式 / 滑入 / 结算偏移这些字段都在那边）
$mainParts = @('InfoHud.cs','Main.SettingsUi.cs','Main.Hud.cs','Main.Player.cs','Main.Judge.cs','Main.Attempts.cs','Main.Presets.cs','Main.EndResults.cs')
$ihRaw = ''
foreach ($mf in $mainParts) { $ihRaw += "`n" + (Get-Content (Join-Path $PSScriptRoot "..\src\$mf") -Raw -Encoding UTF8) }
$ihRaw += "`n" + (Get-Content (Join-Path $PSScriptRoot '..\src\Settings.cs') -Raw -Encoding UTF8)
$ihSrc = (($ihRaw -split "\r?\n" | Where-Object { $_.TrimStart() -notmatch '^//' }) -join "`n")
# 预设码 v20 的隐私守卫要同时看 Lyrics.cs 与 Live.cs 的导出/导入
$lyrSrc = (Get-Content (Join-Path $PSScriptRoot '..\src\Lyrics.cs') -Raw -Encoding UTF8)
$liveSrc = (Get-Content (Join-Path $PSScriptRoot '..\src\Live.cs') -Raw -Encoding UTF8)
# 去掉整行注释后的 Live.cs，用于检查旧 UI 文案已删除
$liveCode = (($liveSrc -split "\r?\n" | Where-Object { $_.TrimStart() -notmatch '^//' }) -join "`n")
$hudSrc = (Get-Content (Join-Path $PSScriptRoot '..\src\Hud.cs') -Raw -Encoding UTF8)
# 收包与录制入口的函数体（隐藏只该影响绘制）
$drainBody = ''
$mDrain = [regex]::Match($liveSrc, '(?s)private static void DrainInbox\(\).*?(?=private static void Apply\()')
if ($mDrain.Success) { $drainBody = $mDrain.Value }
$recordBody = ''
$mRec = [regex]::Match($liveSrc, '(?s)private static void RecordOne\(LiveMsg m\).*?(?=private static LiveMsg CloneForStore)')
if ($mRec.Success) { $recordBody = $mRec.Value }
$drainCode = (($drainBody -split "\r?\n" | Where-Object { $_.TrimStart() -notmatch '^//' }) -join "`n")
$recordCode = (($recordBody -split "\r?\n" | Where-Object { $_.TrimStart() -notmatch '^//' }) -join "`n")
$iTufDraw = $ihSrc.IndexOf('Tuf.Draw(hudVisible);')
$iHasValues = $ihSrc.IndexOf('if (!_hasValues)')
# 时间框也得画在 if (!_hasValues) 之前（沿用 TUF 框那条守卫的思路）
# 调用改成传 want（`DrawTime(!DisplayHidden)`），滑出动画要靠它续命，不再用 if 包住
$iTimeDraw = $ihSrc.IndexOf('DrawTime(hudVisible);')
# 回放是设置页里的一个选项，这里查那个折叠项有没有被调用
$iReplayFeature = $ihSrc.IndexOf('DrawReplayFeatureSettings();')
# 玩家框（头像 + 名字）同样要画在 if (!_hasValues) 之前（主菜单 / 选歌里也要挂着）
$iPlayerDraw = $ihSrc.IndexOf('DrawPlayer(hudVisible);')
# 蓝牙桥源码也纳入守卫 ——「不许自己挑一台设备连上」只能看 HrBridge.cs
$brRaw = Get-Content (Join-Path $PSScriptRoot '..\hrbridge\HrBridge.cs') -Raw -Encoding UTF8
$brSrc = (($brRaw -split "\r?\n" | Where-Object { $_.TrimStart() -notmatch '^//' }) -join "`n")
# 外部调用页那一页的 InfoHud 定义 —— 只用来守「不许按功能开关整片隐藏」。
$schemaPath = Join-Path $PSScriptRoot '..\..\tools\AdofaiModLoader\src\Loader\Schema.InfoHud.cs'
$schemaSrc = if (Test-Path -LiteralPath $schemaPath) { Get-Content -LiteralPath $schemaPath -Raw -Encoding UTF8 } else { $null }
# Only the Bilibili icon is allowed under src\; difficulty icons are user-supplied.
$srcPng = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot '..\src') -Filter '*.png' -Recurse -File)
$srcPngOk = ($srcPng.Count -eq 1 -and $srcPng[0].Name -eq 'broadcast.png')
$buildSrc = (Get-Content (Join-Path $PSScriptRoot '..\build.ps1') -Raw -Encoding UTF8)
# Main is split into partial files; judge-related fields must stay next to JudgeDots (static init order).
$mainPartText = ''
foreach ($mf in $mainParts) { $mainPartText += "`n" + (Get-Content (Join-Path $PSScriptRoot "..\src\$mf") -Raw -Encoding UTF8) }
$judgePartText = Get-Content (Join-Path $PSScriptRoot '..\src\Main.Judge.cs') -Raw -Encoding UTF8
$coreMainText = Get-Content (Join-Path $PSScriptRoot '..\src\InfoHud.cs') -Raw -Encoding UTF8
$meowRaw = Get-Content (Join-Path $PSScriptRoot '..\src\Meow.cs') -Raw -Encoding UTF8
$meowCode = (($meowRaw -split "\r?\n" | Where-Object { $_.TrimStart() -notmatch '^//' }) -join "`n")
$settingsUiCode = (($(Get-Content (Join-Path $PSScriptRoot '..\src\Main.SettingsUi.cs') -Raw -Encoding UTF8) -split "\r?\n" | Where-Object { $_.TrimStart() -notmatch '^//' }) -join "`n")
$lyricsCode = (($lyrSrc -split "\r?\n" | Where-Object { $_.TrimStart() -notmatch '^//' }) -join "`n")
$applyTryBody = [regex]::Match($mainPartText, '(?s)private static bool TryApplyPresetCode\(string code, out string error\).*?(?=\r?\n        (?:private|internal|public) static )').Value
# Tuf.Draw() 的函数体
$tufDraw = [regex]::Match($tufSrc, 'public static void Draw\(bool visible\)(?s).*?(?=\r?\n        (?:private|internal|public) static )')
# S3-4：桥的进程管理搬到 HrBridgeHost 之后，下面几条守卫允许出现 `HrBridgeHost.` 前缀
# （调用点仍然存在，只是换了宿主类；语义没变）。
$settingsText = Get-Content (Join-Path $PSScriptRoot '..\src\Settings.cs') -Raw -Encoding UTF8
$guards = @(
    @{ Name = '心率预设不再接受桥路径：p20 导出空占位、导入固定 HrBridge.exe'; Ok = ($hrSrc -notmatch 'S\.BridgeName\s*=\s*p\[20\]' -and $hrSrc -notmatch '\(S\.BridgeName \?\? "HrBridge\.exe"\)' -and $hrSrc -match 'S\.BridgeName = "HrBridge\.exe";' -and $hrSrc -match 'Main\.Conf\.Hr\.BridgeName = "HrBridge\.exe";') },
    @{ Name = '心率桥只启动 Mod 目录内固定 HrBridge.exe（规范化校验）'; Ok = ($hrSrc -match 'private const string BridgeExeName = "HrBridge\.exe";' -and $hrSrc -match 'Path\.GetFullPath\(Path\.Combine\(root, BridgeExeName\)\)' -and $hrSrc -match 'exe\.StartsWith\(prefix, StringComparison\.OrdinalIgnoreCase\)' -and ([regex]::Matches($hrSrc, 'string exe = BridgeExePath\(\);')).Count -eq 2 -and $hrSrc -notmatch 'string\.IsNullOrEmpty\(S\.BridgeName\)' -and ((Get-Content (Join-Path $PSScriptRoot '..\src\SelfCheck.cs') -Raw -Encoding UTF8) -match 'bridgePath = HrBridgeHost\.BridgeExePath\(\);')) },
    @{ Name = '回放总开关关闭后不录制、不保存回放文件（自动/手动/退出都不保存）'; Ok = ($ihSrc -match 'internal static bool ReplayMasterOn' -and ([regex]::Matches($hrSrc, 'if \(!Main\.ReplayMasterOn\)')).Count -ge 4 -and $hrSrc -match 'if \(!Main\.ReplayMasterOn\)\s*\{\s*_recActive = false;\s*_recT\.Clear\(\);' -and $hrSrc -match '回放功能已关闭，未保存回放文件。' -and $settingsUiCode -match '"回放功能总开关"' -and $settingsUiCode -notmatch '关闭后不录制' -and $settingsUiCode -notmatch 'master switch: when off' -and $settingsUiCode -match '回放功能已关闭：不会录制或保存回放文件。') },
    @{ Name = '隐身模式：不读取也不发送 SESSDATA，测试连接同样不走登录'; Ok = ($liveSrc -match '隐身模式' -and $liveSrc -match 'Incognito mode' -and $liveSrc -notmatch '真正隐身' -and $liveSrc -notmatch 'Incognito \(anonymous connection' -and ([regex]::Matches($liveSrc, 'S\.Incognito \? "" : LoadSession\(\)')).Count -ge 2 -and $liveSrc -match 'if \(S != null && S\.Incognito\)') },
    @{ Name = '心率 MAC 只允许 AA:BB:CC:DD:EE:FF，原始输入不进入启动命令'; Ok = ($hrSrc -match 'internal static string FilterMacInput\(string raw\)' -and $hrSrc -match 'internal static bool TryParseMacAddress\(string text, out ulong value\)' -and $hrSrc -match 'S\.DeviceMac = HrBridgeHost\.FilterMacInput\(Main\.UiRowField' -and $hrSrc -match 'if \(!TryParseMacAddress\(S\.DeviceMac, out macValue\)\)' -and $hrSrc -match 'args = "--mac-numeric " \+ macValue\.ToString\(CultureInfo\.InvariantCulture\)' -and $hrSrc -notmatch '--mac " \+ S\.DeviceMac' -and $hrSrc -notmatch '--out') },
    @{ Name = '心率桥输出路径只由自身目录决定，并校验只写本目录文件'; Ok = ($brSrc -match 'private static ulong _macNumeric;' -and $brSrc -notmatch '_macArg|ParseMac\(' -and $brSrc -notmatch '_out = args\[\+\+i\]' -and $brSrc -match '_out = Path\.Combine\(AppDomain\.CurrentDomain\.BaseDirectory, _scanMode \? "hr_scan\.json" : "hr_live\.json"\)' -and $brSrc -match 'private static bool WriteOwnOutput\(string path, string content\)' -and $brSrc -match 'full\.StartsWith\(prefix, StringComparison\.OrdinalIgnoreCase\)') },
    @{ Name = '所有功能默认关闭（顶层与隐私相关自动项）'; Ok = ($settingsText -notmatch 'public bool Enabled\s*=\s*true' -and $settingsText -notmatch 'public bool EndResultsEnabled\s*=\s*true' -and $hrSrc -notmatch 'public bool (BridgeAutoStart|AutoConnect|RecordEnabled|RecordBpm|RecordWall|AutoSaveOnClear|AutoSaveOnDeath)\s*=\s*true' -and $lyrSrc -notmatch 'public bool FetchOnline\s*=\s*true' -and $liveSrc -notmatch 'public bool RecordDanmaku\s*=\s*true') },
    @{ Name = '直播/回放图片只允许可信 HTTPS 域名，头像只按 UID 取，禁重定向'; Ok = ($liveSrc -match 'TrustedImageDomains = \{ "hdslb\.com", "biliimg\.com" \}' -and $liveSrc -match 'internal static bool IsTrustedImageUrl' -and $liveSrc -match 'internal static bool IsPublicAddress' -and $liveSrc -match 'if \(!IsTrustedImageUrl\(url\)\) return null;' -and ([regex]::Matches($liveSrc, 'AllowAutoRedirect = false')).Count -ge 3 -and $liveSrc -notmatch 'FetchAvatar\(' -and $liveSrc -notmatch '_avatarUrl' -and $liveSrc -notmatch 'FaceKey\(' -and $liveSrc -match 'ThreadPool\.QueueUserWorkItem\(delegate \(object st\) \{ ResolveAvatar\(id\); \}\);' -and $liveSrc -match 'url\) \|\| !IsTrustedImageUrl\(url\)') },
    @{ Name = '详细日志默认关闭，位于采样模式，并显示隐私提示'; Ok = ($settingsUiCode -match '(?s)DrawSectionSampling\(\).*?Conf\.DetailedLog = GUILayout\.Toggle\(Conf\.DetailedLog, " " \+ Tr\("Detailed logging", "详细日志"\), _uiToggle\);.*?开启该功能后日志内容可能会写入隐私内容') -and ($ihSrc -match 'public bool DetailedLog;') -and ($ihSrc -notmatch 'public bool DetailedLog\s*=') -and ($ihSrc -match 'internal static bool DetailedLogEnabled') -and ($ihSrc -match 'get \{ return Conf != null && Conf\.DetailedLog; \}') },
    @{ Name = '详细日志关闭时不落盘敏感诊断信息（日志路径均受总开关保护）'; Ok = (
        ($coreMainText -match '(?s)if \(!DetailedLogEnabled\)\s*\{\s*string brief') -and
        ($liveSrc -match '(?s)internal static void Log\(string msg\)\s*\{\s*if \(!Main\.DetailedLogEnabled\) return;') -and
        ($liveSrc -match '(?s)internal static void LogNet\(string where, Exception e\)\s*\{\s*if \(!Main\.DetailedLogEnabled\) return;') -and
        ($tufSrc -match '(?s)private static void Log\(string msg\).*?if \(!Main\.DetailedLogEnabled\)\s*\{\s*return;') -and
        ((Get-Content (Join-Path $PSScriptRoot '..\src\SelfCheck.cs') -Raw -Encoding UTF8) -match 'info = Main\.DetailedLogEnabled') -and
        ($hrSrc -match 'Main\.DetailedLogEnabled\) _entry\.Logger\.Log\("Hr" \+ s\)') -and
        ($hrSrc -match 'Main\.DetailedLogEnabled\) _entry\.Logger\.Log\("Hr\.BeginPickReplayFile dir=') -and
        ($hrSrc -match 'Main\.DetailedLogEnabled\s*\?\s*"Hr: replay path set externally, auto-enabled " \+ want') -and
        ($hrSrc -match 'if \(_entry != null && Main\.DetailedLogEnabled\)') -and
        ((Get-Content (Join-Path $PSScriptRoot '..\src\NativeFilePick.cs') -Raw -Encoding UTF8) -match '--detailed-log') -and
        ($brSrc -match 'private static bool _detailedLog;' -and $brSrc -match 'if \(!_detailedLog\) return;' -and $brSrc -match '--detailed-log') -and
        ((Get-Content (Join-Path $PSScriptRoot '..\tools\AdoFilePick\src\AdoFilePick.cs') -Raw -Encoding UTF8) -match '--detailed-log' -and (Get-Content (Join-Path $PSScriptRoot '..\tools\AdoFilePick\src\AdoFilePick.cs') -Raw -Encoding UTF8) -match 'if \(!_detailedLog\) return;')
    ) },
    @{ Name = '死亡分支不再按进度门槛判断'; Ok = ($hrSrc -notmatch '>=\s*S\.AutoSaveDeathPercent') },
    @{ Name = '死亡仍然一律落盘 SaveRecord("death"...)';                 Ok = ($hrSrc -match 'SaveRecord\("death"') },
    @{ Name = '不用 UseShellExecute=true 的 Process.Start("explorer.exe")'; Ok = ($hrSrc -notmatch 'Process\.Start\(\s*"explorer\.exe"') },
    @{ Name = 'OpenRecordsFolder 函数体里用 UseShellExecute = false';    Ok = ($fold.Success -and $fold.Value -match 'UseShellExecute = false') },
    @{ Name = '心率数字不再按心跳插值变色';                   Ok = ($hrSrc -notmatch 'Color\.Lerp\(S\.ValueColor') },
    @{ Name = '记录文件名里带「起点%~终点%」进度';   Ok = ($hrSrc -match '"%~"') },
    @{ Name = 'TUF 结果里读出 tags 生成特殊标记'; Ok = ($tufSrc -match 'BuildSpecials\(b\["tags"\]\)') },
    @{ Name = '特殊标记按 name 认，不按 group（Key Limit 组里混着 2-Hand Pseudos）'; Ok = ($tufSrc -notmatch 'group == "Key Limit"' -and $tufSrc -match 'n\.Contains\("key limit"\)') },
    @{ Name = '同曲版本在 best 选出后按「去后缀曲名 + 格子结构一致」收进版本列表'; Ok = ($tufSrc -match 'IsSameChartVariant\(o, b\) && SameBaseSong\(o, baseSong\)' -and $tufSrc -notmatch 'familyAllow') },
    @{ Name = '版本列表按指纹持久化，缓存命中也要能提示';         Ok = ($tufSrc -match '_altCache\[fp\] = new List<AltEntry>') },
    @{ Name = '框行数改成 VisibleLines() 动态计算';             Ok = ($tufSrc -match 'int lines = VisibleLines\(\);') },
    @{ Name = '没匹配到时整框只显示一行状态，且用 _lines[0]'; Ok = ($tufSrc -match '_lines\[0\] = status') },
    @{ Name = '多版本提示行不显示 tags，只提示去设置里选'; Ok = ($tufSrc -match 'ShowVersionHint' -and $tufSrc -notmatch 'SpecialLineText') },
    @{ Name = '关联版本改成按 TUF songId 拉关卡主页那张表'; Ok = ($tufSrc -match 'ApiBase \+ "/v2/database/songs/"') },
    @{ Name = 'songId 从搜索结果 / 绑定响应里读出来';             Ok = ($tufSrc -match 'e\.SongId = GetLong\(b, "songId", 0\)') },
    @{ Name = 'kind == 3 的响应交给 HandleSongResponse';         Ok = ($tufSrc -match 'if \(kind == 3\)' -and $tufSrc -match 'HandleSongResponse\(req\)') },
    @{ Name = '被 2 秒节流挡下的关联版本请求下一帧补发';        Ok = ($tufSrc -match 'if \(_pendingSongId > 0 && _req == null\)') },
    @{ Name = '整框单条消息模式 + 自动换行'; Ok = ($tufSrc -match 'private static void SetMessage\(' -and $tufSrc -match '_msgStyle\.wordWrap = true' -and $tufSrc -match 'Hud\.CalcHeight\(_msgDraw') },
    @{ Name = '只显示一条消息时不再画 4 行数据';                 Ok = ($tufSrc -match '(?s)private static int VisibleLines\(\).*?if \(_msgOnly\)') },
    @{ Name = '搜谱 / 加载期间 TUF 框也要能画出来'; Ok = ($iTufDraw -ge 0 -and $iHasValues -ge 0 -and $iTufDraw -lt $iHasValues) },
    @{ Name = '不在游玩状态就不画 TUF 框'; Ok = ($tufDraw.Success -and $tufDraw.Value.IndexOf('&& InLevel') -ge 0 -and $tufDraw.Value.IndexOf('scnGame.instance != null') -ge 0 -and $tufDraw.Value.IndexOf('&& InLevel') -lt $tufDraw.Value.IndexOf('Hud.Texture(rect, _boxCache')) },
    @{ Name = 'TUF 框显示 / 隐藏切换时记一行场景状态'; Ok = ($tufSrc -match '"not-in-level"' -and $tufSrc -match 'LogDrawState\(true, "ok"\)') },
    @{ Name = '关联版本的筛子按「格子序列一致」写'; Ok = ($tufSrc -match 'private static bool IsSameChartVariant\(' -and $tufSrc -match 'lMid != _curMid' -and $tufSrc -notmatch 'lAuto != _curAuto') },
    @{ Name = 'songId 关卡主页那条路径也过同一把筛子，并带上自动匹配那条作为 TUF 谱师身份的锚点'; Ok = ($tufSrc -match 'if \(!IsSameChartVariant\(o, autoLevel\)\) continue;' -and $tufSrc -match '_entry\.Id > 0' -and $tufSrc -match 'GetLong\(candidate, "id", 0\) == _entry\.Id') },
    @{ Name = '本谱 fingerprint 要留 auto/mid/len'; Ok = ($tufSrc -match '_curMid = midspin;' -and $tufSrc -match '_curAuto = auto;' -and $tufSrc -match '_curLenMs = lenMs;') },
    @{ Name = 'TUF 指纹缓存版本 v8（AltEntry 新增论坛标题）'; Ok = ($tufSrc -match '\["v"\] < 8' -and $tufSrc -match 'o\["v"\] = 8;') },
    @{ Name = '隐藏全部显示的快捷键'; Ok = ($ihSrc -match 'internal static bool DisplayHidden' -and $ihSrc -notmatch 'public bool DisplayHidden' -and $ihSrc -match 'private static void CheckHideHotkey\(\)' -and $ihSrc -match 'Input\.GetKeyDown\(_hideKey\)' -and $ihSrc -match 'HideHotkeyKeyName = "F2"' -and $ihSrc -match 'HideHotkeyShift = true') },
    @{ Name = '隐藏时四个框 / 音乐信息 / TUF 框 / 心率框都不画，判定条（UpdateJudgeBar）照常维护'; Ok = ($ihSrc -match '(?s)Hr\.Draw\(hudVisible\);' -and $ihSrc -match '(?s)Tuf\.Draw\(hudVisible\);' -and $ihSrc -match '(?s)bool hudOn = hudVisible;' -and $ihSrc -match 'DrawBox\(1, hudOn && Conf\.ShowBox1' -and $ihSrc -match 'UpdateJudgeBar\(\);') },
    @{ Name = '退出重进游戏后自动卸载心率回放文件'; Ok = ($hrSrc -match 'internal static void ResetReplayOnStartup\(\)' -and $hrSrc -match '(?s)ResetReplayOnStartup\(\).*?S\.ReplayFile = ""' -and $hrSrc -match 'S\.ReplayEnabled = false' -and $ihSrc -match 'Hr\.ResetReplayOnStartup\(\);') },
    @{ Name = '关联版本还要「同一个谱师」；本地名字对不上时允许按 TUF 上同谱师兜底'; Ok = ($tufSrc -match 'private static bool SameCharter\(' -and $tufSrc -match 'if \(!SameCharter\(o\) && !SharesTufCharter\(o, autoLevel\)\)' -and $tufSrc -match 'levelCredits') },
    @{ Name = '谱师认不出来时一律放行'; Ok = ($tufSrc -match '(?s)private static bool SameCharter\(JObject o\).*?if \(string\.IsNullOrEmpty\(target\)\)\s*\{\s*return true;\s*\}') },
    @{ Name = '本谱谱师要留一份给筛子用'; Ok = ($tufSrc -match '_curAuthor = authorTarget;' -and $tufSrc -match '_curAuthor = Norm\(author\);') },
    @{ Name = 'TUF 关卡之间按 creator id（无 id 时按名字）认同一谱师，不拿本地 author 的不同写法硬碰'; Ok = ($tufSrc -match 'private static HashSet<string> TufCharterKeys\(JObject o\)' -and $tufSrc -match 'keys\.Add\("id:" \+ id\.ToString\(CultureInfo\.InvariantCulture\)\)' -and $tufSrc -match 'private static bool SharesTufCharter\(JObject a, JObject b\)') },
    @{ Name = '设置页版本列表每条都给按钮'; Ok = ($tufSrc -match 'bool chosen = isAuto && _entry\.AltBound;' -and $tufSrc -match 'Main\.Tr\("selected", "已选择"\)' -and $tufSrc -notmatch 'Main\.Tr\("current", "当前"\)') },
    @{ Name = 'TUF 谱面内版本按钮：确认后隐藏（altRows 同时看 _ambiguous；绑定成功置 false，缓存 AltBound 同样）'; Ok = ($tufSrc -match 'int altRows = \(Main\.Conf\.Tuf\.InLevelPicker && _ambiguous && _alts\.Count > 1\)' -and $tufSrc -match 'e\.AltBound = true;' -and $tufSrc -match '_ambiguous = false;' -and $tufSrc -match '_ambiguous = _alts\.Count > 1 && !bound;') },
    @{ Name = 'TUF 版本按钮改成歌词对齐窗口同款圆角风格（白 12% / 悬停 21% / 文字 95% / 圆角 5 / 居中）'; Ok = ($tufSrc -match 'new Color\(1f, 1f, 1f, 0\.12f\)' -and $tufSrc -match 'new Color\(1f, 1f, 1f, 0\.21f\)' -and $tufSrc -match 'new Color\(1f, 1f, 1f, 0\.95f\)' -and $tufSrc -match '(?s)private static GUIStyle AltRowStyle\(GUIStyle baseStyle\).*?new GUIStyle\(GUI\.skin\.label\).*?TextAnchor\.MiddleCenter') },
    @{ Name = 'TUF 版本按钮自绘圆角蒙版 + 悬停色（Hud.Texture / Hud.Label）'; Ok = ($tufSrc -match 'private static Texture2D AltRowMask\(float width, float height\)' -and $tufSrc -match 'Mathf\.RoundToInt\(5f \* Hud\.Scale\)' -and $tufSrc -match 'Hud\.Texture\(row, mask, hover \? _altRowBgHover : _altRowBg\);' -and $tufSrc -match 'Hud\.Label\(row, AltRowLabel\(a\), rowStyle, _altRowText\);' -and $tufSrc -notmatch 'Hud\.Button\(new Rect\(x, rowsTop') },
    @{ Name = 'TUF 版本按钮只显示「#论坛编号 论坛标题」：不拼 suffix / 特殊标记 /（已选择）'; Ok = ($tufSrc -match 'public string Name;' -and $tufSrc -match 'Name = nm == null \? "" : nm\.Trim\(\),' -and $tufSrc -match 'ao\["name"\] = saveAlts\[i\]\.Name;' -and $tufSrc -match 'Name = \(string\)ao\["name"\]' -and $tufSrc -match '(?s)private static string AltRowLabel\(AltEntry a\).*?string name = a\.Name;.*?"#" \+ a\.Id' -and $tufSrc -match 'Main\.UiRowLabel\(\(isAuto \? "▶ " : "   "\) \+ AltRowLabel\(a\), 120f\);') },
    @{ Name = 'TUF 版本行绘制不读取 Suffix/Specials 或已选择标签（名字只走 AltRowLabel）'; Ok = ((($tufSrc -split 'private static void DrawAltRows\(')[1] -split 'private static bool HandleAltRowClick\(')[0] -notmatch 'Specials|Suffix|selected|已选择' -and $tufSrc -match 'Hud\.Label\(row, AltRowLabel\(a\), rowStyle, _altRowText\);') },
    @{ Name = '时间框也要在 if (!_hasValues) 之前画'; Ok = ($iTimeDraw -ge 0 -and $iHasValues -ge 0 -and $iTimeDraw -lt $iHasValues -and $ihSrc -match 'DrawTime\(hudVisible\);') },
    @{ Name = '时间框拖拽 id 用 8（与心率 7 / TUF 9 / 信息框 4 / 谱面时间 5 都不撞）'; Ok = ($ihSrc -match 'HandleDrag\(8, rect, ref x, ref y\);') },
    @{ Name = '时间格式统一成 21:15:55'; Ok = ($ihSrc -match 'private static string Stamp\(DateTime dt\)' -and $ihSrc -match 'dt\.Year\.ToString\("0000"\)' -and $ihSrc -match 'dt\.Month\.ToString\("00"\)' -and $ihSrc -match 'dt\.Day\.ToString\("00"\)' -and $ihSrc -match 'dt\.Hour\.ToString\("00"\)' -and $ihSrc -notmatch 'dt\.Year \+ "/"') },
    @{ Name = '时区前缀只由 StampWithZone 拼一份，中英不再分两套'; Ok = ($ihSrc -match 'private static string StampWithZone\(DateTime dt, bool showZone\)' -and $ihSrc -match 's = "\(" \+ ZoneLabel\(dt\) \+ "\)" \+ s;' -and $ihSrc -notmatch '" AM" : " PM"') },
    @{ Name = '时区读本机，且能显示半小时时区'; Ok = ($ihSrc -match 'TimeZoneInfo\.Local\.GetUtcOffset\(' -and $ihSrc -match 'abs % 60 != 0') },
    @{ Name = '时区可以关掉'; Ok = ($ihSrc -match 'Conf\.Time\.ShowZone' -and $ihSrc -match 'Conf\.Time\.OnlyInGame' -and $ihSrc -match 'Conf\.Time\.Enabled') },
    @{ Name = '框宽按最宽的掩码算（不能按当前这一秒算，否则跨 10 点 / 换年月时框会忽宽忽窄）'; Ok = ($ihSrc -match 'private static string ClockMask\(bool showZone\)' -and $ihSrc -match '"8888-88-88 88:88:88"' -and $ihSrc -match 'Hud\.Measure\(ClockMask\(Conf\.Time\.ShowZone\), style\)') },
    @{ Name = '时间回放：能拿到墙钟就用「当时打这一局的本地时间」，否则退回本机实时时间'; Ok = ($ihSrc -match 'private static bool ReplayStamp\(out DateTime dt\)' -and $ihSrc -match 'Hr\.TryReplayClock\(_mapTime, out wallMs\)' -and $ihSrc -match 'DateTimeOffset\.FromUnixTimeMilliseconds\(wallMs\)\.LocalDateTime' -and $ihSrc -match 'dt = DateTime\.Now;') },
    @{ Name = '回放放完接着往后走三分钟再停+ 重开一局要复位'; Ok = ($hrSrc -match 'internal const float ReplayTailSeconds = 180f;' -and $hrSrc -match 'if \(passed > ReplayTailSeconds\) passed = ReplayTailSeconds;' -and $hrSrc -match 'if \(mapTime < _replayTailLastMapTime - 0\.5f\) _replayTailStart = -1f;') },
    @{ Name = '墙钟写进 .hrplay：根上 wallStart + 每个采样第 3 列（老版本 mod 只读前两列，兼容）'; Ok = ($hrSrc -match 'if \(hasWall\) root\["wallStart"\] = _recWallStartMs;' -and $hrSrc -match 'if \(hasWall\) pair\.Add\(_recWall\[i\]\);') },
    @{ Name = '老 .hrplay（只有两列 / 没有 wallStart）仍然能读，只是没有时间回放'; Ok = ($hrSrc -match 'if \(pair\.Count < 3\)' -and $hrSrc -match '_replayHasWall = hasWall && _replayT\.Length > 0') },
    @{ Name = '心率心跳不再用锯齿 exp(-5*phase)'; Ok = ($hrSrc -notmatch 'Mathf\.Exp\(-5f \* _beatPhase\)' -and $hrSrc -match 'float beatScale = BeatScale\(_beatPhase, _bpmAnim\);' -and $hrSrc -match 'Mathf\.Exp\(-\(p \* p\) / \(2f \* s \* s\)\)') },
    @{ Name = '心跳幅度随 BPM 收敛（80 BPM 0.16 → 260 BPM 0.05）、BPM 本身也平滑过去'; Ok = ($hrSrc -match 'Mathf\.Lerp\(0\.16f, 0\.05f, Mathf\.InverseLerp\(80f, 260f, bpm\)\) \* S\.BeatPulse' -and $hrSrc -match '_bpmAnim \+= \(target - _bpmAnim\) \* Mathf\.Clamp01\(dt \* 6f\);') },
    @{ Name = '心跳幅度可调'; Ok = ($hrSrc -match 'public float BeatPulse = 1f;' -and $hrSrc -match 'S\.BeatPulse = GUILayout\.HorizontalSlider\(S\.BeatPulse, 0f, 1f\);' -and $hrSrc -match 'if \(p\.Length > 22\) S\.BeatPulse = Mathf\.Clamp01') },
    @{ Name = '谱面内的 TUF 版本按钮：点击判定必须在 HandleDrag 之前（否则 MouseDown 被拖框吃掉）； 起拖动走 Main.HandleDrag（参考单位），不再自己算像素'; Ok = ($tufDraw.Success -and $tufDraw.Value.IndexOf('HandleAltRowClick(') -ge 0 -and $tufDraw.Value.IndexOf('HandleAltRowClick(') -lt $tufDraw.Value.IndexOf('Main.HandleDrag(9, rect') -and $tufSrc -notmatch 'HandleDrag\(rect\)') },
    @{ Name = '版本按钮行高度算进框高'; Ok = ($tufDraw.Success -and $tufDraw.Value.IndexOf('altRows * rowH') -ge 0) },
    @{ Name = '版本按钮就是 StartBind：点了就切版本，切换后 _alts 列表还要留着'; Ok = ($tufSrc -match 'StartBind\(_alts\[i\]\.Id\);' -and $tufSrc -match 'public bool InLevelPicker = true;' -and $tufSrc -match 'Main\.Conf\.Tuf\.InLevelPicker') },
    @{ Name = '重置全部设置 = 换一份新的默认 Settings 并落盘，绝不删用户数据'; Ok = ($ihSrc -match 'private static void ResetAllSettings\(\)' -and $ihSrc -match '(?s)private static void ResetAllSettings\(\).*?Conf = new Settings\(\);.*?Conf\.Save\(_entry\);' -and $ihSrc -match '(?s)private static void ResetAllSettings\(\).*?Hr\.ResetReplayOnStartup\(\);' -and $ihSrc -notmatch '(?s)private static void ResetAllSettings\(\).*?Directory\.Delete') },
    @{ Name = '重置前要有确认'; Ok = ($ihSrc -match '_resetConfirm' -and $ihSrc -match 'Tr\("Reset everything to default\? This cannot be undone\.", "确定要全部恢复默认吗？这一步不能撤销。"\)' -and $ihSrc -notmatch '(?s)ResetAllSettings\(\).*?GUI\.Window') },
    # ---------- ----------
    @{ Name = '时间框可以调字号 / 框宽 / 框高'; Ok = ($ihSrc -match 'public int FontSize = 18;' -and $ihSrc -match 'public float W;' -and $ihSrc -match 'Conf\.Time\.FontSize = Mathf\.RoundToInt\(GUILayout\.HorizontalSlider\(Conf\.Time\.FontSize, 8f, 100f\)\)' -and $ihSrc -match 'Conf\.Time\.W = Mathf\.Round\(GUILayout\.HorizontalSlider\(Conf\.Time\.W, 0f, 800f\)\)' -and $ihSrc -match 'Conf\.Time\.H = Mathf\.Round\(GUILayout\.HorizontalSlider\(Conf\.Time\.H, 0f, 400f\)\)') },
    @{ Name = '时间框宽高 0 = 按文字自动，非 0 用用户给的值（并留下限，别缩成负数）'; Ok = ($ihSrc -match 'float width = Conf\.Time\.W > 0f\s*\?\s*Mathf\.Max\(24f, Conf\.Time\.W\)' -and $ihSrc -match 'float height = Conf\.Time\.H > 0f\s*\?\s*Mathf\.Max\(12f, Conf\.Time\.H\)') },
    @{ Name = '重置时间框按钮连长宽一起清回自动'; Ok = ($ihSrc -match '(?s)Reset time box position and size.*?Conf\.Time\.W = 0f;\s*Conf\.Time\.H = 0f;') },
    @{ Name = '时间框自己的字号，样式以 HudStyle 为基准'; Ok = ($ihSrc -match '(?:private|internal) static GUIStyle SmallBoxStyle\(GUIStyle baseStyle, int fontSize\)' -and $ihSrc -match 's = new GUIStyle\(baseStyle\);' -and $ihSrc -match 'SmallBoxStyle\(hud, Conf\.Time\.FontSize\)') },
    # ---------- ----------
    @{ Name = '屏幕上不再有回放框'; Ok = ($ihSrc -notmatch 'DrawReplayBox' -and $ihSrc -notmatch 'ReplayBoxSettings' -and $ihSrc -notmatch 'HandleDrag\(6,') },
    @{ Name = '设置页里有「回放心率与时间」折叠项，里面画「记录」与「回放」两组设置'; Ok = ($iReplayFeature -ge 0 -and $ihSrc -match 'Tr\("Replay heart rate & time", "回放心率与时间"\)' -and $ihSrc -match '(?s)private static void DrawReplayFeatureSettings\(\).*?Hr\.DrawRecordSettings\(\);.*?Hr\.DrawReplayFileSettings\(\);') },
    @{ Name = '心率框 / 时间框 / 弹幕框至少显示一个，回放功能才能启用'; Ok = ($ihSrc -match 'internal static bool ReplayBoxesShown' -and $ihSrc -match 'get \{ return Conf\.Hr\.Enabled \|\| Conf\.Time\.Enabled \|\| Conf\.Live\.Enabled; \}' -and $ihSrc -match 'GUI\.enabled = boxes;' -and $ihSrc -match '先打开「心率框」「时间框」或「直播弹幕框」') },
    @{ Name = '没启用回放时：心率框只给实时心率、时间框只给本机时间、回放文件也不加载（等于完全回到旧行为）'; Ok = ($ihSrc -match '(?s)internal static bool ReplayFeatureOn\s*\{\s*get \{ return Conf\.Replay\.Enabled && ReplayBoxesShown; \}' -and $ihSrc -match '(?s)private static string ClockText\(\).*?if \(!ReplayFeatureOn\)' -and $hrSrc -match '(?s)private static int DisplayBpm\(\).*?if \(!Main\.ReplayFeatureOn\)' -and $hrSrc -match 'bool replayOn = Main\.Conf\.Hr\.ReplayEnabled && Main\.ReplayFeatureOn;') },
    @{ Name = '回放优先的心率值仍走 ReplayPreferredBpm（有回放给当时记录的心率，没有给实时心率）'; Ok = ($hrSrc -match 'internal static int ReplayPreferredBpm\(\)' -and $hrSrc -match '(?s)if \(S\.ReplayEnabled && _replayLoaded\)\s*\{\s*return ReplayBpmAt\(CurrentMapTime\);') },
    @{ Name = '记录 / 保存 / 回放三组设置都由「回放心率与时间」调用'; Ok = ($hrSrc -match 'internal static void DrawRecordSettings\(\)' -and $hrSrc -match 'internal static void DrawReplayFileSettings\(\)' -and $hrSrc -match 'internal static void DrawSaveSettings\(\)' -and $hrSrc -notmatch '_foldRecord' -and $ihSrc -match 'Hr\.DrawSaveSettings\(\)' -and $ihSrc -match 'Hr\.DrawRecordSettings\(\)') },
    @{ Name = '「记录」里两样都没开时提示存出来的文件只有谱面名字'; Ok = ($hrSrc -match 'Main\.Tr\("Record heart rate", "记录心率"\)' -and $hrSrc -match 'Main\.Tr\("Record time", "记录时间"\)' -and $hrSrc -match '两样都没开') },
    @{ Name = '可以选择只记录某个数据：心率列按 RecordBpm 写、墙钟列按 RecordWall 写'; Ok = ($hrSrc -match '_recBpm\.Add\(S\.RecordBpm && bpm > 0 \? bpm : 0\);' -and $hrSrc -match '(?s)if \(S\.RecordWall\)\s*\{\s*long nowWall') },
    @{ Name = '两个记录开关进 Hr 预设码第 24/25 位（老预设码没这两位就保持默认 true）'; Ok = ($hrSrc -match 'S\.RecordBpm \? "1" : "0",' -and $hrSrc -match 'S\.RecordWall \? "1" : "0"' -and $hrSrc -match 'if \(p\.Length > 23\) S\.RecordBpm = p\[23\] == "1";' -and $hrSrc -match 'if \(p\.Length > 24\) S\.RecordWall = p\[24\] == "1";') },
    # ---------- ----------
    @{ Name = '蓝牙桥不再自己挑设备'; Ok = ($brSrc -notmatch 'FindHrDevice' -and $brSrc -notmatch 'auto find' -and $brSrc -match 'no mac given') },
    @{ Name = '没给 --mac 时蓝牙桥只写状态、不连接'; Ok = ($brSrc -match '(?s)if \(mac == 0\)\s*\{.*?no device.*?while \(true\)') },
    @{ Name = '不给「已固定设备连不上就换一台」的后路（失败只重试同一台）'; Ok = ($brSrc -notmatch 'fallback to auto') },
    @{ Name = '没选设备就不启动蓝牙桥、也不自动连'; Ok = ($hrSrc -match 'if \(string\.IsNullOrEmpty\(S\.DeviceMac\)\) return;' -and $hrSrc -match 'if \(_manualStop\) return;' -and $hrSrc -match 'if \(!S\.AutoConnect && !_forceConnect\) return;') },
    @{ Name = '「自动连接已选设备」开关默认关 + 进 Hr 预设码第 26 位（老预设码没这位保持默认关）'; Ok = ($hrSrc -match 'public bool AutoConnect;' -and $hrSrc -match 'S\.AutoConnect \? "1" : "0"' -and $hrSrc -match 'if \(p\.Length > 25\) S\.AutoConnect = p\[25\] == "1";') },
    @{ Name = '第一次用（还没选过设备）自动替用户扫一次，而且只扫这一次'; Ok = ($hrSrc -match '(?:private|internal) static void AutoScanOnce\(\)' -and $hrSrc -match '(?s)(?:private|internal) static void AutoScanOnce\(\).*?if \(_autoScanned\) return;.*?_autoScanned = true;' -and $hrSrc -match '(?s)(?:HrBridgeHost\.)?AutoScanOnce\(\);\s*\r?\n\s*(?:HrBridgeHost\.)?EnsureBridge\(\);') },
    @{ Name = '用户点过「断开」之后本局不再自动连回来，点「连接 / 选设备」才连（_manualStop / _forceConnect）'; Ok = ($hrSrc -match '(?s)internal static void DisconnectNow\(\).*?(?:HrBridgeHost\.ManualStop|_manualStop) = true;' -and $hrSrc -match '(?s)internal static void ConnectNow\(\).*?(?:HrBridgeHost\.ManualStop|_manualStop) = false;.*?(?:HrBridgeHost\.ForceConnect|_forceConnect) = true;') },
    @{ Name = '设置页控件按实测宽度算宽 + 放不下自动换行'; Ok = ($ihSrc -match 'private static float _uiWidth = 600f;' -and $ihSrc -match 'private static void RowNeed\(float need\)' -and $ihSrc -match '(?s)private static void RowNeed\(float need\).*?GUILayout\.EndHorizontal\(\);\s*\r?\n\s*GUILayout\.BeginHorizontal\(\);' -and $ihSrc -match 'internal static float FitWidth\(GUIStyle style, string text, float min\)' -and $ihSrc -match '(?s)internal static bool Foldout\(string title, bool open\).*?GUILayoutUtility\.(?:GetLastRect|GetRect)\(') },
    @{ Name = '标签 / 开关 / 按钮都开了自动换行（长路径、长中文开关以前后半截被截掉）'; Ok = ($ihSrc -match '_uiLabel\.wordWrap = true;' -and $ihSrc -match '_uiToggle\.wordWrap = true;' -and $ihSrc -match '_uiButton\.wordWrap = true;') },
    @{ Name = '字体按钮 / 样式按钮 / 语言按钮不再写死过窄的宽度（字体名一长就显示不全）'; Ok = ($ihSrc -match 'if \(UiRowButton\(text, 140f\)\)' -and $ihSrc -match 'if \(UiRowButton\(text, 70f\)\)' -and $ihSrc -match 'if \(UiRowButton\(text, 100f\)\)') },
    @{ Name = '颜色滑条按剩余宽度伸缩（以前 R/G 行写死 428 宽，窗口一窄就顶出框）'; Ok = ($ihSrc -match 'float labW = FitWidth\(_uiLabel, label, 90f\);' -and $ihSrc -match 'color\.r = GUILayout\.HorizontalSlider\(color\.r, 0f, 1f, GUILayout\.ExpandWidth\(true\)\);' -and $ihSrc -match 'GUILayout\.Space\(Mathf\.Min\(labW \+ 68f, _uiWidth \* 0\.33f\)\);') },
    @{ Name = 'TUF 设置页的按钮行也用同一套换行排版（手动绑定 / 立即查询 / 版本行 / 底部三按钮）'; Ok = ([regex]::Matches($tufSrc, 'Main\.BeginUiRow\(\)').Count -ge 5 -and $tufSrc -match 's\.ManualId = Main\.UiRowField\(s\.ManualId \?\? "", 200f\);' -and $tufSrc -match 'Main\.Tr\("selected", "已选择"\)') },
    @{ Name = 'Tiles 行按 TUF 物量口径算'; Ok = ($ihSrc -match 'private static bool TryGetJudgedTileCounts\(out int passed, out int total\)' -and $ihSrc -match '!floor\.midSpin' -and $ihSrc -match 'passed = _judgedPrefix\[seq\];' -and $ihSrc -match 'total = _judgedPrefix\[count - 1\];' -and $ihSrc -match 'public bool TileCountExcludeAuto;') },
    @{ Name = '自动砖块做成可选开关'; Ok = ($ihSrc -match 'Conf\.TileCountExcludeAuto = GUILayout\.Toggle' -and $ihSrc -match 'excludeAuto && floor\.auto') },
    @{ Name = '非默认长按模式自动识别'; Ok = ($tufSrc -match 'private static bool ReadHoldBehaviorNormal\(\)' -and $tufSrc -match 'return ctrl\.strictHoldsSaved;' -and $tufSrc -match 'return Persistence\.holdBehavior == HoldBehavior\.Normal;' -and $tufSrc -match 'm \*= 0\.95;' -and $tufSrc -match 'TUF nohold: holdModeDefault=') },
    @{ Name = '自动砖块开关也进 TUF 预设段第 22 位'; Ok = ($tufSrc -match 'Main\.Conf\.TileCountExcludeAuto \? "1" : "0"' -and $tufSrc -match 'if \(p\.Length > 21\)' -and $tufSrc -match 'Main\.Conf\.TileCountExcludeAuto = p\[21\] == "1";') },
    # ---------- ----------
    @{ Name = '玩家框画在 if (!_hasValues) 之前'; Ok = ($iPlayerDraw -ge 0 -and $iHasValues -ge 0 -and $iPlayerDraw -lt $iHasValues -and $ihSrc -match 'DrawPlayer\(hudVisible\);') },
    @{ Name = '玩家框拖拽 id 用 11（与心率 7 / 时间 8 / TUF 9 / 判定统计 10 都不撞）'; Ok = ($ihSrc -match 'HandleDrag\(11, rect, ref s\.X, ref s\.Y\);') },
    @{ Name = '玩家框有「头像 / 名字 / 间距 / 字号 / 宽高」这些可调项'; Ok = ($ihSrc -match 'public float AvatarSize = 64f;' -and $ihSrc -match 'public float Gap = 12f;' -and $ihSrc -match 'public int FontSize;' -and $ihSrc -match 'HorizontalSlider\(s\.AvatarSize, 16f, 256f\)' -and $ihSrc -match 'HorizontalSlider\(s\.Gap, 0f, 120f\)' -and $ihSrc -match 'HorizontalSlider\(s\.FontSize, 0f, 100f\)' -and $ihSrc -match 'HorizontalSlider\(s\.W, 0f, 1000f\)' -and $ihSrc -match 'HorizontalSlider\(s\.H, 0f, 500f\)') },
    @{ Name = 'Steam 昵称 / 头像走反射，绝不硬引用 Steamworks（换游戏版本也不会让整个 mod 加载失败）'; Ok = ($ihSrc -match 'private static Type FindSteamType\(string fullName\)' -and $ihSrc -match 'Steamworks\.SteamClient' -and $ihSrc -match 'GetMediumAvatarAsync' -and $ihSrc -notmatch 'using Steamworks') },
    @{ Name = 'Steam 头像像素行要翻转（Steam 从上到下、Unity 从下到上，不翻就上下颠倒）'; Ok = ($ihSrc -match '\(h - 1 - y\) \* w \* 4') },
    @{ Name = 'PlayerBox 有 Steam 取不到时的退路：自定义名字 → Windows 用户名；头像 → 首字母占位圆'; Ok = ($ihSrc -match '(?s)internal static string PlayerDisplayName\(\).*?s\.UseSteamName.*?s\.PlayerName.*?Environment\.UserName' -and $ihSrc -match 'private static void DrawAvatarPlaceholder\(Rect rect, string name\)') },
    @{ Name = '框样式有两个新字段：灰底显隐 Fill + 预设风格 Style'; Ok = ($ihSrc -match 'public bool Fill = true;' -and $ihSrc -match 'public BoxStylePreset Style = BoxStylePreset\.Classic;' -and $ihSrc -match 'public enum BoxStylePreset') },
    @{ Name = '三个预设风格：当前风格（描边+灰底+圆角）/ 去掉灰底 / 去灰底+直角'; Ok = ($ihSrc -match '(?s)internal static void ApplyBoxStylePreset\(BoxStylePreset preset\).*?Conf\.GlobalBox\.Border = true;.*?Conf\.GlobalBox\.Fill = preset == BoxStylePreset\.Classic;.*?Conf\.GlobalBox\.Round = preset != BoxStylePreset\.Flat;.*?Conf\.Judge\.Round = Conf\.GlobalBox\.Round;') },
    @{ Name = '灰底显隐真的进绘制（BoxCache 的 fill 分支，不是只存了个没人读的字段）'; Ok = ($ihSrc -match '(?s)private static Texture2D Build\(int w, int h, int radius, bool border, bool fill\).*?if \(!fill\)\s*\{\s*blackA = 0f;' -and $ihSrc -match 'Conf\.GlobalBox\.Border, Conf\.GlobalBox\.Fill\)' -and $hrSrc -match 'Main\.Conf\.GlobalBox\.Border, Main\.Conf\.GlobalBox\.Fill\)' -and $tufSrc -match 'Main\.Conf\.GlobalBox\.Fill\), Main\.Conf\.GlobalBox\.BgColor\)') },
    @{ Name = '预设改成可保存的命名预设（Mods/InfoHud/Presets/*.ihp）+ 分享码仍可导入导出'; Ok = ($ihSrc -match 'private static string PresetDirPath' -and $ihSrc -match '"\.ihp"' -and $ihSrc -match 'internal static bool SavePreset\(string name\)' -and $ihSrc -match 'internal static bool ApplyPresetFile\(string path\)' -and $ihSrc -match 'internal static bool ExportPresetCode\(string path\)' -and $ihSrc -match 'internal static bool DeletePresetFile\(string path\)' -and $ihSrc -match 'internal static bool ApplyImportCode\(bool alsoSave\)') },
    @{ Name = '预设名过滤路径非法字符'; Ok = ($ihSrc -match 'char\[\] bad = Path\.GetInvalidFileNameChars\(\);' -and $ihSrc -match 'private static string PresetFileName\(string name\)') },
    @{ Name = '删除预设要二次确认（不静默删文件）'; Ok = ($ihSrc -match '_presetDelete' -and $ihSrc -match '(?s)Delete preset.*?Yes, delete') },
    @{ Name = '预设输入缓冲是 Settings 上的真字段（外部调用的输入框按路径读写，静态字段根本写不进去）'; Ok = ($ihSrc -match 'public string PresetName = "";' -and $ihSrc -match 'public string PresetImportCode = "";' -and $ihSrc -notmatch 'private static string _importCode') },
    @{ Name = '分享码只接受 v20：旧版本常量 / 版本分支都已删除，v11–v19 码被明确拒绝'; Ok = ($ihSrc -match 'if \(version != 20\)' -and $ihSrc -match 'Old share codes are no longer supported' -and $ihSrc -notmatch 'PresetV1[1-9]Numbers' -and $ihSrc -notmatch 'if \(version == 1[1-9]\)') },
    @{ Name = 'TUF / 心率 / 歌词 / 直播段不在这里解码（ImportPreset 自己会 FromBase64String）'; Ok = ($ihSrc -match 'string tufPreset = parts\[b \+ 5\];' -and $ihSrc -match 'string hrPreset = parts\[b \+ 6\];' -and $ihSrc -match 'string lyricsPreset = parts\[b \+ 7\];' -and $ihSrc -match 'string livePreset = parts\[b \+ 8\];' -and $ihSrc -notmatch 'UnB64\(parts\[b \+ 5\], out tufPreset\)') },
    @{ Name = '外部调用页要调的那几个无参入口都在（保存 / 套用 / 删除 / 导出 / 导入 / 刷新 / 重载头像）'; Ok = ($ihSrc -match 'public static bool SavePresetFromName\(\)' -and $ihSrc -match 'public static bool ApplyPresetFromName\(\)' -and $ihSrc -match 'public static bool DeletePresetFromName\(\)' -and $ihSrc -match 'public static bool CopyPresetCodeFromName\(\)' -and $ihSrc -match 'public static bool ImportPresetCodeAsPreset\(\)' -and $ihSrc -match 'public static void ReloadPresetListFromUi\(\)' -and $ihSrc -match 'public static void ReloadPlayerAvatar\(\)' -and $ihSrc -match 'public static void ApplyBoxStyleFromSetting\(\)' -and $ihSrc -match 'public static string PresetSummary') }

    # ---------- ----------
    @{ Name = '心率桥先等「设备在广播」再连，不再每 2 秒硬连一次（连不上时那是把适配器状态搞乱的主因）'; Ok = ($brSrc -match 'private static void StartAdvertWatch\(ulong mac\)' -and $brSrc -match 'private static bool DeviceIsAdvertising\(\)' -and $brSrc -match 'StartAdvertWatch\(mac\);' -and $brSrc -notmatch 'await Task\.Delay\(busy \? 8000 : 2000\)') },
    @{ Name = '等广播时状态写 waiting for broadcast'; Ok = ($brSrc -match '_status = "waiting for broadcast";' -and $hrSrc -match 'waiting for broadcast' -and $hrSrc -match 'internal static string StatusLine\(\)') },
    @{ Name = '广播监听被系统停掉（蓝牙重启）要自己重开，否则「等广播」会变成永远等不到；连上时主动暂停、断开后恢复'; Ok = ($brSrc -match 'OnAdvertWatcherStopped' -and $brSrc -match 'advert watcher restarted' -and $brSrc -match 'if \(_adWatchPaused\) return;' -and $brSrc -match 'PauseAdvertWatch\(\);' -and $brSrc -match 'ResumeAdvertWatch\(\);') },
    @{ Name = '每 30 秒仍硬连一次兜底（有些设备连过一次就不再广播，只看广播会永远等）'; Ok = ($brSrc -match 'bool direct = \(nowForDirect - lastDirectMs > 30000\);') },
    @{ Name = '连不上时退避时间逐轮拉长、AccessDenied 等更久'; Ok = ($brSrc -match 'int delay = busy \? 12000 : Math\.Min\(9000, 1500 \* Math\.Max\(1, failures\)\);') },
    @{ Name = '桥 20 秒没写 live 文件 = 卡死 → mod 踢它一次（60 秒冷却）；状态行翻译成人话'; Ok = ($hrSrc -match 'private static void CheckBridgeHealth\(\)' -and $hrSrc -match 'if \(age < 20\) return;' -and $hrSrc -match '_lastBridgeKick < 60f' -and $hrSrc -match 'CheckBridgeHealth\(\);' -and $hrSrc -match 'public static string StatusText') },
    @{ Name = '预设名字留空自动起「预设 1」'; Ok = ($ihSrc -match 'private static string NextPresetName\(\)' -and $ihSrc -match 'clean = NextPresetName\(\);' -and $ihSrc -notmatch 'Give the preset a name first') },
    @{ Name = '预设可以改名（行内两步，不弹窗）；重名要拒绝'; Ok = ($ihSrc -match 'internal static bool RenamePresetFile\(string path, string newName\)' -and $ihSrc -match 'A preset with that name already exists' -and $ihSrc -match '_presetRename' -and $ihSrc -match 'Rename it') },

    # ---------- ----------
    @{ Name = '去掉灰底时描边是「外环减内环」，框里必须真透明（以前整块白形照画 → 去掉灰底变一片白）'; Ok = ($ihSrc -match 'float outer = ShapeAlpha\(cx, cy, w, h, radius\);' -and $ihSrc -match 'whiteA = Mathf\.Clamp01\(outer - inner\) \* borderAlpha;' -and $ihSrc -match 'float inner = ShapeAlpha\(cx - borderWidth') },
    @{ Name = '有灰底时仍是老画法（整块白形 + 内层黑芯），像素不许变'; Ok = ($ihSrc -match '(?s)else if \(fill\)\s*\{\s*whiteA = outer \* borderAlpha;' -and $ihSrc -match 'blackA = border \? inner \* fillAlpha : outer \* fillAlpha;') },
    @{ Name = '预设风格第一档叫「默认」（不再叫「当前风格」）'; Ok = ($ihSrc -match 'BoxStyleButton\(Tr\("Default", "默认"\)' -and $ihSrc -match 'Tr\("default \(outline \+ grey background \+ rounded\)", "默认（描边 \+ 灰底 \+ 圆角）"\)' -and $ihSrc -notmatch '当前风格') }
    # ---------- ----------
    @{ Name = '预设码 v20 = 125 数值 + 9 字符串，判定统计框 / 时间框 / 采样模式 / 回放都在里面'; Ok = ($ihSrc -match 'private const int PresetV20Numbers = 125;' -and $ihSrc -match 'private const int PresetV20Strings = 9;' -and $ihSrc -match 'Conf\.Judge\.TextFollowValue = values\[101\]' -and $ihSrc -match 'Conf\.Time\.H = Mathf\.Clamp\(values\[109\]' -and $ihSrc -match 'Conf\.SamplingMode = \(SamplingMode\)Mathf\.Clamp\(\(int\)values\[81\]' -and $ihSrc -match 'Conf\.Replay\.Enabled = values\[110\]') },
    @{ Name = '旧版本分享码（v11–v19）被拒绝，不再兼容'; Ok = ($ihSrc -match 'if \(version != 20\)' -and $ihSrc -match '旧版分享码已不再支持' -and $ihSrc -notmatch 'else if \(version == 1[1-9]\)' -and $ihSrc -notmatch 'version == 1[1-9]') },
    @{ Name = '「保存」每次新增一份：同名自动加 2 / 3 …（只有列表里的「覆盖」才盖）'; Ok = ($ihSrc -match 'private static string UniquePresetName\(string baseName\)' -and $ihSrc -match 'if \(!overwrite\)\s*\{\s*clean = UniquePresetName\(clean\);' -and $ihSrc -match 'SavePreset\(PresetLabel\(path\), true\);') },
    @{ Name = 'TUF 框也吃全局「底色」（以前写死 Color.white，全局改色对它不生效）'; Ok = ($tufSrc -match 'Main\.Conf\.GlobalBox\.Fill\), Main\.Conf\.GlobalBox\.BgColor\);' -and $tufSrc -notmatch 'Main\.Conf\.GlobalBox\.Fill\), Color\.white') },
    @{ Name = '框样式有「恢复为默认外观」按钮（描边 + 灰底 + 圆角 + 白底，判定统计框两项一起回去）'; Ok = ($ihSrc -match 'internal static void ResetBoxStyle\(\)' -and $ihSrc -match 'Conf\.GlobalBox\.Fill = true;' -and $ihSrc -match 'Conf\.GlobalBox\.BgColor = Color\.white;' -and $ihSrc -match 'Conf\.Judge\.BgColor = Color\.white;' -and $ihSrc -match 'Restore the default box style') },
    @{ Name = '玩家框「只在游戏内显示」按场景判； 起弹幕框复用同一判据'; Ok = ($ihSrc -match '(private|internal) static bool InGameForBoxes\(\)' -and $ihSrc -match 'ADOBase\.isLevelSelect \|\| ADOBase\.isCLS \|\| ADOBase\.isFreeroamScene' -and $ihSrc -match 'ADOBase\.editor\.inStrictlyEditingMode' -and $ihSrc -match 'bool want = visible && s\.Enabled && \(!s\.OnlyInGame \|\| InGameForBoxes\(\)\)') },
    # ---------- ----------
    @{ Name = '滑入/滑出方向都按「框边离哪条屏幕边最近」选（靠左从左、靠下从下…）； 修过判等方向'; Ok = ($ihSrc -match 'private static Vector2 EdgeExit\(Rect rect, out float distance\)' -and $ihSrc -match 'float dl = rect\.x;' -and $ihSrc -match 'float db = sh - rect\.yMax;' -and $ihSrc -match 'if \(dl <= nearest\)' -and $ihSrc -notmatch 'nearest <= dl' -and $ihSrc -match 'return new Vector2\(-1f, 0f\);' -and $ihSrc -match 'return new Vector2\(0f, 1f\);') },
    @{ Name = '八个画框点都接滑动状态机（四框/音乐信息/进度框/时间/玩家/判定统计 + TUF + 心率）； 起全接'; Ok = ([regex]::Matches($ihSrc, 'if \(!SlideBegin\(').Count -eq 6 -and $tufSrc -match 'Main\.SlideBegin\(9, want, rect, out slide\)' -and $hrSrc -match 'Main\.SlideBegin\(7, want, rect, out slide\)') },
    @{ Name = '滑入/滑出都是「谁刚出现 / 谁刚消失谁滑」；状态按 Time.frameCount 每帧只滚一次'; Ok = ($ihSrc -match 'private sealed class SlideState' -and $ihSrc -match 'public bool Wanted;' -and $ihSrc -match 'st\.WantedPrev = st\.Wanted;' -and $ihSrc -match 'if \(!st\.WantedPrev && st\.InStart < 0f && Conf\.SlideIn' -and $ihSrc -match 'st\.OutStart = now;' -and $ihSrc -match 'if \(Time\.frameCount == _slideFrame\)') },
    @{ Name = '滑入开关 / 时长在设置里（布局页），也进分享码 v20；滑出开关 / 时长也在'; Ok = ($ihSrc -match 'public bool SlideIn = true;' -and $ihSrc -match 'public int SlideInMs = 450;' -and $ihSrc -match 'Slide the boxes in from the screen edge when a level starts' -and $ihSrc -match 'Conf\.SlideIn = values\[111\] > 0\.5f;' -and $ihSrc -match 'Conf\.SlideInMs = Mathf\.Clamp\(\(int\)values\[112\], 120, 2000\);' -and $ihSrc -match 'public bool SlideOut = true;' -and $ihSrc -match 'public int SlideOutMs = 380;' -and $ihSrc -match 'Conf\.SlideOut = values\[123\] > 0\.5f;' -and $ihSrc -match 'Conf\.SlideOutMs = Mathf\.Clamp\(\(int\)values\[124\], 80, 2000\);') }
    # ---------- ----------
    @{ Name = 'HUD 全关的口径集中在一个函数里，判定条按它回原位 / 重新套回设置'; Ok = ($ihSrc -match 'private static bool HudAllOff\(\)' -and $ihSrc -match 'public bool JudgeBarRestoreWhenHidden = true;' -and $ihSrc -match 'bool restore = !Conf\.JudgeBarEnabled' -and $ihSrc -match 'Conf\.JudgeBarRestoreWhenHidden && HudAllOff\(\)' -and $ihSrc -match 'float scale = restore \? meter\.meterScale : meter\.meterScale \* Conf\.JudgeBarScale;') },
    # ---------- ----------
    @{ Name = '外部调用的 InfoHud 页不许再按「功能开关」整片隐藏（外部 Schema 缺失时跳过）'; Ok = ($schemaSrc -eq $null -or $schemaSrc -notmatch 'RowSpecs\.[^\n]*\.W\("(Player|Judge|Hr|Time|Tuf)\.Enabled==true') }
    # ---------- ----------
    @{ Name = '结算页附加行：追在 DetailedResults.textComponent 后面，原文留着能撤回（不能只追不撤）'; Ok = ($ihSrc -match 'private static void ApplyEndResults\(\)' -and $ihSrc -match 'ctrl\.detailedResults' -and $ihSrc -match '_endBase \+ "\\n" \+ Meow\.Apply\(body\)' -and $ihSrc -match '(?s)private static void RestoreEndResults\(\).*?text\.text = baseText;') },
    @{ Name = '结算页附加行每帧比对「还是不是我们写的那段」（游戏重写文本后不能越叠越多）'; Ok = ($ihSrc -match 'if \(!_endApplied \|\| cur != _endWritten\)' -and $ihSrc -match 'text\.verticalOverflow = VerticalWrapMode\.Overflow;' -and $ihSrc -match 'private static void EnsureEndTextHeight\(Text text\)') },
    @{ Name = '结算行三个数据都在，且格式与时间框一致（时间框那个 ClockText）'; Ok = ($ihSrc -match 'EndResultsLabel\(Tr\("Avg HR", "平均心率"\) \+ ": "\)' -and $ihSrc -match 'EndResultsLabel\(Tr\("Clear time", "通过时间"\) \+ ": "\)' -and $ihSrc -match 'EndResultsLabel\("TUF Score: "\)' -and $ihSrc -match '_endClock = ClockText\(\);') },
    @{ Name = '平均心率取这一局的采样点（0 = 没信号要跳过，否则蓝牙断一会儿就拉低平均）'; Ok = ($hrSrc -match 'internal static bool ResultsAverageBpm\(out int bpm\)' -and $hrSrc -match 'private static bool AverageOf\(List<int> values, out int bpm\)' -and $hrSrc -match 'if \(v <= 0\) continue;') },
    @{ Name = 'TUF Score 走 Tuf 自己那套（计分条件不满足给 ×，没匹配到返回 false）'; Ok = ($tufSrc -match 'internal static bool ResultsScore\(out string text\)' -and $tufSrc -match 'if \(!ScoreAllowed\(\)\)' -and $tufSrc -match 'ComputeScore\(out score, out xacc\)') },
    @{ Name = '结算文本 Y 偏移：设置字段 + 滑条 + 离开结算页还原（不能把游戏的排版改坏）'; Ok = ($ihSrc -match 'public float EndResultsY;' -and $ihSrc -match 'Conf\.EndResultsY = Mathf\.Round\(GUILayout\.HorizontalSlider\(Conf\.EndResultsY, -300f, 300f\)\);' -and $ihSrc -match 'rt\.anchoredPosition = new Vector2\(pos\.x, target\);' -and $ihSrc -match 'private static void RestoreEndTextBox\(Text text\)') },
    @{ Name = '分享码 v20 带结算附加行两项'; Ok = ($ihSrc -match 'Conf\.EndResultsEnabled = values\[113\] > 0\.5f;' -and $ihSrc -match 'Conf\.EndResultsY = Mathf\.Clamp\(Mathf\.Round\(values\[114\]\), -300f, 300f\);' -and $ihSrc -notmatch 'PresetV15Numbers') },
    @{ Name = 'v20 只带非身份设置：身份字段占位且不导入（语言/玩家名/头像/字体/结算文本/房间号）'; Ok = ($ihSrc -match 'sb\.Append\("20"\);' -and $ihSrc -match 'public Color EndResultsLabelColor = Color\.white;' -and $ihSrc -match 'Conf\.EndResultsValueColor = new Color\(Mathf\.Clamp01\(values\[119\]\)' -and $ihSrc -match 'RgbHex\(Conf\.EndResultsValueColor\)' -and $ihSrc -match 'Conf\.JudgeBarRestoreWhenHidden = values\[125\] > 0\.5f;' -and $ihSrc -match 'Lyrics\.ExportPreset\(\)' -and $ihSrc -match 'Lyrics\.ImportPreset\(lyricsPreset\)' -and $ihSrc -match 'Live\.ExportPreset\(\)' -and $ihSrc -match 'Live\.ImportPreset\(livePreset\)' -and $ihSrc -match 'private const int PresetV20Numbers = 125;' -and $ihSrc -notmatch 'Conf\.Player\.PlayerName = playerName' -and $ihSrc -notmatch 'Conf\.EndTextCustom = customText' -and $liveSrc -match '分享码不带房间号' -and $lyrSrc -match '字体文件名不进分享码') },
    @{ Name = '内置 YW 预设不再随 mod：资源文件 / 嵌入资源 / 安装函数都删除（已装用户文件不动）'; Ok = (-not (Test-Path (Join-Path $PSScriptRoot '..\src\BuiltInPresets\YW.ihp')) -and $buildSrc -notmatch 'BuiltInPresets|BuiltIn\.YW' -and $ihSrc -notmatch 'EnsureBuiltInPreset|BuiltInPreset' -and $ihSrc -notmatch 'built-in preset') },
    @{ Name = '直播登录凭证模板使用新的提示文案（示例.txt）'; Ok = ($liveSrc -match '填写后弹幕姬将会显示头像与昵称' -and $liveSrc -match 'SESSDATA :' -and $liveSrc -notmatch '===== InfoHud 直播弹幕') },
    @{ Name = 'User-Agent 版本里的 φ 转成 ASCII phi（否则 TUF / LRCLIB 请求头非法，TUF 框不显示）'; Ok = ($ihSrc -match 'internal static string HeaderSafeVersion' -and $ihSrc -match "c == 'φ'" -and $ihSrc -match 'Append\("phi"\)' -and $ihSrc -match 'v = HeaderSafeVersion\(v\);') },
    @{ Name = '昵称截断由开关控制（关掉后不截断；开关或字数一变要清高度缓存）'; Ok = ($liveSrc -match 'public bool AutoClipName = true;' -and $liveSrc -match 'if \(!S\.AutoClipName\)' -and $liveSrc -match 'if \(S\.AutoClipName != clipBefore\)') },
    @{ Name = '昵称字数上限导入时接受 0（不限制不能被夹成 2）'; Ok = ($liveSrc -match 'Mathf\.Clamp\(I\(p\[19\], s\.MaxNameChars\), 0, 40\)' -and $liveSrc -notmatch 'MaxNameChars\), 2, 40\)') },
    @{ Name = '直播预设段末尾有昵称截断位，旧码缺位保持默认（缺位不等于关掉）'; Ok = ($liveSrc -match 'parts\.Add\(s\.AutoClipName \? "1" : "0"\);' -and $liveSrc -match 'if \(p\.Length > 55\) s\.AutoClipName = p\[55\] != "0";' -and $liveSrc -notmatch 'if \(p\.Length > 56\) s\.AutoClipName') },
    @{ Name = '弹幕框有「启动游戏时自动显示」开关，默认开；启动时只改显示状态'; Ok = ($liveSrc -match 'public bool AutoShowOnStart = true;' -and $liveSrc -match '_hotkeyHidden = S != null && !S\.AutoShowOnStart;') },
    @{ Name = '隐藏时保留连接与录制：断开只在关闭录制时生效；收包 / 录制代码不判隐藏状态'; Ok = ($liveSrc -match 'if \(S\.DisconnectWhenHidden && !S\.RecordDanmaku\)' -and $drainCode -match 'private static void DrainInbox' -and $recordCode -match 'private static void RecordOne' -and $drainCode -notmatch '_hotkeyHidden' -and $recordCode -notmatch '_hotkeyHidden') },
    @{ Name = '含中文的弹幕行使用系统 CJK 字体（量高度与绘制共用同一套样式）'; Ok = ($liveSrc -match 'private static GUIStyle StyleOf\(LiveMsg m\)' -and $liveSrc -match 'm\.Cjk = HasCjk\(rich\);' -and $liveSrc -match 'GUIStyle style = StyleOf\(m\);' -and $liveSrc -match '_msgCjkStyle\.font = cjk != null \? cjk : font;' -and $ihSrc -match 'internal static Font CjkHudFont') },
    @{ Name = 'IMGUI 绘制吸附到整像素（文字位置取整、纹理四边取整）'; Ok = ($hudSrc -match 'private static Rect DeviceText\(Rect r\)' -and $hudSrc -match 'GUI\.Label\(DeviceText\(rect\)' -and $hudSrc -match 'Mathf\.Ceil\(r\.width \* s\)') },
    @{ Name = '直播预设段末尾有启动自动显示位，旧码缺位保持默认'; Ok = ($liveSrc -match 'parts\.Add\(s\.AutoShowOnStart \? "1" : "0"\);' -and $liveSrc -match 'if \(p\.Length > 56\) s\.AutoShowOnStart = p\[56\] != "0";') },
    @{ Name = '结算三数据在回放时用心率回放文件的数据（不是本局实时采样）'; Ok = ($hrSrc -match '(?s)internal static bool ResultsAverageBpm\(out int bpm\).*?Main\.ReplayFeatureOn && _replayLoaded && _replayBpm != null') },
    @{ Name = '回放文件名 = 曲师-音乐 [起点%~终点%] 精准度 日期（时分秒用点，Windows 不允许冒号）'; Ok = ($hrSrc -match 'private static string RecordFileName\(int startPct, int endPct\)' -and $hrSrc -match '_recSongArtist \+ "-" \+ _recSongName' -and $hrSrc -match 'yyyy-MM-dd HH\.mm\.ss') },
    @{ Name = '选回放文件弹的是 Windows 原生对话框（走共用 NativeFilePick，不是自绘）'; Ok = ($hrSrc -match 'AdoNativePick\.NativeFilePick\.BeginFile\(' -and $hrSrc -notmatch 'DrawBrowserCore' -and $hrSrc -notmatch 'GetOpenFileNameW\(') },
    @{ Name = '原生对话框异步收结果：Begin 之后在 Tick 里 Poll（主线程绝不等）'; Ok = ($hrSrc -match 'private static void TickPickReplayFile\(\)' -and $hrSrc -match 'AdoNativePick\.NativeFilePick\.Poll\(_pickReq\)' -and $hrSrc -match 'TickPickReplayFile\(\);' -and $hrSrc -notmatch 'SetApartmentState') },
    @{ Name = '共用选择框源码：STA 线程 + 临时切窗口模式 + 顶到最前（缺一样就会看不见/卡死）'; Ok = ((Test-Path (Join-Path $PSScriptRoot '..\src\NativeFilePick.cs')) -and ((Get-Content (Join-Path $PSScriptRoot '..\src\NativeFilePick.cs') -Raw -Encoding UTF8) -match 'SetApartmentState\(ApartmentState\.STA\)') -and ((Get-Content (Join-Path $PSScriptRoot '..\src\NativeFilePick.cs') -Raw -Encoding UTF8) -match 'Screen\.fullScreenMode = FullScreenMode\.Windowed') -and ((Get-Content (Join-Path $PSScriptRoot '..\src\NativeFilePick.cs') -Raw -Encoding UTF8) -match 'HWND_TOPMOST')) },
    @{ Name = '外部（外部调用）只写 ReplayFile 也要自动加载回放'; Ok = ($hrSrc -match 'if \(Main\.ReplayFeatureOn && want\.Length > 0 && want != _lastReplayFile\)' -and $hrSrc -match 'S\.ReplayEnabled = true;') },
    @{ Name = '统一设置窗口已删除'; Ok = (-not (Test-Path (Join-Path $PSScriptRoot '..\src\SettingsWindow.cs')) -and $ihSrc -notmatch 'SettingsWindow' -and $ihSrc -notmatch 'SettingsWindowScale' -and $lyrSrc -notmatch 'EmbeddedMode') },
    @{ Name = '歌词对齐窗口 Shift+F6'; Ok = ($lyrSrc -match 'InputBlock\.GetKeyDown\(KeyCode\.F6\)' -and $lyrSrc -match 'Shift \+ F6 to toggle' -and $lyrSrc -match 'Open the alignment window \(Shift\+F6\)') },
    @{ Name = '直播独立设置窗口已删除'; Ok = (-not (Test-Path (Join-Path $PSScriptRoot '..\src\LiveWindow.cs')) -and $ihSrc -notmatch 'LiveWindow' -and $ihSrc -notmatch 'Open the live settings window' -and $liveSrc -notmatch 'WindowScale' -and $ihSrc -notmatch 'BeginOverlayUi') },
    @{ Name = '直播设置内嵌在设置页里'; Ok = ($ihSrc -match '(?s)private static void DrawSectionLive\(\).*?Live\.DrawSettings\(\);' -and $ihSrc -match '(?s)private static void DrawReplayFeatureSettings\(\).*?Live\.DrawRecordSettings\(\);') },
    @{ Name = '窗口打开时挡掉游戏输入（Input + EventSystem + 光标）'; Ok = ($ihSrc -match 'InputBlock\.EnsureInstalled\(\);' -and $lyrSrc -match 'InputBlock\.SetActive\(true\);' -and $lyrSrc -match 'InputBlock\.SetActive\(false\);' -and $lyrSrc -match 'InputBlock\.Enforce\(_windowOpen\);' -and (Get-Content (Join-Path $PSScriptRoot '..\src\InputBlock.cs') -Raw -Encoding UTF8) -match 'static void MuteEventSystem\(\)' -and (Get-Content (Join-Path $PSScriptRoot '..\src\InputBlock.cs') -Raw -Encoding UTF8) -match 'Patch\("GetMouseButton"' -and (Get-Content (Join-Path $PSScriptRoot '..\src\InputBlock.cs') -Raw -Encoding UTF8) -match 'Patch\("get_mousePosition"') },
    @{ Name = '挡输入时 mod 自己的热键仍可读'; Ok = ($lyrSrc -match 'InputBlock\.GetKey\(KeyCode\.LeftShift\)' -and $lyrSrc -match 'InputBlock\.GetKeyDown\(KeyCode\.F6\)') },
    @{ Name = '关掉 mod 时释放输入闸门'; Ok = ($ihSrc -match '(?s)private static bool OnToggle.*?Lyrics\.CloseWindow\(\);') },
    @{ Name = 'build.ps1 引用 0Harmony'; Ok = ((Get-Content (Join-Path $PSScriptRoot '..\build.ps1') -Raw -Encoding UTF8) -match '0Harmony\.dll') },
    @{ Name = '源码树不含 TUF 图标（只剩 Icons\broadcast.png）'; Ok = ($srcPngOk -and -not (Test-Path (Join-Path $PSScriptRoot '..\src\tuf-icons'))) },
    @{ Name = '图标目录仍是 tuf-icons，由 mod 启动时建出空目录'; Ok = ($tufSrc -match 'Path\.Combine\(_entryMod\.Path, "tuf-icons"\)' -and $tufSrc -match 'private static void EnsureIconsDir\(\)' -and $tufSrc -match 'EnsureIconsDir\(\);') },
    @{ Name = '设置页显示图标数量 / 打开文件夹 / 重新加载'; Ok = ($tufSrc -match 'internal static int IconCount\(\)' -and $tufSrc -match 'internal static void OpenIconsFolder\(\)' -and $tufSrc -match 'internal static void ReloadIcons\(\)' -and $tufSrc -match 'UseShellExecute = false;') },
    @{ Name = 'IconsFolder 已删，预设槽位保留空串'; Ok = ($tufSrc -notmatch '\bIconsFolder\b' -and $tufSrc -match '(?s)ExportPreset\(\).*?"",') },
    @{ Name = '滑出时图标不消失（_lastIcon 仅在 want==false 时兜底）'; Ok = ($tufSrc -match 'private static Texture2D _lastIcon;' -and $tufSrc -match '_lastIcon = icon;' -and $tufSrc -match 'else if \(!want\)' -and $tufSrc -match 'icon = _lastIcon;') },
    @{ Name = 'Main 拆成 8 个 partial 文件'; Ok = (@($mainParts | Where-Object { $mainPartText.Contains('public static partial class Main') }).Count -eq 8) },
    @{ Name = '拆分后静态初始化顺序不变（依赖 JudgeDots.Length 的字段与 JudgeDots 同文件）'; Ok = ($judgePartText -match '_judgeCounts = new int\[JudgeDots\.Length\];' -and $judgePartText -match '_judgeCountContent = new GUIContent\[JudgeDots\.Length\];' -and $judgePartText -match '_judgeCountW = new float\[JudgeDots\.Length\];' -and $coreMainText -notmatch 'JudgeDots\.Length') },
    @{ Name = '拆分后单文件保持可读（每个 Main 文件 < 1700 行）'; Ok = (@($mainParts | Where-Object { (Get-Content (Join-Path $PSScriptRoot "..\src\$_") | Measure-Object).Count -ge 1700 }).Count -eq 0) },
    @{ Name = '公开 API（TUF）用 mod 自己的 UA，不伪装浏览器、不发 Accept-Language'; Ok = ($coreMainText -match 'internal static string UserAgent' -and $tufSrc -match 'User-Agent", Main\.UserAgent' -and $tufSrc -notmatch 'Mozilla/5\.0' -and $tufSrc -notmatch 'Accept-Language') },
    @{ Name = 'LRCLIB（公开）用 mod UA；网易云保留浏览器 UA，全文件仅这一处'; Ok = ($lyrSrc -match 'User-Agent", Main\.UserAgent' -and $lyrSrc -match 'const string NetEaseUa' -and $lyrSrc -match 'User-Agent", NetEaseUa' -and ([regex]::Matches($lyrSrc, 'Mozilla/5\.0')).Count -eq 1) },
    @{ Name = 'B 站直播仍需浏览器 UA'; Ok = ($liveSrc -match 'internal const string Ua') },
    # ---------- 设置页 UI 文案 ----------
    @{ Name = '直播设置：自动显示文案精简、隐藏说明删除、快捷键常开且只保留按键设置'; Ok = ($liveCode -notmatch '关掉 = 启动保持隐藏' -and $liveCode -notmatch '快捷键和弹幕录制照常工作' -and $liveCode -notmatch '被快捷键隐藏只是不画' -and $liveCode -notmatch 'Toggle the box with a hotkey' -and $liveCode -notmatch '用快捷键开关这个框' -and $liveCode -match 'public bool HotkeyEnabled = true;' -and $liveCode -notmatch 'if \(!S\.HotkeyEnabled\)') },
    @{ Name = '直播状态栏图标放大且状态栏高度同步'; Ok = ($liveCode -match 'return Mathf\.Clamp\(line \* 1\.8f, 24f, 48f\);' -and $liveCode -match 'float statusH = S\.ShowStatusBar \? StatusBarHeight\(\) : 0f;' -and $liveCode -match 'float icon = StatusIconSize\(\);') },
    @{ Name = '设置页：自动对齐写明是哪两个框；结算说明与恢复白色按钮已删；重置说明末尾为「等」'; Ok = ($ihSrc -match 'Auto Y align \(box 1: BPM / Tiles, box 2: XACC / Progress / Attempt\)' -and $ihSrc -match '第 1 框 BPM / 格子，第 2 框 XACC / 进度 / 尝试' -and $ihSrc -notmatch '两个都恢复白色' -and $ihSrc -notmatch '加在游戏自带的「精准度' -and $ihSrc -notmatch '把整段结算文本' -and $ihSrc -match '字体文件等。' -and $ihSrc -notmatch '字体文件都不动') },
    @{ Name = 'TUF 图标提示：前往 TUF 网站下载并放入图标文件夹'; Ok = ($tufSrc -match '显示图标需前往TUF网站下载相关文件并放入图标文件夹' -and $tufSrc -match 'download the relevant files from the TUF website' -and $tufSrc -notmatch '没有图标时框里只显示难度名') },
    # ---------- meow text mode ----------
    @{ Name = 'meow trigger only through the preset input apply path, not named preset files'; Ok = ($mainPartText -match '(?s)internal static bool ApplyImportCode\(bool alsoSave\).*?if \(Meow\.Active\) return false;.*?if \(Meow\.IsTriggerCode\(Conf\.PresetImportCode\)\).*?Meow\.Enter\(\);.*?return true;.*?string error;' -and $applyTryBody -notmatch 'Meow\.Enter\(' -and $meowCode -match 'TriggerCode = "喵喵喵"' -and $meowCode -match 'code\.Trim\(\), TriggerCode, StringComparison\.Ordinal') },
    @{ Name = 'meow state is runtime-only and resets on load / mod disable'; Ok = ($meowCode -match 'private static volatile bool _active;' -and $meowCode -notmatch 'XmlElement|XmlAttribute|Save\(|Load<' -and $ihSrc -match 'Meow\.ResetForLoad\(\);' -and $ihSrc -match 'Meow\.EnsureInstalled\(modEntry\.Logger\);' -and $ihSrc -match 'if \(!value\)\s*\{[^}]*?Meow\.Reset\(\);') },
    @{ Name = 'meow converts each Unicode letter to one 喵, keeping digits / punctuation / rich-text tags'; Ok = ($meowCode -match 'CharUnicodeInfo\.GetUnicodeCategory\(text, i\)' -and $meowCode -match 'UnicodeCategory\.OtherLetter' -and $meowCode -match 'RichTagEnd\(string text, int start\)' -and $meowCode -match 'sb\.Append\(MeowChar\);' -and $meowCode -match 'IsSurrogatePair') },
    @{ Name = 'HUD text and measurements pass through the Meow filter for both backends'; Ok = (([regex]::Matches($hudSrc, 'if \(Meow\.Active\) text = Meow\.Apply\(text, style != null && style\.richText\);')).Count -ge 4 -and $hudSrc -match 'Painter\.Label\(rect, text' -and $hudSrc -match 'Painter\.Button\(rect, text' -and $hudSrc -match 'Painter\.Measure\(text, style\)' -and $hudSrc -match 'Painter\.CalcHeight\(text, style, width\)') },
    @{ Name = 'settings UI text is filtered inside UiDepth only (Label/Button/Toggle/Box/DoTextField and layout DoGetRect)'; Ok = ($meowCode -match '"Label"' -and $meowCode -match '"Button"' -and $meowCode -match '"Toggle"' -and $meowCode -match '"Box"' -and $meowCode -match '"DoTextField"' -and $meowCode -match '"DoGetRect"' -and $meowCode -match 'typeof\(GUILayoutUtility\)' -and $meowCode -match 'if \(!_active \|\| _uiDepth <= 0 \|\| content == null\)' -and $meowCode -match 'content = new GUIContent\(meow, content\.image, content\.tooltip\)') },
    @{ Name = 'settings UI stays clickable / expandable (GUI.enabled not disabled); normal buttons return false, Toggle / Slider keep old values, Foldout is allowed'; Ok = ($settingsUiCode -notmatch 'GUI\.enabled\s*=\s*false' -and $settingsUiCode -match 'Meow\.BeginFoldoutClick\(\);\s*try\s*\{\s*clicked = GUI\.Button\(rect, content, _uiFoldout\);\s*\}\s*finally\s*\{\s*Meow\.EndFoldoutClick\(\);' -and $settingsUiCode -match '(?s)private static void OnSettingsGUI\(.*?Meow\.BeginUiScope\(\);.*?try\s*\{\s*DrawSettingsGUI\(modEntry\);.*?finally\s*\{[^}]*?Meow\.EndUiScope\(\);' -and $meowCode -match '(?s)GuiButtonPostfix\(ref bool __result\).*?if \(_active && _uiDepth > 0 && _foldoutClickDepth <= 0\) __result = false;' -and $meowCode -match '(?s)GuiTogglePostfix\(bool value, ref bool __result\).*?__result = value;' -and $meowCode -match '(?s)GuiSliderPostfix\(float value, ref float __result\).*?__result = value;' -and $meowCode -match 'typeof\(GUI\), "HorizontalSlider"' -and $meowCode -match 'typeof\(GUI\), "Button", new\[\] \{ typeof\(Rect\), typeof\(GUIContent\), typeof\(GUIStyle\) \}, guiPrefix, buttonPostfix' -and $meowCode -match 'typeof\(GUI\), "Toggle", new\[\] \{ typeof\(Rect\), typeof\(bool\), typeof\(GUIContent\), typeof\(GUIStyle\) \}, guiPrefix, togglePostfix' -and $settingsUiCode -match 'style\.CalcSize\(new GUIContent\(Meow\.Apply\(text\)\)\)\.x \+ 18f') },
    @{ Name = 'active meow mode blocks saving, HUD / judge-bar drag, share-code apply and reset'; Ok = ($ihSrc -match 'if \(Meow\.Active\) return;\s*Save\(this, modEntry\);' -and $ihSrc -match 'if \(Meow\.Active\) return;\s*_pendingSave = true;' -and $ihSrc -match 'if \(Meow\.Active\) return;\s*try\s*\{\s*if \(Conf != null' -and $ihSrc -match 'if \(Meow\.Active \|\| Conf\.Locked \|\| _hudInputBlocked\)' -and $mainPartText -match 'if \(Meow\.Active \|\| !Conf\.JudgeBarEnabled' -and $mainPartText -match 'if \(Meow\.Active\) return;\s*_resetConfirm = false;' -and $mainPartText -match '(?s)private static bool TryApplyPresetCode\(string code, out string error\).*?if \(Meow\.Active\)\s*\{\s*return false;') },
    @{ Name = 'all InfoHud ModLogger output becomes meow, including exception text and UMM prefixes'; Ok = ($meowCode -match 'foreach \(string name in new\[\] \{ "Log", "Error", "Critical", "Warning", "NativeLog" \}\)' -and $meowCode -match '(?s)LoggerExceptionPrefix.*?EmitMeowException' -and $meowCode -match 'ReferenceEquals\(logger, _logger\)' -and $meowCode -match 'LogPrefix = "\[InfoHud\]"' -and $meowCode -match '(?s)StaticLoggerPrefix\(ref string str, ref string prefix\).*?prefix\.StartsWith\(LogPrefix, StringComparison\.Ordinal\).*?str = ConvertAll\(str\);\s*prefix = ConvertAll\(prefix\);' -and $ihSrc -match 'if \(Meow\.Active\) message = Meow\.ApplyLog\(message\);' -and $ihSrc -match 'if \(Meow\.Active\)\s*\{\s*_entry\.Logger\.Log\(Meow\.ApplyLog') },
    @{ Name = 'lyrics alignment window, result extras and custom result text also use meow and can restore'; Ok = ($lyricsCode -match 'GUI\.Label\(R\(local\), Meow\.Apply\(t, false\)' -and $mainPartText -match 'string applied = Meow\.Apply\(text\);' -and $mainPartText -match 'ctrl\.customTxtCongrats = applied;' -and $mainPartText -match 'string want = _endBase \+ "\\n" \+ Meow\.Apply\(body\);') },
    @{ Name = 'text measurement caches are invalidated when entering / leaving meow mode'; Ok = ($mainPartText -match '_styleFontSize = -1f;' -and $mainPartText -match 'Lyrics\.InvalidateTextMetricsForMeow\(\)' -and $mainPartText -match 'Live\.InvalidateHeights\(\)' -and $lyricsCode -match 'internal static void InvalidateTextMetricsForMeow\(\)' -and $liveSrc -match 'internal static void InvalidateHeights\(\)') },
    # concise settings labels and the incognito-mode name
    @{ Name = 'settings labels stay short: removed explanatory parentheses and death-save sentence; live toggle is named 隐身模式'; Ok = ($settingsUiCode -match '"Enable replay feature",\s*"回放功能总开关"' -and $settingsUiCode -notmatch '关闭后不录制' -and $settingsUiCode -notmatch 'master switch: when off' -and $hrSrc -match '"Auto save on death", "死亡自动保存"' -and $hrSrc -notmatch 'Death always saves' -and $hrSrc -notmatch '死亡一律保存' -and $hrSrc -match '"等待手环的心率广播：打开广播后会自动连上"' -and $hrSrc -notmatch '不用再扫描' -and $hrSrc -notmatch 'no re-scan needed' -and $tufSrc -match '"Compute PP even if not Strict / NoFail death", "非严判 / 不死死亡时也计算 PP"' -and $tufSrc -notmatch '显示数字而不是' -and $tufSrc -notmatch 'show number instead of x' -and $liveSrc -match '"Incognito mode",\s*"隐身模式"' -and $liveSrc -notmatch '真正隐身' -and $liveSrc -notmatch 'Incognito \(anonymous connection' -and $liveSrc -match '"Record danmaku into the \.hrplay file",\s*"把弹幕一并录进 \.hrplay"' -and $liveSrc -notmatch '跟着心率回放一起重放' -and $liveSrc -notmatch 'replays with the heart-rate replay') }
)
foreach ($g in $guards) {
    if ($g.Ok) { Write-Host "  OK   $($g.Name)" -ForegroundColor Green }
    else { Write-Host "  FAIL $($g.Name)" -ForegroundColor Red; $failed += 'SourceGuard' }
}

# 预设探针：真跑编译出来的 InfoHud.dll（需要先 build；没有就跳过）
$builtDll = Join-Path $PSScriptRoot '..\build\InfoHud.dll'
if (Test-Path -LiteralPath $builtDll) {
    Write-Host ""
    Write-Host "===== PresetProbe =====" -ForegroundColor Cyan
    $probeExe = Join-Path $out 'probe_preset.exe'
    & $csc /nologo /target:exe /langversion:latest /out:$probeExe `
      /r:"$refs\UnityEngine.dll" /r:"$refs\UnityEngine.CoreModule.dll" `
      /r:"$refs\UnityModManager\UnityModManager.dll" /r:"$refs\Assembly-CSharp.dll" `
      /r:"$refs\netstandard.dll" (Join-Path $tests 'probe_preset.cs')
    if ($LASTEXITCODE -ne 0) {
        Write-Host "  FAIL 预设探针编译失败" -ForegroundColor Red
        $failed += 'PresetProbe(compile)'
    } else {
        & $probeExe $builtDll "$refs"
        if ($LASTEXITCODE -ne 0) { $failed += 'PresetProbe' }
    }
} else {
    Write-Host ""
    Write-Host "  SKIP 预设探针（先 build\InfoHud.dll）" -ForegroundColor Yellow
}

# TUF 变体筛选探针：真实指纹下 HALL U13/U16 要能认出，The Limit 的其他谱师不能放进来
if (Test-Path -LiteralPath $builtDll) {
    Write-Host ""
    Write-Host "===== TufVariantProbe =====" -ForegroundColor Cyan
    $tufProbeExe = Join-Path $out 'probe_tuf_variants.exe'
    & $csc /nologo /target:exe /langversion:latest /out:$tufProbeExe `
      /r:"$refs\UnityEngine.dll" /r:"$refs\UnityEngine.CoreModule.dll" `
      /r:"$refs\UnityModManager\UnityModManager.dll" /r:"$refs\Assembly-CSharp.dll" `
      /r:"$refs\Newtonsoft.Json.dll" /r:"$refs\netstandard.dll" (Join-Path $tests 'probe_tuf_variants.cs')
    if ($LASTEXITCODE -ne 0) {
        Write-Host "  FAIL TUF 变体探针编译失败" -ForegroundColor Red
        $failed += 'TufVariantProbe(compile)'
    } else {
        & $tufProbeExe $builtDll "$refs"
        if ($LASTEXITCODE -ne 0) { $failed += 'TufVariantProbe' }
    }
}

# Meow text mode probe: pure conversion, the real trigger path, and Harmony target availability.
if (Test-Path -LiteralPath $builtDll) {
    Write-Host ""
    Write-Host "===== MeowProbe =====" -ForegroundColor Cyan
    $meowProbeExe = Join-Path $out 'probe_meow.exe'
    & $csc /nologo /target:exe /langversion:latest /out:$meowProbeExe (Join-Path $tests 'probe_meow.cs')
    if ($LASTEXITCODE -ne 0) {
        Write-Host "  FAIL meow probe compile failed" -ForegroundColor Red
        $failed += 'MeowProbe(compile)'
    } else {
        & $meowProbeExe $builtDll "$refs"
        if ($LASTEXITCODE -ne 0) { $failed += 'MeowProbe' }
    }
}

if ($failed.Count -eq 0) {
    Write-Host "全部测试通过" -ForegroundColor Green
    exit 0
} else {
    Write-Host ("失败的测试：" + ($failed -join ', ')) -ForegroundColor Red
    exit 1
}
