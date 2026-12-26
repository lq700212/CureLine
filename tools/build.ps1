<#
.SYNOPSIS
    CureLine 一站式构建 / 测试 / 发布打包脚本（V0.0.111 新增）。

.DESCRIPTION
    【为什么有这个脚本】
    宿主工程对子模块 extern/kaleidoscope 是「引用编译产物」而不是工程引用（net472 老式工程，
    SDK 风格无法直接投影构建）。此前 6 个 csproj（V0.0.121 起 LicenseIssuer 改源码链接
    LicenseCodec.Full.cs，引用方为 5 个）的 HintPath 硬编码 bin\Debug，导致：
      · dotnet build -c Release 也把 Debug 版 Kaleidoscope.dll 拷进输出；
      · 发布包里带着 LicenseGate 的 #if DEBUG「开发自动授权」兜底（KX_DEV_LICENSE），
        现场只要有 Debug DLL 就可能被当成已授权，属发布红线。
    修复方式 = HintPath 改成 bin\$(Configuration)，让配置跟着本工程走。但这样 Release 构建
    就**依赖子模块 bin\Release 存在且新鲜**，必须有个固定入口先把子模块按配置编出来——
    本脚本就是那个唯一入口，避免"忘了先编子模块 → 用了过期 DLL"这类静默事故。

    【它做什么（顺序固定，任何一步失败即中止）】
      1. 探测 VS MSBuild（子模块 net472 老式工程必须用 MSBuild，dotnet build 不支持）；
      2. 按 -Configuration 构建原生授权核 KxSecurityNative.dll（V0.0.123 起真源在子模块
         extern\kaleidoscope\native\KxSecurityNative，构建走子模块 Tools\build-native.ps1，
         vswhere 定位 VS C++ 工具链；普通构建为 plain 版）并构建子模块主库 Kaleidoscope
         （bin\<Debug|Release>\Kaleidoscope.dll）；Release 下子模块构建自带 Obfuscar 2.2.50
         自动混淆（V2.10.12 起，Kit 只混淆 Kaleidoscope.Security、保留 public API 名、加密字符串，
         工具缓存 Tools\obfuscar 已 gitignore）；
      3. 按 -Configuration 构建 Kaleidoscope.UI（net8.0-windows，dotnet build）；
      4. 按 -Configuration 构建主解决方案 CureLine.slnx；
      5. 默认跑全量测试（-SkipTests 可跳过；Release 打包不建议跳过）；
      6. Release 断言：所有产物里的 Kaleidoscope.dll 必须不含 KX_DEV_LICENSE（否则报错退出）、
         必须是库自动混淆版（KxSecurityNative.dll 明文消失且 LicenseGate/IsProductionAllowed 仍保留），
         且两程序输出目录必须带原生授权核 KxSecurityNative.dll（与子模块 plain 构建产物哈希一致）；
      7. -Pack 时用 ConfuserEx 混淆宿主托管程序集（CureStation.dll / CimGateway.dll /
         CureLine.Core.dll；配置见 tools\confuse_release.crproj：anti tamper + constants +
         ctrl flow + anti ildasm，rename 全局关闭以保 WPF 绑定/JSON/反射按名）；
         ConfuserEx 二进制不入库（tools\ConfuserEx 已 gitignore），缺失时自动按镜像下载；
      8. -Pack 时对混淆产物做启动冒烟（演示模式直达主窗，覆盖 WPF BAML + Core 装载），
         冒烟前对冒烟目录调用子模块 Tools\harden-release.ps1 完成发布加固：
         ReleaseGuard 版原生核（反调试 + 完整性自校验）+ 签名 integrity.dat（覆盖受保护文件
         哈希：三宿主/库 DLL + KxSecurityNative.dll），签名私钥 tools\LicenseIssuer\LicenseSignKey.dat
         不入包；冒烟失败即中止，不发未验证的包；
      9. -Pack 时组装发布包 out\CureLine_V<版本>_<日期>\{CureStation,CimGateway}
         （白名单拷贝：exe/dll/json + runtimes + config.sample.ini；pdb/运行态/机密一律不带），
         宿主 DLL 替换为混淆产物并逐字节比对断言，再对最终定稿的包目录调用
         子模块 Tools\harden-release.ps1（guard native + 签名 integrity.dat），
         断言包内 Kaleidoscope.dll 无 KX_DEV_LICENSE + 库混淆版指纹、
         包内 KxSecurityNative.dll 非 plain（为 ReleaseGuard 版）、integrity.dat 验签与
         全部条目哈希 PASS、清单覆盖四件受保护文件，并断言无 pdb / 私钥 / 授权状态。

    【V0.0.127：子模块升 V2.11.7 的加固适配（2026-12-26）】
      子模块 V2.11.5 起托管侧有**独立完整性校验**（IntegrityGuard）：Release 构建下
      缺 integrity.dat / 清单缺 VERSION 行 / 验签不过 → 直接判未激活（授权门禁拦）。
      V2.11.7 起完整性校验支持**按项目隔离**（清单 header + 验签公钥构建期注入）。
      本脚本据此做了四处适配（缺一即发布即挂）：
        ① 完整性密钥与激活码密钥分离：本项目专属完整性私钥
           tools\LicenseIssuer\tools/IntegrityKey（DPAPI，只在签发机），
           公钥 tools\integrity-pubkey.txt 入库（非秘密）。
        ② 子模块构建注入项目隔离值（msbuild /p:KxIntegrityInjected=true
           + /p:KxIntegrityHeader + /p:KxIntegrityPubKeyB64）——托管侧
           IntegrityGuard 读注入值（未注入才回落历史公钥）。
        ③ 原生授权核同步注入同一公钥与 header（build-native.ps1
           -IntegrityPubKeyB64 / -IntegrityHeader）——native 期望值 == 清单实际值
           （子模块 V2.11.7 踩坑记录：只验单侧会漏掉 header/公钥错配，
            现场表现=发布版恒判未激活）。
        ④ 清单写 VERSION 行（-Version）+ 程序集版本号注入（/p:Version）：
           托管侧与 native 侧都要求 VERSION 行存在，且入口 exe 在清单里时
           还要与 exe 文件版本一致（防旧清单配新文件）。
      测试目录同样要生成 integrity.dat（Release 下缺清单=授权用例必红），
      且必须在测试构建之后生成（构建会改 DLL 哈希）。

.PARAMETER Configuration
    Debug（默认，开发自测，子模块含开发授权兜底）或 Release（发布，兜底整段剔除）。

.PARAMETER SkipTests
    跳过 dotnet test。仅限"只想确认能编译"的临时场景。

.PARAMETER Pack
    组装发布包到 out\。隐含要求 -Configuration Release（Debug 包含开发授权兜底，禁止外发）。

.PARAMETER Version
    发布包版本号（如 V0.0.111）。留空则从 CHANGELOG.md 最新版本标题自动解析。

