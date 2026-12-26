<#
    测试输出目录的完整性清单生成（V0.0.127；子模块 kaleidoscope V2.11.5+ 托管侧
    独立完整性校验必需）。

    为什么需要：托管侧 IntegrityGuard 在 Release 构建下"缺 integrity.dat 一律
    判未激活"（授权门禁拦 → 授权用例必红）；Debug 下有清单也校验。清单是按
    产物 SHA256 签的——构建会改 DLL 哈希，先签后建即失效，所以本脚本挂在测试
    工程 csproj 的 AfterBuild（构建完自动重签），也可手工调用。

    用法：
      powershell -ExecutionPolicy Bypass -File tools\gen_test_integrity.ps1 `
          -TargetDir tests\CureLine.Tests\bin\Debug\net8.0-windows -Version 0.0.127

    缺私钥/公钥时脚本自行跳过（其它机器无签名私钥也能编译；Release 测试会因
    托管侧判未激活而失败，属预期——Release 测试需在签发机跑）。
#>
[CmdletBinding()]
param(
    [string]$TargetDir = '',
    [string]$Configuration = 'Debug',
    [string]$Version = '1.0.0',
    [string]$Header = 'CURELINE-INTEGRITY-V1'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$pubFile = Join-Path $repoRoot 'tools\integrity-pubkey.txt'
$key = Join-Path $repoRoot 'tools\LicenseIssuer\tools/IntegrityKey'
$makeIntegrity = Join-Path $repoRoot 'extern\kaleidoscope\Tools\make-integrity.ps1'

# 目标目录：未显式给就按测试工程的输出布局推导（csproj 传 -TargetDir 时路径带尾
# 反斜杠，在 cmd 引号里会被吃掉引号 → 参数变空，故这里改用 -Configuration 推导）。
if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $TargetDir = Join-Path $repoRoot ("tests\CureLine.Tests\bin\" + $Configuration + "\net8.0-windows")
}
$TargetDir = $TargetDir.Trim().TrimEnd('\', '/')

if (-not (Test-Path $TargetDir)) {
    Write-Host "[integrity-test] 目标目录不存在，跳过：$TargetDir"
    exit 0
}
if (-not (Test-Path $pubFile)) {
    Write-Host "[integrity-test] 缺完整性公钥文件，跳过：$pubFile"
    exit 0
}
if (-not (Test-Path $key)) {
    Write-Host "[integrity-test] 缺完整性签名私钥，跳过（Debug 无清单即跳过校验）：$key"
    exit 0
}

$pub = ([IO.File]::ReadAllText($pubFile)).Trim()
# 清单必须覆盖原生授权核条目（托管侧：清单缺少授权组件条目即判失败）。
$files = 'KxSecurityNative.dll,CureLine.Core.dll,Kaleidoscope.dll'

# 【同源校验】子模块库里内嵌的完整性公钥必须与本文件一致——子模块是"引用编译产物"，
# 库产物停在旧注入值时（换了公钥但没重建子模块），清单用新公钥签、库用旧公钥验 →
# 托管侧验签必失败（表现=授权用例莫名红、程序被判未激活）。这里提前拦并说清补救。
$lib = Join-Path $TargetDir 'Kaleidoscope.dll'
if (Test-Path $lib) {
    $bytes = [IO.File]::ReadAllBytes($lib)
    $embedded = ''
    foreach ($off in 0, 1) {
        if ($bytes.Length -le $off) { continue }
        $len = [int]([Math]::Floor(($bytes.Length - $off) / 2)) * 2
        if ($len -lt 2) { continue }
        $text = [Text.Encoding]::Unicode.GetString($bytes, $off, $len)
        foreach ($m in [regex]::Matches($text, 'RUNTMSAAA[A-Za-z0-9+/=]{80,120}')) {
            $embedded = $m.Value
            break
        }
        if ($embedded -ne '') { break }
    }
    # 找不到 = 该库没注入过（或字符串被混淆加密）→ 不阻断，交由托管侧验签兜底。
    if ($embedded -ne '' -and $embedded -ne $pub) {
        $msg = "[integrity-test] 库内嵌完整性公钥与 tools\integrity-pubkey.txt 不一致——请用 tools\build.ps1 重建子模块（宿主是引用编译产物，不重建就不同源）"
        # Debug 严格失败（库是明文、公钥唯一，能确定是真不同源）；Release 只告警
        # （Obfuscar 混淆后字符串可能被加密/误匹配，误阻断会卡住发布链）。
        if ($Configuration -eq 'Debug') {
            Write-Host $msg
            exit 1
        }
        Write-Host ($msg + "（Release 仅告警）")
    }
}

& powershell -NoProfile -ExecutionPolicy Bypass -File $makeIntegrity -TargetDir $TargetDir -Files $files `
    -KeyFile $key -Header $Header -PubKeyB64 $pub -Version $Version
if ($LASTEXITCODE -ne 0) {
    Write-Host "[integrity-test] 清单生成失败（exit=$LASTEXITCODE）"
    exit 1
}
Write-Host "[integrity-test] 完整性清单已生成并复核：$TargetDir（VERSION $Version，header $Header）"
exit 0