.PARAMETER NoAntiTamper
    混淆降级档：从运行配置剔除 anti tamper（保留 constants/ctrl flow/anti ildasm）。
    仅当混淆版启动冒烟因 anti tamper 与运行环境冲突而失败时使用；发版默认全开。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\build.ps1
    开发自测：Debug 构建 + 全量测试。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Configuration Release -Pack
    正式发版：子模块 Release + 主程序 Release + 测试 + 无兜底断言 + 混淆 + 冒烟 + 打包。
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [switch]$SkipTests,

    [switch]$Pack,

    [string]$Version = '',

    [switch]$NoAntiTamper
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

# ---------------------------------------------------------------- 输出辅助
function Write-Step([string]$text) {
    Write-Host ''
    Write-Host ("===== " + $text + " =====") -ForegroundColor Cyan
}

function Write-Ok([string]$text) {
    Write-Host ("[OK]   " + $text) -ForegroundColor Green
}

function Fail([string]$text) {
    Write-Host ("[FAIL] " + $text) -ForegroundColor Red
    exit 1
}

# ---------------------------------------------------------------- MSBuild 探测
function Find-MSBuild {
    # ① vswhere（VS 官方安装器索引，最可靠）
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $hit = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild `
            -find 'MSBuild\**\Bin\MSBuild.exe' 2>$null | Select-Object -First 1
        if ($hit -and (Test-Path $hit)) { return $hit }
    }
    # ② 本机已知安装路径（AGENTS.md 记录的 VS18 Enterprise 等，按盘符/版本回退）
    $globs = @(
        'D:\Program Files\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\MSBuild.exe',
        'C:\Program Files\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\MSBuild.exe',
        'C:\Program Files (x86)\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\MSBuild.exe'
    )
    foreach ($g in $globs) {
        $hit = Get-ChildItem $g -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($hit) { return $hit.FullName }
    }
    # ③ 最后兜底 PATH（Developer Command Prompt 环境）
    $cmd = Get-Command msbuild.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

# ---------------------------------------------------------------- 开发授权兜底探测
<#
    判据：.NET 程序集 #US 字符串堆是 UTF-16LE，LicenseGate 里 #if DEBUG 段的
    环境变量键名 "KX_DEV_LICENSE" 就是最直接的指纹（Release 编译时整段剔除 = 0 命中）。
    双奇偶偏移各解一次，避免 #US 堆起点奇偶造成的漏检。
    返回 $true = 干净（无兜底）；$false = 含兜底。
#>
function Test-CleanOfDevLicense([string]$path) {
    if (-not (Test-Path $path)) { Fail "断言目标不存在：$path" }
    $bytes = [IO.File]::ReadAllBytes($path)
    foreach ($off in 0, 1) {
        if ($bytes.Length -le $off) { continue }
        $t = [Text.Encoding]::Unicode.GetString($bytes, $off, $bytes.Length - $off)
        if ($t.Contains('KX_DEV_LICENSE')) { return $false }
    }
    return $true
}

# ---------------------------------------------------------------- 受保护文件集（全包覆盖）
<#
    V0.0.128 加固补强③：完整性清单原来只锁 4 个文件（两个程序 DLL + Core + Kaleidoscope +
    native），第三方 DLL（Newtonsoft.Json / HslCommunication / System.Data.SQLite / NModbus…）
    与 deps.json / runtimeconfig.json 不在清单内 → 攻击者替换这些文件即可注入代码或改
    依赖解析，绕过整套清单校验。本函数把清单扩到"包内会被加载/执行的全部文件"。

    【纳入范围】（按现场实际加载面）
      · 顶层全部 *.dll（含第三方）与 *.exe（apphost）
      · *.deps.json / *.runtimeconfig.json（.NET 依赖解析入口：改了就能换程序集来源）
      · runtimes\win-x64\native\*.dll（Windows 实际加载的原生库，如 SQLite.Interop.dll）
    【排除范围】（刻意不纳入，理由逐条）
      · runtimes 下非 win-x64 目录（linux/osx/unix/win-x86/win/lib）：本机不加载，
        纳入只会让清单膨胀且每次校验多读几十 MB
      · config\config.ini、log\、DataBase\、MainSetting\ 等运行时产物：内容随运行变化，
        纳入必然误报（每次校验都失败）
      · integrity.dat 自身（签名覆盖自身不可能）、*.pdb、config.sample.ini（不被加载）

    【为什么 native 侧不会因此变慢】native 的 CheckIntegrityFresh 每条清单都读文件算
    SHA256（~20MB/次，缓存 15~60 秒）；托管侧 VerifyFast 只校 native 自身哈希（高频路径
    不受影响），VerifyFull 走全量（Refresh 时调用，低频）。清单变大对性能的影响可接受。

    【副作用·必须知道】清单一旦覆盖 exe 与 deps.json，**启动入口 exe 也在签名范围内**：
    任何人替换/改名 exe 都会导致清单校验失败 → 软件判未激活。这是预期行为（发布包
    应当整体替换，不是单文件热更）。
#>
function Get-ProtectedFileList([string]$dir) {
    if (-not (Test-Path -LiteralPath $dir)) { Fail "受保护文件集：目录不存在 $dir" }
    $names = New-Object System.Collections.Generic.List[string]
    # 顶层：所有 dll / exe / deps.json / runtimeconfig.json
    foreach ($f in (Get-ChildItem -LiteralPath $dir -File | Sort-Object Name)) {
        if ($f.Extension -ieq '.dll' -or $f.Extension -ieq '.exe') {
            $names.Add($f.Name)
        } elseif ($f.Name -like '*.deps.json' -or $f.Name -like '*.runtimeconfig.json') {
            $names.Add($f.Name)
        }
    }
    # runtimes\win-x64\native\*.dll：Windows 实际加载的原生库（SQLite.Interop.dll 等）
    $nativeRt = Join-Path $dir 'runtimes\win-x64\native'
    if (Test-Path -LiteralPath $nativeRt) {
        foreach ($f in (Get-ChildItem -LiteralPath $nativeRt -File -Filter '*.dll' | Sort-Object Name)) {
            $names.Add('runtimes\win-x64\native\' + $f.Name)
        }
    }
    if ($names.Count -lt 4) { Fail ("受保护文件集异常：$dir 只找到 " + $names.Count + " 个文件（预期 ≥4）") }
    return $names
}

# ---------------------------------------------------------------- 库自动混淆探测
<#
    判据（V0.0.122 / 子模块 kaleidoscope V2.10.12 起，库 Release 构建自带 Obfuscar 混淆）：
      · 内部加载的 "KxSecurityNative.dll" 字符串被 HideStrings 加密 → ASCII + UTF-16LE 双偏移均消失；
      · 内部 P/Invoke 封装类型名 "KxNative" 被重命名 → ASCII + UTF-16LE 双偏移均消失；
      · 公开 API 名 "LicenseGate" / "IsProductionAllowed" 必须保留（KeepPublicApi=true，宿主按名引用）。
    返回 $true = 是库混淆版且公开 API 完好；Debug 明文产物预期返回 $false。
#>
function Test-ObfuscatedSecurity([string]$path) {
    if (-not (Test-Path $path)) { Fail "断言目标不存在：$path" }
    $bytes = [IO.File]::ReadAllBytes($path)
    $ascii = [Text.Encoding]::ASCII.GetString($bytes)
    if (-not $ascii.Contains('LicenseGate')) { return $false }
    if (-not $ascii.Contains('IsProductionAllowed')) { return $false }
    if ($ascii.Contains('KxSecurityNative.dll') -or $ascii.Contains('KxNative')) { return $false }
    foreach ($off in 0, 1) {
        if ($bytes.Length -le $off) { continue }
        $len = [int]([Math]::Floor(($bytes.Length - $off) / 2)) * 2
        if ($len -lt 2) { continue }
        $t = [Text.Encoding]::Unicode.GetString($bytes, $off, $len)
        if ($t.Contains('KxSecurityNative.dll') -or $t.Contains('KxNative')) { return $false }
    }
    return $true
}

# ---------------------------------------------------------------- 混淆（ConfuserEx）
<#
    为什么发版必须混淆：宿主 DLL 里是完整业务逻辑与授权接线（LicenseHost），不混淆等于
    源码裸奔。宿主侧用 ConfuserEx（anti tamper/constants/ctrl flow/anti ildasm，rename
    全局关闭——WPF 绑定、Newtonsoft.Json、测试反射全按名）；子模块 Kaleidoscope.dll 自身
    由库 Release 构建自动 Obfuscar 混淆（V2.10.12 起，只 Security、保留 public API 名），
    两者互补、不用在 ConfuserEx 配置里重复列 Kaleidoscope.dll。
    【模块口径】.NET 8 的 exe 是原生 apphost（不含 IL），真正混淆的是同名托管 DLL：
      CureStation.dll / CimGateway.dll / CureLine.Core.dll；apphost exe 原样保留。
    【probe】ConfuserEx 是 .NET Framework 程序，解析 net8 引用需要把 .NET 8 运行时
      程序集（Microsoft.NETCore.App 8.x + Microsoft.WindowsDesktop.App 8.x）铺进 stage。
#>
function Ensure-ConfuserEx([string]$confuserDir) {
    $cli = Join-Path $confuserDir 'Confuser.CLI.exe'
    if (Test-Path $cli) { return $cli }
    Write-Host '  未找到 ConfuserEx，自动下载 v1.6.0（镜像优先，直连兜底）...' -ForegroundColor Yellow
    New-Item -ItemType Directory -Force -Path $confuserDir | Out-Null
    $zip = Join-Path $confuserDir 'ConfuserEx.zip'
    $urls = @(
        'https://gh-proxy.com/https://github.com/mkaring/ConfuserEx/releases/download/v1.6.0/ConfuserEx.zip',
        'https://github.com/mkaring/ConfuserEx/releases/download/v1.6.0/ConfuserEx.zip'
    )
    $got = $false
    foreach ($u in $urls) {
        try {
            Invoke-WebRequest -Uri $u -OutFile $zip -UseBasicParsing -TimeoutSec 120
            if ((Test-Path $zip) -and (Get-Item $zip).Length -gt 100000) { $got = $true; break }
        } catch {
            Write-Host ("  下载失败：" + $u + " → " + $_.Exception.Message) -ForegroundColor Yellow
        }
    }
    if (-not $got) {
        Fail '无法下载 ConfuserEx：请手工下载 v1.6.0 的 ConfuserEx.zip 并解压到 tools\ConfuserEx\（见 AGENTS.md）'
    }
    Expand-Archive -Path $zip -DestinationPath $confuserDir -Force
    Remove-Item $zip -Force -ErrorAction SilentlyContinue
    if (-not (Test-Path $cli)) { Fail ('ConfuserEx 解压后仍未找到：' + $cli) }
    return $cli
}

function Get-Net8RuntimeDirs {
    $shared = Join-Path $env:ProgramFiles 'dotnet\shared'
    if (-not (Test-Path $shared)) { $shared = 'C:\Program Files\dotnet\shared' }
    $dirs = @()
    foreach ($name in 'Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App') {
        $base = Join-Path $shared $name
        $hit = Get-ChildItem $base -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '^8\.' } |
            Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
        if (-not $hit) { Fail ("未找到 .NET 8 运行时目录：" + $base + "\8.*（ConfuserEx 解析 net8 依赖需要，请安装 .NET 8 桌面运行时）") }
        $dirs += $hit.FullName
    }
    return $dirs
}

# UTF-16LE 字面量出现次数（双奇偶偏移各扫一遍，防 #US 堆起点奇偶漏检）
function Count-Utf16([string]$file, [string]$needle) {
    $bytes = [IO.File]::ReadAllBytes($file)
    $count = 0
    foreach ($off in 0, 1) {
        if ($bytes.Length -le $off) { continue }
        $text = [Text.Encoding]::Unicode.GetString($bytes, $off, $bytes.Length - $off)
        $idx = $text.IndexOf($needle)
        while ($idx -ge 0) { $count++; $idx = $text.IndexOf($needle, $idx + 1) }
    }
    return $count
}

function Invoke-Obfuscation {
    $confuserDir = Join-Path $repoRoot 'tools\ConfuserEx'
    $cli = Ensure-ConfuserEx $confuserDir
    $stage = Join-Path $confuserDir 'stage'
    $outDir = Join-Path $confuserDir 'out'
    Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $outDir -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $stage | Out-Null

    $stationOut = Join-Path $repoRoot ("src\CureStation\bin\$Configuration\net8.0-windows")
    $gatewayOut = Join-Path $repoRoot ("src\CimGateway\bin\$Configuration\net8.0-windows")
    if (-not (Test-Path $stationOut)) { Fail "输出目录不存在：$stationOut" }
    if (-not (Test-Path $gatewayOut)) { Fail "输出目录不存在：$gatewayOut" }

    # 依赖 + 三个待混淆模块（CureStation 输出已含 CureLine.Core.dll 与全部第三方依赖）
    Get-ChildItem $stationOut -File | Where-Object { $_.Extension -in '.dll', '.json' } | Copy-Item -Destination $stage -Force
    Copy-Item (Join-Path $gatewayOut 'CimGateway.dll') $stage -Force
    Copy-Item (Join-Path $gatewayOut 'CimGateway.runtimeconfig.json') $stage -Force
    # 两程序各自目录里的 CureLine.Core.dll 必须是同一份（同一次构建的共享库）
    $coreA = (Get-FileHash (Join-Path $stationOut 'CureLine.Core.dll')).Hash
    $coreB = (Get-FileHash (Join-Path $gatewayOut 'CureLine.Core.dll')).Hash
    if ($coreA -ne $coreB) { Fail 'CureStation 与 CimGateway 输出里的 CureLine.Core.dll 不一致——请先全量重建' }

    # .NET 8 运行时程序集铺进 stage 作 probe（ConfuserEx 是 net472 程序，GAC 里没有 net8 框架）
    foreach ($dir in (Get-Net8RuntimeDirs)) {
        Get-ChildItem $dir -File -Filter '*.dll' | Copy-Item -Destination $stage -Force
    }

    $crproj = Join-Path $repoRoot 'tools\confuse_release.crproj'
    $crprojRun = $crproj
    if ($NoAntiTamper) {
        $crprojRun = Join-Path $env:TEMP 'cureline_confuse_notamper.crproj'
        $xml = [IO.File]::ReadAllText($crproj)
        $xml = $xml.Replace('    <protection id="anti tamper" />' + "`r`n", '').Replace('    <protection id="anti tamper" />' + "`n", '')
        [IO.File]::WriteAllText($crprojRun, $xml, (New-Object Text.UTF8Encoding($false)))
        Write-Host '  -NoAntiTamper：已从运行配置剔除 anti tamper（降级档）' -ForegroundColor Yellow
    }

    Push-Location $repoRoot
    try {
        & $cli -n $crprojRun 2>&1 | Select-String -Pattern 'error|Finished|FAILED' | ForEach-Object { Write-Host ("  " + $_) }
        $code = $LASTEXITCODE
    } finally {
        Pop-Location
    }
    if ($code -ne 0) { Fail "ConfuserEx 执行失败（exit=$code）" }

    foreach ($f in 'CureStation.dll', 'CimGateway.dll', 'CureLine.Core.dll') {
        $p = Join-Path $outDir $f
        if (-not (Test-Path $p)) { Fail "ConfuserEx 混淆失败：缺少产物 $p" }
    }
    $sizes = @('CureStation.dll', 'CimGateway.dll', 'CureLine.Core.dll') | ForEach-Object {
        $o = (Get-Item (Join-Path $outDir $_)).Length
        $n = (Get-Item (Join-Path $stage $_)).Length
        "$_ $n→$o"
    }
    Write-Ok ('混淆产物：' + ($sizes -join '；'))

    # 明文验证（constants 加密生效性）：C# 字面量在混淆版二进制里应消失
    $checks = @(
        @('CureStation.dll', '软件授权'),
        @('CureStation.dll', '光栅报警'),
        @('CureLine.Core.dll', '固化时间'),
        @('CimGateway.dll', '软件授权')
    )
    $hit = 0; $total = 0
    foreach ($c in $checks) {
        $a = Count-Utf16 (Join-Path $stage $c[0]) $c[1]
        $b = Count-Utf16 (Join-Path $outDir $c[0]) $c[1]
        if ($a -gt 0) {
            $total++
            if ($b -eq 0) { $hit++ }
            else { Write-Host ("  [WARN] 明文未加密：「" + $c[1] + "」" + $c[0] + " 原版=" + $a + " 混淆版=" + $b) -ForegroundColor Yellow }
        }
    }
    if ($total -eq 0) { Write-Host '  [INFO] 明文字面量抽查清单已过期（原版均未命中），跳过验证' -ForegroundColor Yellow }
    else { Write-Ok ("明文验证：" + $hit + "/" + $total + " 个原版字面量在混淆版消失") }
}

function Invoke-ObfuscatedSmoke {
    $confuserDir = Join-Path $repoRoot 'tools\ConfuserEx'
    $outDir = Join-Path $confuserDir 'out'
    $smokeRoot = Join-Path $confuserDir 'smoke'
    Remove-Item $smokeRoot -Recurse -Force -ErrorAction SilentlyContinue
    $expect = @{ CureStation = '固化程控'; CimGateway = 'CIM' }
    foreach ($prog in 'CureStation', 'CimGateway') {
        $src = Join-Path $repoRoot ("src\$prog\bin\$Configuration\net8.0-windows")
        $dst = Join-Path $smokeRoot $prog
        New-Item -ItemType Directory -Force -Path $dst | Out-Null
        Get-ChildItem $src -File | Where-Object { $_.Extension -in '.exe', '.dll', '.json' } | Copy-Item -Destination $dst -Force
        $rt = Join-Path $src 'runtimes'
        if (Test-Path $rt) { Copy-Item $rt $dst -Recurse -Force }
        # 演示模式（Simulate=1）免激活直达主窗：以 config.sample.ini 为底改 Simulate=1
        # （键齐全不触发 ini 自愈；点表文件不存在时首启会弹一次"配置自愈"模态窗并
        #  已把缺省点表落盘——冒烟会自动二次启动，见下）
        New-Item -ItemType Directory -Force -Path (Join-Path $dst 'config') | Out-Null
        $iniText = [IO.File]::ReadAllText((Join-Path $repoRoot 'config.sample.ini'))
        $iniText = [regex]::Replace($iniText, '(?m)^Simulate=0\s*$', 'Simulate=1')
        [IO.File]::WriteAllText((Join-Path $dst 'config\config.ini'), $iniText, (New-Object Text.UTF8Encoding($false)))
        # 替换为混淆产物（apphost exe 原样保留）
        Copy-Item (Join-Path $outDir "$prog.dll") $dst -Force
        Copy-Item (Join-Path $outDir 'CureLine.Core.dll') $dst -Force

        # 发布加固（V0.0.123）：冒烟目录必须落成最终交付形态（ReleaseGuard native + 签名
        # integrity.dat）。此时受保护文件（三 DLL + native）已定稿，之后冒烟只读不改；
        # config.ini 在受保护清单之外且已在此之前写好。
        if (-not (Test-Path $integrityKey)) {
            Fail "找不到完整性签名私钥：$integrityKey（-Pack 加固生成 integrity.dat 必需；请确认 tools\LicenseIssuer\tools/IntegrityKey 在位）"
        }
        # 【V0.0.128 加固补强③】清单覆盖全包（顶层全部 dll/exe + deps/runtimeconfig json
        # + runtimes\win-x64\native\*.dll）——第三方 DLL 与依赖解析入口不再能被替换注入。
        $protectedFiles = (Get-ProtectedFileList $dst) -join ','
        # 【V0.0.127】完整性签名私钥与激活码私钥分离（V2.11.4 起子模块口径）；
        # header/公钥/VERSION 行按本项目口径传入——native 期望值与清单实际值同源。
        & powershell -NoProfile -ExecutionPolicy Bypass -File $hardenScript -TargetDir $dst -Files $protectedFiles `
            -KeyFile $integrityKey -Header $integrityHeader -PubKeyB64 $integrityPubKey `
            -IntegrityPubKeyB64 $integrityPubKey -RequireIntegrityVersion -Version $versionTriple -ForceNative
        if ($LASTEXITCODE -ne 0) { Fail "发布加固失败（$prog 冒烟目录，exit=$LASTEXITCODE）" }
        if (-not (Test-Path (Join-Path $dst 'integrity.dat'))) {
            Fail "发布加固未产出 integrity.dat：$dst"
        }
        if ((Get-FileHash (Join-Path $dst 'KxSecurityNative.dll')).Hash -eq $nativeHash) {
            Fail "冒烟目录 KxSecurityNative.dll 仍为 plain 版（ReleaseGuard 版未覆盖成功）：$dst"
        }
        Write-Ok ("发布加固完成（$prog）：ReleaseGuard native + 签名 integrity.dat（受保护 " +
                  (Get-ProtectedFileList $dst).Count + " 个文件）")

        $exe = Join-Path $dst "$prog.exe"
        Get-Process -Name $prog -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 300

        # 起一次进程并轮询主窗标题：命中期望标题 / 出现"配置自愈"弹窗即返回（后者由调用方二次启动）
        $waitMain = {
            param([string]$exePath, [string]$workDir, [string]$expectTitle, [int]$seconds)
            $p = Start-Process $exePath -PassThru -WorkingDirectory $workDir
            $ok = $false; $alive = $true; $title = ''
            $deadline = (Get-Date).AddSeconds($seconds)
            while ((Get-Date) -lt $deadline) {
                Start-Sleep -Milliseconds 600
                $a = Get-Process -Id $p.Id -ErrorAction SilentlyContinue
                if (-not $a) { $alive = $false; break }
                try { $a.Refresh(); $title = $a.MainWindowTitle } catch { }
                if ($title) {
                    if ($title.Contains($expectTitle)) { $ok = $true; break }
                    if ($title.Contains('配置自愈')) { break }
                }
            }
            if ($alive -and -not $ok) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
            return @{ Ok = $ok; Alive = $alive; Title = $title; ProcId = $p.Id }
        }

        $r = & $waitMain $exe $dst $expect[$prog] 30
        if (-not $r.Ok -and $r.Alive) {
            Write-Host ("  $prog 首次启动停在 [" + $r.Title + "]（首启点表自愈弹窗，点表已落盘），二次启动验证主窗...") -ForegroundColor Yellow
            Start-Sleep -Milliseconds 600
            $r = & $waitMain $exe $dst $expect[$prog] 30
        }
        if ($r.Ok) { Stop-Process -Id $r.ProcId -Force -ErrorAction SilentlyContinue }
        if (-not $r.Ok) {
            Fail ("混淆版冒烟失败：" + $prog + "（alive=" + $r.Alive + "，标题=[" + $r.Title + "]）——可试 -NoAntiTamper 降级档重跑")
        }
        Write-Ok ("$prog 冒烟通过（主窗：" + $r.Title + "）")
    }
}

# ---------------------------------------------------------------- 版本号与完整性密钥
# 【版本号真源 = CHANGELOG 最新版本标题（V0.0.127 起）】
#   exe 文件版本（/p:Version 注入程序集）、完整性清单 VERSION 行、发布包目录名
#   三处同源——V2.11.4+ 的清单带 VERSION 行并与入口 exe 版本比对，版本口径必须一致。
if (-not $Version) {
    $head = Get-Content (Join-Path $repoRoot 'CHANGELOG.md') -Encoding utf8 |
        Where-Object { $_ -match '^##\s*V[\d.]+' } | Select-Object -First 1
    if ($head -and $head -match '(V[\d.]+)') { $Version = $Matches[1] }
}
if (-not $Version) { Fail '无法确定版本号：请用 -Version 指定（如 -Version V0.0.127）' }
$versionTriple = (($Version.TrimStart('V', 'v').Split('.') + @('0', '0', '0'))[0..2]) -join '.'

# 【完整性校验按项目隔离（子模块 V2.11.7）】
#   header = 本项目标识；公钥 = 本项目专属完整性公钥（入库，非秘密）；
#   私钥 = 本项目专属完整性签名私钥（DPAPI，只在签发机，绝不入库/不入包）。
#   与激活码私钥分离：激活码私钥泄露不牵连完整性清单。
$integrityHeader = 'CURELINE-INTEGRITY-V1'
$integrityPubKeyFile = Join-Path $repoRoot 'tools\integrity-pubkey.txt'
$integrityKey = Join-Path $repoRoot 'tools\LicenseIssuer\tools/IntegrityKey'
if (-not (Test-Path $integrityPubKeyFile)) {
    Fail "缺少完整性公钥文件：$integrityPubKeyFile（子模块 V2.11.7 按项目隔离必需）"
}
$integrityPubKey = ([IO.File]::ReadAllText($integrityPubKeyFile)).Trim()
if ($integrityPubKey.Length -lt 64) {
    Fail "完整性公钥内容异常（长度 $($integrityPubKey.Length)）：$integrityPubKeyFile"
}
# 私钥：Release 测试与 -Pack 都要签清单（Release 下托管侧缺清单=判未激活）
$integrityKeyRequired = ($Configuration -eq 'Release') -or $Pack
if ($integrityKeyRequired -and -not (Test-Path $integrityKey)) {
    Fail "缺少完整性签名私钥：$integrityKey（Release 测试与 -Pack 签 integrity.dat 必需；DPAPI 保护，只在签发机可用）"
}

# ---------------------------------------------------------------- 0. 前置信息
Write-Host ''
Write-Host 'CureLine 构建脚本' -ForegroundColor White
Write-Host ("  仓库：" + $repoRoot)
Write-Host ("  配置：" + $Configuration)
# 【V0.0.127】版本号 + 完整性口径（同源三处：exe 文件版本 / 清单 VERSION 行 / 包目录名）
Write-Host ("  版本：" + $Version + "（" + $versionTriple + "）")
Write-Host ("  完整性：" + $integrityHeader + "（项目专属公钥 + 独立签名私钥）")
Write-Host ("  测试：" + $(if ($SkipTests) { '跳过（-SkipTests）' } else { '跑全量' }))
Write-Host ("  打包：" + $(if ($Pack) { '是' } else { '否' }))
if ($Pack) {
    Write-Host ("  混淆：" + $(if ($NoAntiTamper) { 'anti tamper 关闭（降级档）' } else { '全开（anti tamper/constants/ctrl flow/anti ildasm）' }))
} else {
    Write-Host '  混淆：随 -Pack 执行'
}

if ($Pack -and $Configuration -ne 'Release') {
    Fail '打包必须用 -Configuration Release：Debug 包含开发自动授权兜底，禁止外发'
}

# ---------------------------------------------------------------- 1. MSBuild
Write-Step '1/9 探测 MSBuild'
$msbuild = Find-MSBuild
if (-not $msbuild) {
    Fail '未找到 MSBuild.exe。请安装 Visual Studio（含 .NET 桌面开发工作负载），或在 Developer Command Prompt 里运行本脚本。'
}
Write-Ok $msbuild

# ---------------------------------------------------------------- 2. 原生授权核 + 子模块主库
Write-Step ("2/9 构建原生授权核 KxSecurityNative 与子模块 Kaleidoscope（" + $Configuration + "）")
$nativeScript = Join-Path $repoRoot 'extern\kaleidoscope\Tools\build-native.ps1'
# plain 版原生核不做完整性校验（完整性链在 ReleaseGuard 版里）——此处不注入完整性
# 公钥，避免与各 csproj 的 BuildNativeSecurity 参数不一致导致每次构建重编 native。
# 真正做完整性校验的 guard 版由 harden-release.ps1 构建时注入（-IntegrityPubKeyB64/
# -IntegrityHeader/-RequireIntegrityVersion）——native 期望值 == 清单实际值，
# 防 V2.11.7 记录的"只验单侧漏掉 header/公钥错配→发布版恒判未激活"。
& powershell -NoProfile -ExecutionPolicy Bypass -File $nativeScript -Configuration $Configuration -Force
if ($LASTEXITCODE -ne 0) { Fail "原生授权核构建失败（exit=$LASTEXITCODE）" }
$nativeDll = Join-Path $repoRoot ("extern\kaleidoscope\native\KxSecurityNative\bin\$Configuration\KxSecurityNative.dll")
if (-not (Test-Path $nativeDll)) { Fail "原生授权核产物缺失：$nativeDll" }
Write-Ok ("产出 " + $nativeDll)

# 发布加固（V0.0.123）：Release 发布链在最终定稿目录调用子模块通用入口 harden-release.ps1。
# 它按固定口径构建 ReleaseGuard 版 native（反调试 + integrity.dat 自校验）覆盖到目标目录、
# 扫描 native 敏感明文、断言 Kaleidoscope.dll 混淆指纹，并对受保护文件生成 + 签名
# integrity.dat 后复核；签名私钥只从 tools\LicenseIssuer 现取，绝不进任何输出目录。
$hardenScript = Join-Path $repoRoot 'extern\kaleidoscope\Tools\harden-release.ps1'
$makeIntegrityScript = Join-Path $repoRoot 'extern\kaleidoscope\Tools\make-integrity.ps1'
$licenseKey = Join-Path $repoRoot 'tools\LicenseIssuer\LicenseSignKey.dat'

$subProj = Join-Path $repoRoot 'extern\kaleidoscope\Kaleidoscope\Kaleidoscope.csproj'
# 【V0.0.127】按项目隔离注入（子模块 V2.11.7）：托管侧 IntegrityGuard 读注入的
# header + 公钥（不注入则回落历史公钥=所有宿主共用，隔离失效）。
& $msbuild $subProj "/p:Configuration=$Configuration" /p:Platform=AnyCPU /t:Build /nologo /v:m `
    /p:KxIntegrityInjected=true "/p:KxIntegrityHeader=$integrityHeader" "/p:KxIntegrityPubKeyB64=$integrityPubKey"
if ($LASTEXITCODE -ne 0) { Fail "子模块主库构建失败（exit=$LASTEXITCODE）" }
$subDll = Join-Path $repoRoot ("extern\kaleidoscope\Kaleidoscope\bin\$Configuration\Kaleidoscope.dll")
if (-not (Test-Path $subDll)) { Fail "子模块主库产物缺失：$subDll" }
Write-Ok ("产出 " + $subDll)

# ---------------------------------------------------------------- 3. 子模块 UI
Write-Step ("3/9 构建子模块 Kaleidoscope.UI（net8.0-windows，" + $Configuration + "）")
$uiProj = Join-Path $repoRoot 'extern\kaleidoscope\Kaleidoscope.UI\WPF\Kaleidoscope.UI.csproj'
dotnet build $uiProj -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { Fail "子模块 UI 库构建失败（exit=$LASTEXITCODE）" }
Write-Ok ('产出 ' + (Join-Path $repoRoot ("extern\kaleidoscope\Kaleidoscope.UI\WPF\bin\$Configuration\net8.0-windows\Kaleidoscope.UI.dll")))

# ---------------------------------------------------------------- 4. 主解决方案
Write-Step ("4/9 构建主解决方案 CureLine.slnx（" + $Configuration + "）")
# 【V0.0.127】注入版本号：exe 文件版本 = 完整性清单 VERSION 行 = CHANGELOG 版本
# （V2.11.4+ 清单带 VERSION 行并与入口 exe 版本比对，版本口径必须同源）。
dotnet build (Join-Path $repoRoot 'CureLine.slnx') -c $Configuration --nologo /p:Version=$versionTriple
if ($LASTEXITCODE -ne 0) { Fail "主解决方案构建失败（exit=$LASTEXITCODE）" }
Write-Ok '主解决方案构建通过'

# ---------------------------------------------------------------- 5. 测试
Write-Step ("5/9 全量测试（" + $Configuration + "）")
if ($SkipTests) {
    Write-Host '  [SKIP] 已指定 -SkipTests' -ForegroundColor Yellow
    if ($Pack) { Write-Host '  [WARN] 打包前跳过测试，请自行确认改动风险' -ForegroundColor Yellow }
} else {
    # 【V0.0.127】测试输出目录也要有 integrity.dat：子模块 V2.11.5 起托管侧独立
    #   完整性校验——Release 构建下缺清单一律判未激活（授权门禁拦，授权用例必红）；
    #   Debug 下有清单也校验（顺带把真实验签路径走一遍）。
    #   必须在构建之后生成（构建会改 DLL 哈希：先签后建=清单失效）。
    #   清单必须覆盖 native 条目（托管侧"清单缺少授权组件条目"即失败）。
    $testOut = Join-Path $repoRoot "tests\CureLine.Tests\bin\$Configuration\net8.0-windows"
    if (Test-Path $integrityKey) {
        $testProtected = 'KxSecurityNative.dll,CureLine.Core.dll,Kaleidoscope.dll'
        & powershell -NoProfile -ExecutionPolicy Bypass -File $makeIntegrityScript -TargetDir $testOut `
            -Files $testProtected -KeyFile $integrityKey -Header $integrityHeader `
            -PubKeyB64 $integrityPubKey -Version $versionTriple
        if ($LASTEXITCODE -ne 0) { Fail "测试目录 integrity.dat 生成失败（exit=$LASTEXITCODE）" }
        & powershell -NoProfile -ExecutionPolicy Bypass -File $makeIntegrityScript -Verify -TargetDir $testOut `
            -Header $integrityHeader -PubKeyB64 $integrityPubKey -Version $versionTriple
        if ($LASTEXITCODE -ne 0) { Fail "测试目录 integrity.dat 复核失败（exit=$LASTEXITCODE）" }
        Write-Ok ("测试目录完整性清单已生成并复核通过：" + $testOut)
    } else {
        # Debug + 无签名私钥：托管侧 Debug 无清单即跳过校验，测试仍可跑。
        Write-Host '  [INFO] 无完整性签名私钥，跳过测试目录清单生成（Debug 下托管侧无清单即跳过校验）' -ForegroundColor Yellow
        if ($Configuration -eq 'Release') {
            Fail 'Release 测试缺完整性签名私钥：托管侧 Release 下缺清单一律判未激活，测试无法通过'
        }
    }
    # --no-build：清单是按当前产物哈希签的，再 build 会改哈希导致清单失效。
    dotnet test (Join-Path $repoRoot 'tests\CureLine.Tests\CureLine.Tests.csproj') -c $Configuration --nologo --no-build
    if ($LASTEXITCODE -ne 0) { Fail "测试失败（exit=$LASTEXITCODE）" }
    Write-Ok '测试全绿'
}

# ---------------------------------------------------------------- 6. Release 无兜底断言
Write-Step '6/9 发布红线断言（无 KX_DEV_LICENSE + Release 为库自动混淆版）'
$probeTargets = @(
    $subDll,
    (Join-Path $repoRoot ("src\CureStation\bin\$Configuration\net8.0-windows\Kaleidoscope.dll")),
    (Join-Path $repoRoot ("src\CimGateway\bin\$Configuration\net8.0-windows\Kaleidoscope.dll"))
)
foreach ($t in $probeTargets) {
    if (-not (Test-Path $t)) { Fail "断言目标不存在：$t" }
    $clean = Test-CleanOfDevLicense $t
    $obf = Test-ObfuscatedSecurity $t
    if ($Configuration -eq 'Release') {
        if (-not $clean) { Fail "Release 产物含开发授权兜底（KX_DEV_LICENSE）：$t —— 检查 HintPath 是否被改回 bin\Debug" }
        if (-not $obf) { Fail "Release 的 Kaleidoscope.dll 不是库混淆版（KxSecurityNative.dll/KxNative 仍明文或公开名丢失）：$t —— 检查子模块 Release 构建是否执行了 Tools\obfuscate-release.ps1" }
        Write-Ok ("无兜底+已混淆  " + $t.Replace($repoRoot + '\', ''))
    } else {
        # Debug 明文 + 含兜底是预期（开发便利），仅提示不作为失败
        $tip = if ($clean) { '无兜底（异常：Debug 应含兜底，请核对子模块 Debug 产物）' } else { '含开发授权兜底（Debug 预期）' }
        $obfTip = if ($obf) { '已混淆（异常：Debug 应保持明文便于排障）' } else { '明文未混淆（Debug 预期）' }
        Write-Host ("  [INFO] " + $tip + " + " + $obfTip + "  " + $t.Replace($repoRoot + '\', ''))
    }
}

# 原生授权核存在性 + 一致性断言（V2.10.10 授权核下沉 native：缺 DLL 或旧 DLL = 授权按未激活锁死）
$nativeHash = (Get-FileHash $nativeDll).Hash
foreach ($prog in @('CureStation', 'CimGateway')) {
    $t = Join-Path $repoRoot ("src\$prog\bin\$Configuration\net8.0-windows\KxSecurityNative.dll")
    if (-not (Test-Path $t)) { Fail "程序输出目录缺少原生授权核：$t" }
    if ((Get-FileHash $t).Hash -ne $nativeHash) { Fail "程序输出里的 KxSecurityNative.dll 与 native 构建产物不一致：$t" }
    Write-Ok ("原生核  " + $t.Replace($repoRoot + '\', ''))
}

# ---------------------------------------------------------------- 7. 混淆 + 8. 冒烟（仅 -Pack）
if ($Pack) {
    Write-Step '7/9 混淆宿主托管程序集（ConfuserEx：anti tamper/constants/ctrl flow/anti ildasm）'
    Invoke-Obfuscation
    Write-Step '8/9 混淆版启动冒烟（演示模式直达主窗）'
    Invoke-ObfuscatedSmoke
} else {
    Write-Step '7/9 混淆'
    Write-Host '  [SKIP] 未指定 -Pack（发版必做：-Pack 时自动混淆）' -ForegroundColor Yellow
    Write-Step '8/9 混淆版启动冒烟'
    Write-Host '  [SKIP] 未指定 -Pack' -ForegroundColor Yellow
}

# ---------------------------------------------------------------- 9. 打包
if ($Pack) {
    Write-Step '9/9 组装发布包'

    # 版本号：已在脚本开头统一解析（V0.0.127）——exe 文件版本、清单 VERSION 行、
    # 包目录名三处同源，这里直接复用。

    $stamp = Get-Date -Format 'yyyyMMdd'
    $packRoot = Join-Path $repoRoot ("out\CureLine_" + $Version + "_" + $stamp)
    if (Test-Path $packRoot) { Remove-Item $packRoot -Recurse -Force }
    New-Item -ItemType Directory -Path $packRoot -Force | Out-Null

    foreach ($prog in @('CureStation', 'CimGateway')) {
        $src = Join-Path $repoRoot ("src\$prog\bin\$Configuration\net8.0-windows")
        if (-not (Test-Path $src)) { Fail "输出目录不存在：$src" }
        $dst = Join-Path $packRoot $prog
        New-Item -ItemType Directory -Path $dst -Force | Out-Null

        # 白名单顶层文件：exe/dll/json（deps+runtimeconfig）；pdb 与运行态文件天然不在白名单
        Get-ChildItem $src -File | Where-Object { $_.Extension -in '.exe', '.dll', '.json' } |
            Copy-Item -Destination $dst -Force
        # 原生依赖（SQLite.Interop / System.IO.Ports 各平台）原样带入
        $rt = Join-Path $src 'runtimes'
        if (Test-Path $rt) { Copy-Item $rt $dst -Recurse -Force }
        # 配置样例（现场首启自愈依赖它，缺了起不来）
        Copy-Item (Join-Path $repoRoot 'config.sample.ini') $dst -Force
        # 宿主托管程序集替换为混淆产物（apphost exe 原样；pdb 白名单天然不带）
        $obfOut = Join-Path $repoRoot 'tools\ConfuserEx\out'
        Copy-Item (Join-Path $obfOut "$prog.dll") $dst -Force
        Copy-Item (Join-Path $obfOut 'CureLine.Core.dll') $dst -Force
        # 混淆自检：包内宿主 DLL 必须与混淆产物逐字节一致（防误发未混淆版）
        foreach ($of in @("$prog.dll", 'CureLine.Core.dll')) {
            if ((Get-FileHash (Join-Path $dst $of)).Hash -ne (Get-FileHash (Join-Path $obfOut $of)).Hash) {
                Fail "包内 $of 与混淆产物不一致：$dst\$of"
            }
        }

        # 发布加固（V0.0.123）：包目录全部文件定稿（混淆 DLL 已替换）后，调用子模块通用入口
        # 完成 ReleaseGuard native 覆盖 + integrity.dat 生成签名与复核。
        # 【红线】integrity.dat 生成后受保护文件一个字节都不能再改；其后宿主侧断言只读。
        if (-not (Test-Path $integrityKey)) {
            Fail "找不到完整性签名私钥：$integrityKey（-Pack 加固生成 integrity.dat 必需；私钥不入包）"
        }
        # 【V0.0.128 加固补强③】清单覆盖全包（与冒烟目录同口径：Get-ProtectedFileList）。
        $protectedFiles = (Get-ProtectedFileList $dst) -join ','
        # 【V0.0.127】完整性签名私钥与激活码私钥分离 + 按项目隔离的 header/公钥。
        & powershell -NoProfile -ExecutionPolicy Bypass -File $hardenScript -TargetDir $dst -Files $protectedFiles `
            -KeyFile $integrityKey -Header $integrityHeader -PubKeyB64 $integrityPubKey `
            -IntegrityPubKeyB64 $integrityPubKey -RequireIntegrityVersion -Version $versionTriple -ForceNative
        if ($LASTEXITCODE -ne 0) { Fail "发布包加固失败（$prog，exit=$LASTEXITCODE）" }

        # 原生授权核必带（V0.0.123 起为 ReleaseGuard 加固版）：缺 DLL 现场授权按未激活锁死；
        # 哈希不得等于 plain 构建产物（防加固覆盖被跳过/退回 plain 版）。
        $packNative = Join-Path $dst 'KxSecurityNative.dll'
        if (-not (Test-Path $packNative)) {
            Fail ("发布包缺少原生授权核：" + $packNative)
        }
        if ((Get-FileHash $packNative).Hash -eq $nativeHash) {
            Fail ("发布包内 KxSecurityNative.dll 仍为 plain 版（ReleaseGuard 加固版未生效）：" + $dst)
        }

        # integrity.dat 存在性 + 独立复核（验签 + 全部条目哈希）+ 清单覆盖四件受保护文件
        $packIntegrity = Join-Path $dst 'integrity.dat'
        if (-not (Test-Path $packIntegrity)) { Fail ("发布包缺少完整性清单：" + $packIntegrity) }
        & powershell -NoProfile -ExecutionPolicy Bypass -File $makeIntegrityScript -Verify -TargetDir $dst `
            -Header $integrityHeader -PubKeyB64 $integrityPubKey -Version $versionTriple
        if ($LASTEXITCODE -ne 0) { Fail "发布包 integrity.dat 复核失败（$prog，exit=$LASTEXITCODE）" }
        $manifestText = [IO.File]::ReadAllText($packIntegrity, [Text.Encoding]::UTF8)
        # 【V0.0.127】清单首行必须是本项目 header（按项目隔离：别的项目的清单
        # 装到本包里必须验签失败）+ VERSION 行必须与版本号同源。
        if (-not $manifestText.StartsWith($integrityHeader)) {
            Fail ("发布包 integrity.dat 首行 header 不是本项目标识：" + $integrityHeader + "：" + $packIntegrity)
        }
        if (-not $manifestText.Contains("VERSION " + $versionTriple)) {
            Fail ("发布包 integrity.dat 缺 VERSION 行或版本不符（期望 " + $versionTriple + "）：" + $packIntegrity)
        }
        # 【V0.0.128 加固补强③】清单必须**逐个**覆盖包内每个应受保护文件——
        # 只断言"含某几个"等于留缺口：少锁一个第三方 DLL，攻击者就能换它注入代码。
        foreach ($pf in (Get-ProtectedFileList $dst)) {
            if (-not $manifestText.Contains("  " + $pf)) {
                Fail ("发布包 integrity.dat 受保护清单缺少 " + $pf + "：" + $packIntegrity)
            }
        }
        $expectedCount = (Get-ProtectedFileList $dst).Count
        $actualCount = ([regex]::Matches($manifestText, '(?m)^[0-9a-fA-F]{64}  ')).Count
        if ($actualCount -ne $expectedCount) {
            Fail ("发布包 integrity.dat 条目数与应受保护文件数不一致（清单 " + $actualCount +
                  " / 期望 " + $expectedCount + "）：" + $packIntegrity)
        }
        Write-Ok "发布加固与 integrity.dat 复核通过（$prog）"

        # 包内 Kaleidoscope.dll 必须是库自动混淆版（防子模块被换回旧 plain 产物）
        $packKs = Join-Path $dst 'Kaleidoscope.dll'
        if (-not (Test-Path $packKs)) { Fail ("发布包缺少 Kaleidoscope.dll：" + $dst) }
        if (-not (Test-ObfuscatedSecurity $packKs)) {
            Fail ("发布包内 Kaleidoscope.dll 不是库混淆版（KxSecurityNative.dll/KxNative 仍明文或公开名丢失）：" + $packKs)
        }

        # 包内二次断言：扫全部 DLL（不只 Kaleidoscope——宿主侧将来若误引 Debug-only
        # 成员，字符串同样会进产品 DLL，这里一并拦住）
        foreach ($dll in (Get-ChildItem $dst -Recurse -File -Filter *.dll)) {
            if (-not (Test-CleanOfDevLicense $dll.FullName)) {
                Fail ("发布包含开发授权兜底（KX_DEV_LICENSE）：" + $dll.FullName)
            }
        }
        $files = Get-ChildItem $dst -Recurse -File
        $bytes = ($files | Measure-Object Length -Sum).Sum
        Write-Ok ("$prog  " + $files.Count + " files, " + [Math]::Round($bytes / 1MB, 2) + " MB")
    }

    # 保密自检：包里绝不能出现这些名字（pdb 调试符号同样禁止入包）
    $forbidden = @('hsl.dat', 'LicenseSignKey.dat', 'LicenseState.ini', 'config.ini')
    $leaks = Get-ChildItem $packRoot -Recurse -File | Where-Object { $forbidden -contains $_.Name }
    if ($leaks) { Fail ("发布包含禁止文件：" + (($leaks | ForEach-Object { $_.FullName }) -join ', ')) }
    $pdbLeaks = Get-ChildItem $packRoot -Recurse -File -Filter '*.pdb'
    if ($pdbLeaks) { Fail ("发布包含调试符号 pdb：" + (($pdbLeaks | ForEach-Object { $_.FullName }) -join ', ')) }
    Write-Ok '保密自检通过（无 hsl.dat / 私钥 / 授权状态 / 运行态 config.ini / pdb）'

    Write-Host ''
    Write-Host ("发布包：" + $packRoot) -ForegroundColor Green
} else {
    Write-Step '9/9 打包'
    Write-Host '  [SKIP] 未指定 -Pack（正式发版请加 -Configuration Release -Pack）' -ForegroundColor Yellow
}

Write-Host ''
Write-Host '全部完成。' -ForegroundColor Green
exit 0
