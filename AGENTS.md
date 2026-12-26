# AGENTS.md — CureLine 项目指南

> 本文件是 AI 助手在操作本项目前的**强制前置阅读**。开工前先读本文件，明确角色、约定与红线。
> 优先级：本文档 > 项目已有代码风格 > 通用最佳实践。
>
> 来源：本项目是从 VB 老项目（`PLC_ReadData` 单机固化收料 + `PLC_ReadDataA`
> 八机通用网关）1:1 复刻的 WPF 融合版；本文件是从 HuaJiVision 项目 AGENTS.md
> 提炼的**通用部分**（编码/提交/注释/线程/日志/配置纪律）+ 本项目专有约定。

## 项目角色

你是本项目（.NET 8 WPF 上位机应用）的**资深维护工程师**，负责按用户需求改代码、
修 bug、沉淀约定。改动必须**可编译、可运行（测试全绿）、风格统一**，关键改动后
更新 `CHANGELOG.md`。

## 技术栈

- **.NET 8 WPF**（`net8.0-windows`，SDK 风格四工程：`Core` 共享类库 + `CureStation`
  程序①固化程控（IO 耦合器程控 + 单线过账）+ `CimGateway` 主程序（程序② CIM 整线
  过账，原名 PlcMesBridge，V0.0.21 改名定名）+ `Tests` xUnit，见 `CureLine.slnx`；
  两程序可分机部署，拆分设计见 `docs/重构设计_20261028.md`）
- 通讯子模块 **`extern/kaleidoscope`**（git submodule，net472，零改动直接引用，
  详见"子模块"节；当前锁 **V2.11.7**）；机台 Modbus 通讯用其 `libs/HslCommunication.dll`
  （12.6.0，公司已购，不从 NuGet 另引）；授权复用子模块 `HslAuthorization`（`hsl.dat`，
  见"机密红线"）；**软件授权核（V2.10.10 起）在原生 DLL `KxSecurityNative.dll`**
  （V2.11.0 起源码在子模块 `native/KxSecurityNative/`，由子模块 `Tools/build-native.ps1`
  构建，必须与 exe 同目录）；**V2.10.12 起子模块 Release 构建自动混淆 `Kaleidoscope.dll`**
  （Obfuscar，宿主免配）；**V2.11.0 起发布加固链（ReleaseGuard native + 签名
  `integrity.dat` + 混淆指纹断言）沉淀在子模块 `Tools/harden-release.ps1` 等工具里**，
  宿主 `-Pack` 直接调用
- SQLite 用 NuGet **官方 `System.Data.SQLite.Core` 1.0.119**（注意：NuGet 上另有
  非官方 `System.Data.SQLite` 2.x 包，禁止引用）；JSON 用 `Newtonsoft.Json` 13.x
- INI 走 kernel32 P/Invoke（`Infrastructure/IniFile`，读不到回填缺省的自愈语义）

## 仓库与提交

- 远程 `origin = https://github.com/lq700212/CureLine.git`（原 PLC_ReadData，V0.0.24 随项目更名，GitHub 旧名自动重定向），主分支 `main`。
- 入库：源码（`src/`、`tests/`）、`config.sample.ini`、文档（README/CHANGELOG/AGENTS）。
  不入库：`bin/`、`obj/`、运行时落盘（`config/*.ini|*.json`、`DataBase/*.db3`、
  `log|logs|Logs/`、`*.log`）、机密（`hsl.dat`、`*.kcfg`），见 `.gitignore`。
- **不主动 commit/push**，除非用户明确要求；提交前先 `git status` + `git diff`
  确认只包含预期改动。

## 子模块 extern/kaleidoscope（必读）

- 接入方式：`git submodule add https://github.com/lq700212/kaleidoscope.git
  extern/kaleidoscope`，主仓库只记 commit 指针，子模块保持独立版本线。
- **一次 push 双更新**：已配 `push.recurseSubmodules=on-demand`，一条 `git push`
  自动先推子模块再推主仓库。新克隆后跑 `git submodule update --init`。
- **现场修 bug 回流流程**：进 `extern/kaleidoscope` 先 `git checkout main`
  （否则 detached HEAD 提交悬空）→ 改 → commit → push（子模块仓库）→
  回主仓库 `git add extern/kaleidoscope`（更新指针）→ commit → push。
  改完子模块源码必须先用 VS MSBuild 编译通过（`Kaleidoscope.csproj` net472），
  再跑本项目全量测试。
- **引用策略（V0.0.111 起按配置跟随，勿改回硬编码）**：net8 主工程直接
  `Reference` 其 `bin\$(Configuration)\Kaleidoscope.dll` + `libs/` 三个 DLL，
  `NU1701` 已压制（`SubmoduleSmokeTests` 4 例锁定：加载/构造/授权降级/配置模型）。
  **为什么必须跟随配置**：子模块 `LicenseGate` 的「开发自动授权兜底」整段在
  `#if DEBUG` 内——Debug 构建引用 Debug 产物（开发便利），Release 构建引用
  Release 产物（兜底被编译器整段剔除，发布包绝无 `KX_DEV_LICENSE`）。此前
  HintPath 硬编码 `bin\Debug`，导致 Release 构建把 Debug DLL 拷进发布包
  （V0.0.110 发布包实测 `KX_DEV_LICENSE=2`），属发布红线。落点共 **5 个 csproj**：
  `CureLine.Core`/`CureStation`/`CimGateway`/`CureLine.Tests`/`DocShot`
  （Kaleidoscope.UI 同款 `Kaleidoscope.UI\WPF\bin\$(Configuration)\net8.0-windows\`，
  V1.6.0 起 WPF 控件工程按平台收进 `Kaleidoscope.UI\WPF\` 子目录）。
  `tools/LicenseIssuer` 自 V0.0.121 起**不再引用 `Kaleidoscope.dll`**，改为源码链接
  `Kaleidoscope/Security/LicenseCodec.Full.cs`（纯托管编解码签发，不需要 native）。
- **库 Release 自动混淆（V2.10.12 起，库内自带，宿主免配）**：子模块自己的 Release 构建
  在 `Build` 后自动跑 `Tools\obfuscate-release.ps1`（Obfuscar 2.2.50，模板
  `Tools\obfuscate.xml`，工具缓存 `Tools\obfuscar\` 已 gitignore，缺工具自动从 nuget.org
  下载；需要本机 .NET Framework 4.7.2 引用程序集目录），产出混淆版
  `bin\Release\Kaleidoscope.dll`（`obj\Release\Kaleidoscope.dll` 是未混淆 plain 输入）；
  `CopyBuildOutputToOutputDirectory=false` + `RegisterReleaseObfuscatedOutput` +
  `ObfuscateRelease` 三个 MSBuild 挂点在 `Kaleidoscope.csproj` 末尾（增量按 stamp
  `obj\Release\obfuscate-release.stamp` 跳过不刷时间戳，Clean/Rebuild 正常清理重建）。
  **边界**：只混淆 `Kaleidoscope.Security` 命名空间，其余 10 个命名空间全部
  `SkipNamespace`；`KeepPublicApi=true` 保留 public API 名（宿主按名引用不断），
  `HidePrivateApi/HideStrings=true` 重命名内部类型成员（`KxNative` 等）并加密字符串
  （`KxSecurityNative.dll`/注册表根/错误提示）。Debug 构建不混淆（可读 IL/pdb + 开发
  授权兜底）。宿主若还要藏 public 名仍可在自己发布链二次全量混淆（可叠加，已实测）。
- **原生授权核 `KxSecurityNative.dll`（V2.10.10 起，致命依赖；V2.11.0 起真源与加固工具入子模块）**：
  - 子模块 V2.10.10 起 `LicenseGate` 退为 P/Invoke 薄封装（`KxNative.cs`），验签/指纹/
    五态状态机/防回拨水位全在 x64 原生 `KxSecurityNative.dll`（`/MT`，`.def` 序号
    NONAME 导出；`KxNative` 从进程 BaseDirectory 加载）。**缺 DLL = 加载失败按未激活
    锁定**，绝不异常放行；发布包/部署目录必须与 exe 同目录带它。
  - 源码在子模块 `extern/kaleidoscope/native/KxSecurityNative/`（`KxSecurityNative.def` /
    `include/kx_license_api.h` / `src/kx_security.cpp`）；由子模块
    `Tools/build-native.ps1 -Configuration Debug|Release` 构建（vswhere 定位 VS C++ 工具链，
    plain 产物 `bin/{Debug|Release}/KxSecurityNative.dll`，源哈希 stamp 增量，`-Force` 强制重编）。
    V2.11.0 起 native 敏感常量全部编译期 XOR 滚动密钥去明文（无 `KxSecurityNative.dll`/
    `KxNative`/注册表根等明文串），并合并 Aging 产品（`0x4154`）。`-ReleaseGuard` 定义
    `KX_RELEASE_GUARD`（反调试 + 签名 `integrity.dat` 清单校验，产物分离到
    `bin/{Debug|Release}-guard`）；**CureLine 发布链使用 guard 版**（`tools/build.ps1`
    冒烟与打包均调子模块 `Tools/harden-release.ps1`；普通 `dotnet build` 仍用 plain 版，
    无需 `integrity.dat`，测试在 plain 下跑）。
  - 引用授权核的 5 个 csproj（Core / CureStation / CimGateway / Tests / DocShot）用
    `<Content>` 按 `$(Configuration)` 把子模块 plain native DLL 拷进输出目录，并带
    `BuildNativeSecurity` 目标（`BeforeTargets="Build"` 自动调子模块 `Tools/build-native.ps1`）；
    `tools/build.ps1` 另断言两程序输出目录 / 发布包内 native DLL 存在且与本次构建产物一致。
  - 库通用加固工具（V2.11.0；V2.11.2 起通用化）：`Tools/build-native.ps1` / `Tools/make-integrity.ps1`
    （生成/`-Verify` 校验 `integrity.dat` 清单 + ECDSA P-256 签名）/ `Tools/IntegritySigner/` /
    `Tools/harden-release.ps1`（必填 `-TargetDir`/`-Files`/`-KeyFile`，自动补
    `KxSecurityNative.dll` 进清单，一步完成 guard native 覆写 + 明文扫描 + 混淆指纹断言 +
    生成并校验 `integrity.dat`；`-Files` 为逗号/分号分隔的受保护文件名）。
    V2.11.1 新增 `Tools/obfuscate-host.ps1`（用 Obfuscar 的宿主统一混淆入口，CureLine
    走 ConfuserEx 不接入）；`harden-release.ps1` 加 `-SkipNative`（宿主自行构建/签名 native 后复用）
    与 `-AllowRenamedPublicApi`（全量改名宿主跳过 `LicenseGate` 正向断言）；`build-native.ps1`
    stamp 改「源指纹 + 产物 SHA256」两行（修 Debug/Release 共用 `-OutDir` 增量误跳过）；
    `Tools/obfuscate.xml` 加 `UseUnicodeNames=true`（公开 API 名仍 ASCII 保留）。
    **V2.11.5~V2.11.7（V0.0.127 宿主适配）**：① 托管侧新增独立完整性校验
    `IntegrityGuard`——**Release 构建下缺 `integrity.dat`／清单缺 `VERSION` 行／验签不过
    一律判未激活**（软件激活不了）；② 完整性签名密钥与激活码私钥**分离**
    （`IntegritySigner keygen` 生成 DPAPI 保护的专属密钥对，公钥入库、私钥不入库）；
    ③ **完整性校验按项目隔离**（V2.11.7）：清单 header 与验签公钥支持构建期注入
    （库 csproj 读 `$(KxIntegrityInjected)`/`$(KxIntegrityHeader)`/`$(KxIntegrityPubKeyB64)`
    生成 `KxIntegrityConfig.cs`；不注入则回落历史公钥，其它宿主零影响）。
    **CureLine 口径**：header=`CURELINE-INTEGRITY-V1`、公钥=`tools/integrity-pubkey.txt`
    （入库，非秘密）、完整性签名私钥=`tools/LicenseIssuer/tools/IntegrityKey`
    （DPAPI，只在签发机，绝不入库/不入包）、与激活码私钥 `LicenseSignKey.dat` 分离；
    `tools/build.ps1` 四处同源（子模块构建注入 → guard native 构建注入 → 清单写
    `VERSION` 行 → 复核），测试工程 csproj 的 `AfterBuild` 自动重签测试目录清单
    （`tools/gen_test_integrity.ps1`）。⚠️ 换钥后现场必须**整包替换**（新程序验旧包清单失败）。
    **V2.11.8（V0.0.128 宿主适配）**：① **放行票据（主判定令牌化，双向核销）**——
    native 新增导出 31/32（`KxLicIssueGrant`/`KxLicVerifyGrant`，**独立密钥域 +
    独立账本**，与 feature 令牌互不冒充）；`LicenseGate.IsProductionAllowed()` 改为
    "签发→回传 native 核销"两步都成功才 true —— **伪造 bool 返回值失去意义**
    （拿不到 native 签发的票据），伪造票据也不可能（密钥只在 native 内存）。
    新增公开 API `LicenseGate.TryIssueGrant`/`VerifyGrant` 供宿主与回归探针驱动。
    ⚠️ **旧 native 无序号 31/32 → 判不放行（从严）**：发布包必须换含 V2.11.8 的 native。
    ② **反调试补强**：硬件断点检测补查 **Dr7 使能位**（补"下了断点但当前不在断点上"
    的漏判形态）+ **线程隐身**（`NtSetInformationThread(ThreadHideFromDebugger)`，
    仅 ReleaseGuard 发布态启用，Debug 留给开发调试）。
    ③ **完整性清单覆盖全包**（宿主侧 `tools/build.ps1` 新增 `Get-ProtectedFileList`）：
    清单从 4 个文件扩到 **21 个** = 顶层全部 dll/exe + deps/runtimeconfig json +
    `runtimes\win-x64\native\*.dll`（含 SQLite.Interop.dll）；第三方 DLL 与依赖解析入口
    不再能被替换注入。**刻意排除**非 win-x64 的 runtimes（本机不加载）与
    `config\config.ini` 等运行时产物（内容随运行变化，纳入必然误报）。
    ⚠️ **现场影响**：清单现也覆盖**入口 exe 与 deps/runtimeconfig json**——替换/改名 exe
    或改依赖 json 都会判未激活；发布包应**整体替换**而非单文件热更。
  **发布唯一入口**=`tools/build.ps1 -Configuration Release -Pack`（见构建段）。
  若将来引用失效，备选才是按 kaleidoscope AGENTS 迁移方案给它加
  `net8.0-windows` 多目标——那是跨仓库大动作，需用户明确批准。

## 阶段待办（两程序拆分路线，详见 docs/重构设计_20261028.md）

- **P1 基建与骨架（已完成）**：子模块升 V1.8.2 + VM 基建下沉 Core + IO 点表
  家族（`IoPointTable`/`IoPointTableStore`/`IoBus`/连通测试）+ `CureStation`
  程序①骨架（30 仓位主窗 + 点表配置窗 + 自愈 + Mock）+ 测试 156 全绿。
- **P2 程序②改造（进行中，P2.1 已完成）**：P2.1=删三菱整链（`MelsecPlcClient`/
  `SingleMachineCoordinator`/单机视图与"运行模式"菜单/配置窗单机页——
  用户拍板"物理搬运即可"，git 历史可找回）+ 真机底座统一 Modbus TCP
  （`ModbusStationClient`，地址/打包/分帧集中一处）+ 配置模型收敛
  （删 `RunMode`/`[SinglePLC]`/`PLCAscii`）。**P2.2 待做**：6 接口迁移与
  整线联调（待 D/R 终版地址 + CIM W68 终版）。**网关参数已全配置化
  （V0.0.22 补齐最后两处）**：URL/触发字/6 组地址束/DataLength/字节序/
  分段偏移/扫描周期全部 ini 键 + 配置窗可编辑、保存即热生效——W68 终版
  到位后改配置即可，代码零改动（`MesConfig.DataSegmentOffsets`/
  `AppConfig.ScanIntervalMs`）。
- **P3 固化程控（进行中，P3.1 完成 + P3.2 完成）**：**P3.1=仓位状态机 +
  工艺策略**（`Core/Curing/` 三件套；断电续算 V0.0.129 起恒生效、恢复真源在
  SQLite `slot_live_state`（见下"库位在架实时态"）；工艺
  策略窗 + 主窗接线）。**P3.2 前半=权限 + 登录 + 工单信息页（已完成，
  V0.0.49 重做三级角色）**：
  `Security/OperatorStore`（operators 表三级 `OperatorRole` operator/admin/
  dev + actor 兜底 + 防锁死）+ 登录窗（V0.0.93 加回"修改密码"面板——
  本人验旧密改自己密码，见权限门禁语义⑦）+
  工单窗（R/L 双工位，编辑区按角色三档禁用）+ 用户管理窗 +
  主窗 Gate 统一门禁（工单·日志=登录即可/策略·IO·过账·演示·用户管理=
  管理员+/点表=开发者，未登录与 operator 登录后设置整钮禁用）。
  **P3.2 后半=单线过账（已完成 2026-10-28，
  全配置化）**：`CuringMesOptions`（[CuringMes] 节）+ `CuringMesPoster`
  （托盘到位=进站 API0030 I / 托盘离开=固化时间 API0027+出站 API0030 O /
  工单窗 API0032 物料上传；出站被接受→已生产+1）+ 状态机三事件挂点 +
  过账配置窗（管理员+，保存即热更新）+ 顶栏过账状态。**待现场校准（W68 终版
  到位后配置窗改 URL/口径即可，代码零改动）**：三接口 URL、时间单位、
  进站时机、静态参数实值。**V0.0.20 双固化架（已完成）**：主窗分组布局
  （全局架号每 10 站一组、上下堆叠带标题条，单架视觉不变）+ 库位编码架内
  换算（`EncodeInRack`）+ 模板起始架号 + 跨设备语义查重 + 点表设备高级参数
  全 UI 化 + `[CuringMes] RackSides` 工位映射（`MacNo_L/MacLocNo_L` 分套）+
  `[setting] StringByteOrder` 字节序配置化 + 登录窗重做/权限窗语义色。
  **V0.0.41 多耦合器现场适配 + 全设备连接热更（已完成）**：现场布局落定
  （10 列 × 3 层、每列 1 台町洋 GFNB-1A3A，IP 现值 .20~.29 预置）+
  批量一键生成/自愈改现场口径 + 测试连接补 UI（死命令修复）+ 校验补
  重复 IP/重名闸 + 轮询按块分组读（180→20 帧/周期）+ 通道归属可见 +
  程序②机台连接保存即热重建（RestartApp 链删除）。
  **P3.3 扫码绑定库位/产品（已完成 2026-11-07，V0.0.76；V0.0.77 补配置窗；
  V0.0.78 通讯换 TCP；V0.0.79 缺省值/配置窗直预置现场 TCP——手工抄错 IP
  （曾把 DTU 死配置里的旧上位机地址当枪侧 IP，连接恒超时）这一类坑封口）**：
  现场先扫库位码（A01~J12）再逐个扫产品二维码、扫完再扫一次库位码结束上料
  （`SlotBindingSession` 三段式会话 + `SlotBindingStore` 落盘
  **SQLite `slot_live_state`**（V0.0.129 起绑定真源入库，随库位在架实时态一并落库/恢复）；
  V0.0.98 起一库位多产品 + 追溯库入 SQLite）；托盘离开清绑定、
  下次入库重扫；未绑定只在统计条/卡片红字报警**不拦截固化流程**；扫码枪=
  **SH-5000-GHD（自动连续读码），现役接入 = 枪串口接 Eport E10 型 DTU
  （串口转以太网，TCP-SERVER 8899 落 NVRAM），上位机复用 kaleidoscope
  `ScannerTcpService` 作 TCP 客户端连入收码**——替代路径=串口（网口转 USB
  转接线→虚拟 COM，复用 `ScannerService` WMI 找口/心跳断连重连）；
  `[Scanner]` 节 `Mode` 双模式全参数配置；**V0.0.77 起配置界面化**：
  主窗「设置→扫码枪配置」（`ScannerConfigWindow`，**仅 dev 登录后可见**），
  **保存即热重建连接**（换方式/换参数都今存今效）不重启程序。

## 铁律（违反即返工）

1. **文件编码 UTF-8**。写文件用 write 工具；终端 GBK 显示是假象，
   判定中文内容只用严格 UTF-8 解码读，禁止肉眼判码。
2. **UI 线程禁做网络 IO**：机台通讯/DB/HTTP 全在后台线程（多机 `StationGateway`
   自带线程、程序①总线后台轮询）；TCP 连接必须带超时；事件在工作线程触发，
   UI 订阅方必须 `Dispatcher.Invoke` 回 UI 线程。
3. **读写失败即断连标记 + 节流重连**：真机底座 `ModbusStationClient` 包装
   子模块 `ModbusTcpMasterClient`（断连标记/关坏 socket/5s 节流全在其内部）；
   IO 总线 `ModbusPointTableBus` 同款（未连 5s 节流重连）。勿引入
   "按轮询周期估时"逻辑。
4. **日志只记边沿**：连上/断开/触发/成功/NG 记，连续失败中间静默，防刷屏。
5. **SQL 一律参数化**：禁止字符串拼接 SQL（老项目残留的拼接只允许在
   `CureRecordStore` 内的固定语句，新增查询必须 `@参数`）。
6. **改动后必须构建 + 测试全绿**：`dotnet build` 0 警告 0 错误，
   `dotnet test` 720/720（V0.0.117 全量；V0.0.34~96 各轮增量明细见各版本
   CHANGELOG——基线此后只增不减，V0.0.62 授权真源收口 kaleidoscope：删
   宿主授权注入类语义用例 −21，重写编解码/era/门禁接线 +13，补真私钥
   激活链 +3，净减 5；V0.0.63 光栅报警链 +8，V0.0.64 总线时序契约+光栅
   兜底复位 +3，V0.0.69 人工复位 +13，V0.0.71 复位缺省解析/回显 +7，
   V0.0.72 光栅极性 +14，V0.0.73~75 日志窗/策略窗 UI +4，V0.0.76 扫码
   绑定 +19，V0.0.77 扫码枪配置窗 +9，V0.0.88 幽灵模态护栏 7 例，
   V0.0.90 光栅报警总开关 +11，V0.0.92 判据放宽补 1 例；V0.0.97 光栅
   四项收编为策略字段：删全局键解析/回显 21 例、补策略序列化/整组回显
   3 例；V0.0.98 扫码三段式+报警现场确认+追溯库净增 24（删 12 例 SN 显示相关、
   新增 36 例），全量基线按实测 620 记；V0.0.99 放回续接+防呆+常闭缺省
   净增 15（删超时用例 1、改写报警确认 3、新增会话/追溯/状态机 13），
   全量基线按实测 635 记；V0.0.116 追溯报表时间筛选换 kaleidoscope
   `KxDateTimePicker` + SN 模糊/通配符转义/汇总筛选四路同源，连同子模块升
   V2.10.9 带来的契约用例，全量基线按实测 680 记；V0.0.117 追溯库固化时长
   改秒口径（`cured_seconds` 列 + 老库回填 + 报表 `CuredText` + `GetCuredSeconds`）
   +7，全量基线按实测 687 记；V0.0.119 缺省策略「自定义」改 24 小时
   （1440 分钟）+1，全量基线按实测 688 记；V0.0.121 子模块升 V2.10.10 授权核
   下沉原生 DLL（LicenseTests 适配新 API/演示宿主化，用例数不变），全量基线仍按
   实测 688 记；V0.0.122 子模块升 V2.10.12 库 Release 自动混淆（宿主构建链加
   混淆指纹断言，用例数不变），全量基线仍按实测 688 记；V0.0.123 子模块升 V2.11.0
   加固链沉淀 + 业务点 CheckFeature（LicenseTests 增演示短路与业务点拦截 2 例、
   现有未激活/已激活用例补 feature 断言，净增 2 至 690），全量基线按实测 690 记；
   V0.0.124 子模块升 V2.11.2 加固工具链通用化（宿主无代码改动，用例数不变），
   全量基线仍按实测 690 记；V0.0.125 原库位禁回适用范围（消死锁）+ 库位绑定管理
   （解绑两类 + 待放回解除）新增 18 例，全量基线按实测 708 记；V0.0.126 自绘确认框
   VM（ConfirmDialogTests 4 例）+ 追溯库惰性建表 1 例，净增 5 至 713，全量基线按实测 713 记；
   V0.0.127 子模块升 V2.11.7 混淆加固适配 + 光栅报警延时（Core 状态机 5 例 +
   策略窗 VM 2 例），净增 7 至 720，全量基线按实测 720 记；V0.0.128 授权加固
   三项补强（LicenseTests 增票据链 3 例），全量基线按实测 723 记；V0.0.129 断电
   续算入库 + 绑定真源迁 SQLite（`SlotLiveStateStoreTests` 6 例 +
   `SlotLiveStateCoordinatorTests` 5 例 + 状态机恢复用例重写 1 例，净增 7 至 730），
   全量基线按实测 730 记；V0.0.130 恢复竞态根治 + 起点自愈 + 启动弹窗 Owner
   防护 + 策略窗恢复直给布局 + 蜂鸣器报警监听日志（`SlotCuringMachineTests` 5 例 +
   `SlotLiveStateCoordinatorTests` 1 例，删套用目标用例 1 例，净增 5 至 735），
   全量基线按实测 735 记）；
   禁止交付编译不过/测试不过的代码。
7. **机密红线**：`hsl.dat`（HSL 授权）只放 exe 同目录，已 ignore，
   **不得入库、不得外泄、不得写进任何文档**；源码禁止出现授权码明文。
   **`LicenseSignKey.dat`（软件激活签名私钥）** 只留厂商签发工具目录，已
   ignore——丢失=已发激活码全部作废，外泄=可伪造任意激活码；禁止入库、
   外发、打进部署包。**`tools/IntegrityKey`（完整性清单签名私钥，V0.0.127
   起与激活码私钥分离）** 同样只留厂商签发工具目录且已 ignore——丢失=无法再签
   `integrity.dat`（发不出包），外泄=可伪造完整性清单；公钥
   `tools/integrity-pubkey.txt` 是公钥非机密、可入库。
   **授权状态文件 `MainSetting\LicenseState.ini`**
   （含激活记录，机密数据）也已 ignore。真激活码不得写进项目文档/仓库。
8. **配置样例同步**：新增配置键必须同步改 `config.sample.ini` + `AppConfig`
   缺省值（ini 自愈依赖缺省值，漏了现场起不来）。
9. **改干净改彻底（2026-10-29 用户拍板，2026-10-31 重申强化：项目未上线，
   无任何兼容历史包袱）**：**所有修改一律不用考虑兼容老项目/旧版本**——
   废弃的键/样式/字段/属性/接口/枚举/显示口径/配置窗段落一律**直接删除**，
   旧实现残体（不再被任何一方调用的方法/事件/ini 键/XAML 资源）随改动
   **同批清光**；禁止留"兼容旧引用"的占位、空资源、过渡注释、双套并存口径，
   也禁止以"防破坏既有行为/老项目口径/渐进迁移"为由保守保留——默认就地
   删净，无须回问用户。边界：**外部契约不属此列**——MES 报文口径、机台
   寄存器语义、点表键名、配置节名等**现场约定**（"已知坑"小节列明的）仍须遵守。
10. **现场口径变更＝全落点一次改净（2026-11-10 用户拍板，V0.0.96 扫码枪 IP
    换段教训——用户说"这个也不要我总是提醒"）**：改动任何"现场预置口径"
    （IP/端口/URL/地址束/触发字/常量 `FieldXxx`/缺省值等）时，**改前先全局搜
    旧值定位全量落点（搜索含 bin/obj 等忽略目录），改完再搜一遍归零才算完**，
    下列落点必须同批同步、不许留尾巴等用户提醒：
    ① **真源常量/缺省值**（如 `ScannerOptions.FieldTcpIp`——代码缺省、ini
    缺键自愈回填、配置窗开箱回显共用一处收口）；
    ② **`config.sample.ini`**（铁律 8 同款）；
    ③ **工作区各运行目录 ini 已写盘的显式值**（开发机自测 `bin/**/config.ini`
    、`tests/**/config.ini`、`tools/DocShot/runner/**`、DocShot 种子）——
    已写键不走自愈，漏改＝本机口径分叉；
    ④ **UI 可见文案与示例**（配置窗 XAML 硬编码文本/占位符、VM 注释里的
    示例值）；
    ⑤ **文档**：README + 客户/内部两份手册 + 本文件对应段落；
    ⑥ **测试显式字面值**（断言常量引用的用例自动跟随零改动；散写字面值的
    注入/断言就地换）；
    ⑦ **过期运行产物清理**：历史日志/缓存落盘文件里的旧口径记录（开发机
    与 DocShot 的运行产物，非现场事实档案）删掉防"全局搜残留"噪音——
    现场交接文件里的原始记录除外，不清；
    ⑧ **CHANGELOG** 加新条目记一笔；**历史条目保留原文不改**（版本记录的
    使命是记录当时口径）。

## 代码约定

- 类/方法/属性 PascalCase；私有字段 `_camelCase`；接口前缀 `I`；事件 PascalCase。
- **注释要详细，让小白能看懂**：每个类头写清"干什么 + 为什么 + 怎么改"，
  边界/自愈/协议细节必须注，杜绝废话注释。中文 UTF-8。
- **MVVM 分层（WPF 层，两程序同款）**：View（XAML 纯绑定 + xaml.cs 只设
  DataContext/转交密码/转发关窗）← ViewModel（各程序私有 VM 在自己
  `ViewModels/`；**基建已下沉共享**：`src/CureLine.Core/ViewModels/` 的
  `ViewModelBase`/`RelayCommand`，namespace 仍为 `CureLine.ViewModels`，
  两工程零感知；后台线程更新经 `UiInvoke`）→ Model/Core（业务，可测）
  + `IDialogService`（VM 开窗/提示唯一出口，测试用 Fake 桩）。**对话框
  接口不下沉**：窗集合是各程序私有资产，各程序自建接口与生产实现
  （主程序 `tests/.../Mocks/FakeDialogService`、程序① `FakeCureDialogService`）。
  VM 禁止直接 new Window/MessageBox/Dispatcher；PasswordBox 密码经事件
  转交（不可绑定，官方 workaround）；关窗确认/重启经服务。
- **XAML 设计时纪律（新建/改动任何 Window/UserControl 必守，否则预览与运行分叉）**：
  根节点加 `xmlns:d/mc/vm` + `mc:Ignorable="d"` +
  `d:DataContext="{d:DesignInstance Type=vm:对应ViewModel, IsDesignTimeCreatable=False}"`；
  所有展示文本绑定（Title/Header/Content/Label/灯色）加 `FallbackValue`
  （取 VM 中文默认文案，`mc:Ignorable=d` 保证运行时零影响；输入框/运行时
  数据不加）；`Visibility` 绑定必须给 `FallbackValue` 且同格多视图只留一个
  `Visible`、其余 `Collapsed`（绑定失败取缺省 Visible 会重叠，即"按钮叠在一起"
  的根因）；数值绑定（如 UniformGrid 列数）同样给 FallbackValue。
  改完关掉重开设计器看一眼，预览≈运行才算完（教训见 CHANGELOG V0.0.11）。
- 业务逻辑进 `Core`（可测）；新增业务分支必须先补 `Tests` 用例
  （模拟机台 + 本地 HttpListener 桩 MES，基建现成）；新增 VM 编排补
  `ViewModelTests` 用例（Fake 服务 + TestScope 隔离）。

## UI 资源来源（各类 UI 资源，2026-10-29 用户拍板）

- **适用范围**：不限于按钮图标——凡 UI 需要的图形资源（按钮/菜单图标、
  装饰元素、控件视觉参考、动效思路等）一律先翻 galaxy 本地库。
- **来源顺序**：
  1. **本地优先**：`E:\Project\galaxy`（uiverse-io/galaxy 仓库本地镜像，按
     Buttons/Cards/Inputs/Tooltips/Checkboxes/Toggle-switches/Loaders 等
     分类存放，每个 HTML 文件是一个自包含组件样例（内嵌 SVG/CSS）——
     直接 grep/打开挑，勿联网拉取已有资源）；
  2. **本地目录不存在时**才从上游 `https://github.com/uiverse-io/galaxy` 获取。
- **WPF 转译纪律**：galaxy 是 HTML/CSS 组件库，取的是图形形状与视觉思路——
  SVG 图标转 XAML `Path`/`Geometry`（或 SVG 资源），**配色一律换成本项目主题
  语义键**（`Brush.*` / `Brush.Fresh.*`，双主题同名异值），禁止照抄样例里的
  硬编码色值（会破坏 Light/Dark 换肤）；尺寸/圆角对齐既有按钮样式
  （`GhostButton`/`FreshButton` 系）。
- **先库后手**：涉及图标/图形资源的任务先 grep galaxy 本地库（如
  `grep -rl '<svg' /e/Project/galaxy/Buttons`）再动手；产出物在提交说明里
  注明来源样例文件名（如 `galaxy/Buttons/xxx.html`），便于回溯与统一替换。
- **深浅底键板纪律（V0.0.70 教训）**：`GhostButton` 三键 Light 值是主窗
  深色品牌顶栏专用（半透明白底 + 纯白字）——**浅色卡片窗体上禁用**（白底
  白字完美隐身：按钮渲染/占位/点击热区全正常，纯视觉不可辨，测试与 VM 层
  全绿也挡不住——V0.0.69 报警复位按钮用户实测"根本用不了"，DocShot 镜头
  复现）。浅底窗一律 `FreshButton`/`FreshPrimaryButton` 系（浅底深字，
  双主题同名键）；改按钮样式前先确认宿主容器底色走哪套键板。

## 界面简化标准（2026-11-10 用户拍板：做界面默认执行，不再逐次提醒）

- **全局 skill=`ui-mockup-studio`**（`C:\Users\Administrator\.config\opencode\skills\ui-mockup-studio\SKILL.md`，
  跨项目通用；界面简化标准见其 `references\simplify-playbook.md`，原 `ui-simplify`
  已于 2026-11-16 整体并入并删除）：**新建/改动任何配置窗、表单页、设置页前必读并按其执行**；
  用户说"太复杂/简化/能合并就合并/简单好上手/按钮太多/配置项太多"就是全套走一遍。
- 核心口诀：**界面只放"要用户做的决定"**——字段键名/API 号/格式约束/现场
  口径进 ToolTip，全局口径（保存即生效等）收顶部一行提示条，说明墙/说明书
  列一律不建；标签 2~5 字纯名词去括号；低频参数收 Expander；互斥方式用
  Radio（只一只双向绑定）；简化**语义零变化**（字段/键名/校验/门禁不动，
  外部契约进 ToolTip 保留可查）。
- **目检纪律（构建过≠好看）**：UI 改完必须截图逐项核对——输入框左缘一条
  线、行间不贴死不叠压、无真空失衡列；同批窗同模式问题一次改净。本仓走
  `tools/DocShot/run_docshot.ps1` 一键重拍（cs-login/cs-workorder-*/cs-scanner/
  cs-mespost/cs-operators 等镜头与文档引用全对齐）。

## 关键文件导航

| 文件 | 作用 |
| --- | --- |
| **两程序骨架** | |
| `src/CureStation/` | **程序①固化程控**（新 exe）：30 仓位主窗 + IO 点表配置窗 + 工艺策略窗 + 工单信息窗 + 用户管理窗 + 登录窗（`ViewModels/` 各窗 VM）+ 自建 `DialogService.cs` |
| `src/CimGateway/MainWindow.*` | 主窗：多机网关视图、视图筛选（替代 Form2/Form6；单机视图与"运行模式"菜单已随单机链路删除；Phase 2 演化 CimGateway）；**V0.0.31 无边框自绘**（品牌顶栏=标题条 44：chip"CIM"+标题+时钟 / 按钮组 / 系统三钮，最大化 RootGrid 垫边）+【深色/浅色】主题钮；**V0.0.39 顶栏精简**：连接设备/日志/登录留顶栏，调试/网关设置/修改密码/快捷方式/中英切换/主题收"设置 ▾"下拉（ToggleButton+Popup：StaysOpen=False 点外自关 + IsOpen↔IsChecked 双向绑定 + 菜单项点击 code-behind OnMenuClick 收合；门禁/VM 文案零改动） |
| `src/CimGateway/Themes/` | **程序②双主题**（V0.0.31，与程序①同构不同文件——主题键板是程序私有资产不下沉）：Light/Dark 语义键同名异值字典（只保留本程序有消费者的键）+ `ThemeManager`（ParseTheme 非法回 Light + 测试态防御）；ini `[setting] Theme` 同名键两程序各自 exe 独立生效；`CimGatewayThemeTests` 锁两字典键集合全等 |
| `src/CimGateway/Controls/StationPanel.*` | 机台过账卡片（V0.0.51 业务化重做）：头行名+灯（四态 Gray/Green/Lime/Red/Yellow）+ 今日三数 + 6 接口微表（`ApiStatRow`，失败行 FailRowBg）+ 最新消息行；日志 ListBox 已删（触发流在 `LogLines` 供单机视图） |
| `src/CimGateway/ViewModels/` | 主程序各窗 VM（`IDialogService` 基建 + 各窗 VM，主窗 VM 含视图筛选/门禁 + 主题切换） |
| `src/CimGateway/MesDebugWindow.*` | 调试窗：6 接口表单 + API0033 全 21 字段 + 预览上传 |
| `src/CimGateway/MesPostingWindow.*` + `ViewModels/MesPostingViewModel.cs` | **整线过账映射窗（V0.0.115，设置 ▾，管理员+）**：线体（6 条网线）→ 工站 → 上报项三层联动；现场改 PLC 地址/长度/系数/小数位/PRA_CODE/字段/固定值 与触发字，**保存即重载引擎**（`IDialogService.ShowMesPosting`）；固化架（Owner=CureStation）灰色只读。主窗 6 卡由 `MainWindowViewModel.PanelCount` 控制，`[StationNames]` 预置 6 条线体名，固化架标题走 `SlotLocationCode.RackTitle` |
| `src/CimGateway/MesLogWindow.*` | 日志窗（-1 全部机台 / >=0 分机台，关窗退订；清空钮=危险色） |
| `src/CimGateway/GatewayConfigWindow.*` | 网关配置窗（机台连接/接口地址两页 + 测试连接 + 保存热生效，逻辑在 Core；单机页已删；V0.0.32 类名去 PLC 化 `PlcConfigWindow`→`GatewayConfigWindow`，VM 同改 `GatewayConfigViewModel`）；V0.0.31 Tab 隐式主题样式 + 测试结果字色走语义名（VM "Ok"/"Err" → View 触发器映射 AlertOkFg/AlertErrFg）；V0.0.32 机台连接页每行含机台名框（[StationNames] 配置化） |
| `src/CimGateway/MesAlarmWindow.*` / `ImageWindow.*` | 报警窗 / 图片查看 |
| **程序② UI 键板** | `App.xaml`（GhostButton/Fresh 弹窗样式族/TabControl+TabItem 隐式主题/WinTitleBar/WinSysBtn + Geo.* 图标，色全 DynamicResource 走 Themes 字典）；全部弹窗统一圆角自绘骨架（WindowStyle=None + WindowChrome + Fx.WinShadow + WinTitleBar 品牌标题条，可缩放窗 ResizeBorderThickness=6）；**登录窗输入左缘对齐口径（V0.0.40 像素实测）**：自定义模板 ScrollViewer 已 Margin=Padding、控件内部又消费一次——文本左缘=框内白+2×左Padding+基础内缩（TextBox 系 7/PasswordBox 3），用户名 TextBox 左 8 对应密码框 FreshPwdInput 左 10 同线；程序①登录窗的对齐锚点是 `PART_EditableTextBox` Margin 8（ComboBox 上挂 Padding 无效——现行 FreshCombo 模板无 Padding 消费点，旧"左 17/左 3"定标已失效，详见程序① 登录窗语义 ⑩，勿互套）；原 `Styles/FreshBlue.xaml` 已删 |
| **Core 共享（固化工艺家族，P3.1 新增）** | |
| `src/CureLine.Core/Curing/CuringPolicy.cs` | 工艺策略模型：时长三级覆盖（仓位>层>全局，`ResolveMinutes` 唯一出口）+ 光栅门控 + `CuringPolicyValidator`（时长/层号/仓位键/重名）；缺省全局时长真源 `DefaultGlobalMinutes=1440`（24 小时，属性缺省/缺省「自定义」/状态机缺失兜底共用） |
| `src/CureLine.Core/Curing/CuringPolicyStore.cs` | `config/curingpolicy.json` 存取（策略库+激活名）+ `BuildDefaultBook` 缺省库自愈 |
| `src/CureLine.Core/Curing/SlotRuntimeState.cs` | 库位运行态快照（状态机 ↔ 宿主的数据契约：相位/开计时时刻/锁定时长/终止时刻；可持久化最小集） |
| `src/CureLine.Core/Data/SlotLiveStateStore.cs` | **库位在架实时态**（表 `slot_live_state`，一行一库位：绑定组+计时组）——断电续算与绑定恢复的**唯一真源**；老库首次启动自动从 `slot_product_trace` 未结束行迁移；**V0.0.130** 增 `slot_live_state_start_fix_v1` 标记（`IsStartFixed`/`MarkStartFixed`）——已迁移库首启按追溯仍在架行自愈被竞态覆盖的起点/空绑定（`SlotLiveStateCoordinator.RepairMigratedStartsFromTrace`） |
| `src/CureLine.Core/Curing/WorkOrderStore.cs` | 工单信息 `config/workorder.json`（R/L 双工位+EMP/BC/PT×2，字段名对齐 MES 16 字段）+ 自愈空工单 |
| `src/CureLine.Core/Security/OperatorStore.cs` | 程序①三级操作员账号（V0.0.49 重做：`OperatorRole` Operator/Admin/Dev + 预置三账号 `SeedUser` 播种 + PBKDF2 复用；增删/改密全带 **actor 兜底**，VM 置灰之外的第二道防线）；**防锁死红线**：dev 账号永不可删、密码仅本人可改、Dev 角色不开放创建（预置唯一） |
| `src/CureLine.Core/Curing/SlotCuringMachine.cs` | **仓位状态机**：托盘到位→（门控）→黄灯计时→绿灯放行→离开灭灯；边沿后台直转+1s 心跳 Pump；灯写去重补写/断连恢复对齐/策略热切换三自愈；过账挂点三事件（TrayArrived/CuringStarted/TrayLeft，只发真实边沿）；机台总监塔灯聚合 `RefreshMachineBeacon`（V0.0.65 接入，V0.0.67 口径红>绿>黄"待料=黄"）+ `SlotStatus.AlarmGrill` 报警标志供卡牌显报（V0.0.67）；**V0.0.125 `IsSlotCuringRunActive(rack,level)`**（Phase ∈ Curing/Done/Terminated=已开计时且托盘未离开）——放回件"原库位禁回"判据，与 `IsSlotOccupied`（含 WaitingGate，服务在制加料/整盘清空禁止）刻意分开；**V0.0.130 恢复竞态根治**：`_restorePending`（恢复未就绪吞首轮托盘边沿）/`TryRestoreFromProvider`（就绪后空快照首次边沿按恢复记录续算）/`_restoreSettled`（已处理库位不复活旧记录）；**V0.0.130 蜂鸣器报警监听日志**：`WriteLampThroughBus` 写 `IoPointRole.Buzzer` 后按写入结果调 `LogBuzzerWrite` 进业务日志（成功"报警长鸣 ON（写入成功）——报警已真实触发"/"报警解除 OFF（写入成功）"；失败提示蜂鸣器未动作查绑定/耦合器；同结果去重不刷屏） |
| `src/CureLine.Core/Curing/GrillSignalPolarity.cs` | 光栅信号极性（V0.0.72；**V0.0.99 缺省翻转为常闭**）：`BlockedOff`=遮挡 OFF（**缺省**，现场实测常闭安全光栅：被挡 OFF/让空 ON）/ `BlockedOn`=遮挡 ON（常开型光栅）；V0.0.96 起由策略字段 `CuringPolicy.GrillPolarity` 承载（旧 ini 键/解析器已删）；状态机唯一解释口 `IsBlocked(raw, polarity)` 消费（门控/报警/复位/日志全同源）；**全项目缺省一律常闭**（属性缺省/状态机 provider 缺省/Mock 归一缺省/策略窗分段按钮缺省选中常闭） |
| `src/CureLine.Core/Curing/SlotLocationCode.cs` | 客户库位编码换算（Date Matrix，10 站×3 层）：架×层↔编码互转（`Encode`/`TryDecode` 客户约定锚点）+ 双架口径（`RackGroupOf`/`StationInRack`/`EncodeInRack` 按架内站号换算，每台架独立一套 A01~J12），主窗卡片标题与后续扫码绑定的同源入口 |
| **Core 共享（单线过账家族，P3.2 后半新增）** | |
| `src/CureLine.Core/Curing/CuringMesOptions.cs` | 过账配置模型（ini `[CuringMes]` 节）：开关/工位/时间单位/进站时机/中途取件/静态参数五件；`NormSide` 规范化（非 L 按 R 兜底） |
| `src/CureLine.Core/Curing/CuringMesPoster.cs` | **过账服务**：状态机边沿→MES 报文（进站/出站链/物料上传）；出站被接受→已生产+1；门槛双保险（开关+URL）；全 Task.Run 后台+异常兜底；`UpdateOptions` 热更新；`PostingChanged` 顶栏事件（后台线程触发，UI 须封送） |
| `src/CureStation/MesPostConfigWindow.*` + `ViewModels/MesPostConfigViewModel.cs` | 过账配置窗（管理员+；V0.0.93 单列说明撤下——口径进提示条/ToolTip、静态参数收折叠 Expander、下拉选项文案短化）：全参数一窗改，URL 校验→写 ini→`MesConfig` 本进程生效；主窗保存后热更新 |
| `src/CureStation/ScannerConfigWindow.*` + `ViewModels/ScannerConfigViewModel.cs` | 扫码枪配置窗（V0.0.77，**仅 dev 可见**；V0.0.93 单列简化——说明长文撤下进 ToolTip、串口低频参数收折叠 Expander、连接方式双 Radio、`IniPath` 属性随右列删除）：启用/COM 口检测/串口参数/会话超时；保存落 `[Scanner]` → 主窗 `ApplyScannerOptions` 后台热重启串口（生命周期锁串行，UI 零阻塞） |
| `src/CureStation/DialogService.cs` | 生产 `IDialogService` + `CuringMesPosterHolder`（工单窗上传动作的静态桥接点，收在程序①内）；**V0.0.126** `Confirm`/`ShowMessage` 不再走原生 MessageBox，统一转自绘 `ConfirmWindow`（Owner 取当前活动窗，嵌套模态确认框不被父窗盖；后台线程调用封送 UI）；**V0.0.130** 新增 `Prep<T>`（排除自身 + 仅挂可见窗）修启动弹窗"无法将 Owner 属性设置为其本身"，全部弹窗/单例窗统一走它 |
| `src/CureStation/ConfirmWindow.*` + `ViewModels/ConfirmDialogViewModel.cs` | **通用确认/提示弹窗（V0.0.126）**：`ChromeDialogWindow` 骨架 + 主题键，确认模式（取消/确定，主按钮 IsDefault 回车确认、Esc/✕取消）与纯提示模式（单【知道了】，`IsConfirmOnly` 隐藏取消钮）；`Result` 供 `DialogService.Confirm` 返回；`ConfirmDialogTests` 4 例锁 VM 行为 |
| **Core 共享（扫码绑定家族，P3.3 新增）** | |
| `src/CureLine.Core/Curing/SlotBinding.cs` | 库位绑定记录 + 绑定簿（`SlotBindingBook`）——**纯数据模型**（V0.0.129 起绑定真源在 SQLite `slot_live_state`，无 JSON 落盘件） |
| `src/CureLine.Core/Curing/SlotBindingSession.cs` | **三段式扫码会话（V0.0.98；V0.0.99 去超时+防呆+放回三道闸）**：扫库位码=开始该库位上料（清上一轮产品绑定）→ 逐个扫产品码（**追加**进该库位产品清单，一库位多产品）→ **再扫一次同库位码=上料结束**（`LoadConfirmed`）；**无超时**（V0.0.99 用户拍板：上料结束只认二次扫库位码）；未结束就扫新库位码 → `LocationFlowNotFinished` 拦截（弹窗提示先结束上一个）；`IsLoadUnconfirmed` 是"上料未完成确认"唯一查询口（状态机报警抑制据此，含**完全没扫码**的库位）；放回件三道闸（`ReturnToOriginBlocked` 原库位本轮未结束才禁回 / `SlotOccupiedBlocked` 禁往在制库位加新产品 / `CureBasisConflict` 禁混装）+ `resumeDecider` 弹窗问固化口径（续接/全新/取消）；`Remove` 取件作废；**V0.0.125**：原库位禁回收窄（构造新增 `originSlotBusyProvider`=状态机 `IsSlotCuringRunActive`：仅 Curing/Done/Terminated 拦；原库位空闲/新一轮 WaitingGate 放行并弹口径窗，`SlotReloadPrompt.IsOriginLocation` 文案改口；绑定成功 `AddBound` 清待放回台账，修"终身禁回→AddBound 永远到不了"死锁）；**人工解绑**：`RemoveProduct(rack,level,sn)`（逐件移除误扫件，**在制也允许**；清 `ResumePriorMinutes` 键、重算 `CureBasis`、移空删记录）与 `ClearSlot(rack,level)`（**在制禁止整盘清空** → `SlotUnbindResult.BlockedOccupied`，用 `slotOccupiedProvider` 兜底；空闲才清）与 `IsSlotOccupiedByMachine` 查询；均 `Persist`+`Changed`+解绑日志；全部 UI 线程调用（`_map` 访问有锁——状态机后台线程读抑制闸），`Changed` 驱动主窗刷新 |
| `src/CureLine.Core/Curing/SlotTakeOutInfo.cs` | 中途取出履历（SN + 取出库位架层 + **累计**已固化分钟 + 时刻）；"放回原库位拦截（V0.0.125 仅同一盘未结束）"与"续接口径确认"的判据来源 |
| `src/CureLine.Core/Curing/SlotReloadPrompt.cs` | 放回再加工产品时的"固化时长口径"确认（`SlotReloadChoice` 枚举 + Prompt 组装：产品/目标库位架层/原库位/前段分钟/计划分钟 + **V0.0.125 `IsOriginLocation`**〔目标库位==原库位，文案改口"仍放回原库位"〕）；宿主弹窗问操作员，Core 不碰 UI；`SlotReloadViewModel` 两套文案、`SlotReloadWindow`/`SlotReloadChoice` |
| `src/CureLine.Core/Data/SlotProductTraceStore.cs` | **固化追溯库（V0.0.98；V0.0.99 增前段累计列 + 待放回台账；V0.0.100 汇总时间口径修；V0.0.116 查询筛选加固）**：SQLite 表 `slot_product_trace`（一件产品一行：绑定/上料确认/开计时/计划时长/离架/**实际固化分钟=本轮+前段累计**/前段分钟 `prior_cured_minutes`/结束原因/报警标志/备注）+ 视图 `slot_trace_summary`（一库位一行汇总，**含 `last_bound_at`=`MAX(bound_at)`——报表"时间范围"筛汇总按最近一次绑定判定，EnsureSchema 走 DROP+CREATE 重建〔派生数据零风险，老库重启即升级〕**）；写入点=扫码绑定/上料确认/开计时/离架（**含 WaitingGate 相位**——托盘没开计时就走也要收口结束原因，否则永挂"仍在架"变幽灵）/报警产生/中途取出/报警终止，**全后台线程**（UI 线程禁 DB IO），写操作加锁串行；**待放回台账**（`TryGetTakeOut` 内存索引 + 启动时 `LoadTakeOutIndex` 后台装载）= 放回判定与续接基准的真源；**查询筛选口径（V0.0.116）**：库位码前缀模糊 + SN 任意片段模糊包含均走 `LIKE ... ESCAPE '\'` 且输入先经 `EscapeLike` 转义（`\`→`\\`、`%`→`\%`、`_`→`\_`，用户输入的 `%`/`_` 按字面量匹配）；`BuildWhere` 服务明细/统计/导出，`BuildSummaryWhere` 服务汇总（库位前缀 + `last_bound_at` 时间范围 + 同 SN/结束原因条件的 `EXISTS` 子查询筛库位，汇总行数字仍是该库位全量聚合）；**V0.0.117 秒口径**：增 `cured_seconds` 列（事实源，`MarkLeft`/`MarkTakenOut` 入参为秒，写库=本轮秒+`prior_cured_minutes×60`；`cured_minutes` 同式整除换算；`MarkTakenOut` 返回累计秒、台账 `SlotTakeOutInfo.CuredMinutes` 向下取整；老库缺列自动 ALTER + `BackfillCuredSeconds` 按"开计时→离架"时刻差回填中途取出秒数；视图增 `cured_seconds` 累计列）；展示文本 `SlotTraceDuration.Format`（`—`/`25秒`/`18分`/`8小时`：不足 1 分钟显示秒、满 1 分钟按分钟向下取整、小时档零分省略）供 `SlotTraceRow.CuredText`/`SlotTraceSummaryRow.CuredText`/CSV 同源；**V0.0.125 人工解除待放回**：`takeout_dismissed INTEGER NOT NULL DEFAULT 0` 列（`EnsureSchema` 老库缺列自动 ALTER 补列），`DismissTakeOut(sn)` 后台线程把该 SN 的中途取出历史行盖 1（不删历史行）并从台账移除；`LoadTakeOutIndex` 过滤 `COALESCE(t.takeout_dismissed,0)=0`（重启不再入账）；以后重新上料再中途取出新记录缺省 0 重新入账；**V0.0.126 启动提速**：`EnsureSchema` 不再由主窗构造同步跑 UI 线程，改后台任务建；Store 增 `_schemaGate`/`_schemaReady` 与 `EnsurePrepared()`——全部 DB 公共方法入口未建表先补建（幂等），扫码抢跑也不撞 no such table |
| `src/CureStation/TraceReportWindow.*` + `ViewModels/TraceReportViewModel.cs` | **固化追溯报表窗（V0.0.98；V0.0.99 关闭钮移右上角；V0.0.100 筛选重做；V0.0.116 时间框换 kaleidoscope `KxDateTimePicker`）**：主窗顶栏【追溯】入口（登录即可见）；筛选行（**起始/结束=kaleidoscope `KxDateTimePicker`**（`Kaleidoscope.UI.Views`，日历 + 真实双针时钟卡片：点整个输入框弹出、Esc/点外部收起、日期与时分即时写回 `Value`、底栏"今天/现在"两键、**无"完成"键**；点击/弹层/焦点全由库控件自管，View 无日期交互代码）；**宽高必须在标签上写本地值 `Width=170 Height=32 MinHeight=32`**——库构造预置 `Width=190/MinHeight=40` 是本地值，Style Setter 盖不掉（不覆 MinHeight 会被夹回 40 撑高整行）；11 个颜色 DP 由 `TraceDateTimePicker` Style 绑 `Brush.Fresh.*` 双主题自动换肤；VM 直接绑 `DateTime?` 属性 `FromDateTime`/`ToDateTime`（`FormatBoundary`：起始端补 `:00`、结束端补 `:59` 覆盖所选整分钟，空=不限）；窗 `MinWidth` 与默认宽对齐 1240，再窄筛选行会溢出裁掉行尾"重置"钮/**库位=格子分组面板**〔与主窗卡片网格一一对应：每架一组、组内 10×3 **行优先先层后站**，宿主 `BuildLocationGroups`→`TraceLocationGroup` 传入，多架才显示组标题条，首项"全部"，点格子即选中收面板；**UniformGrid 必须做内层 ItemsControl 的 ItemsPanel**——套在外面板=1 个 child 竖排一列，`Columns` 用 `RelativeSource AncestorType=ItemsControl` 绑组属性〕/SN（**任意片段模糊包含 `%关键字%`，`%`/`_`/`\` 经 `EscapeLike` 转义按字面量匹配（`ESCAPE '\'`）；明细/统计/导出走 `BuildWhere`、汇总走 `BuildSummaryWhere` 的 `EXISTS` 子查询，四路同源**）/结束原因）+ 5 张统计卡 + 两页签（产品明细/库位汇总，**切页签即按当前筛选重查**，两视图各自条数口径分页；汇总页时间按 `last_bound_at`、SN/结束原因按"该库位存在同时满足条件的件"筛库位，行数字仍是该库位全量聚合）+ 分页（**页码越界即收敛重查**）+ 导出 CSV（当前筛选全量，UTF-8 BOM；**导出与查询共用 `IsRangeReversed` 时间守门**——起止写反状态栏提示、不弹保存框）；**开窗首查收口在 `Present()`**（VM 构造零副作用——测试可直驱；构造里首查会让测试并发查询翻车）；起始晚于结束=状态栏提示不硬查；布局参考 HJVision 视觉数据报表，配色走本项目主题键板；**标题条用 Grid 两列**（标题 `*` + ✕ `Auto`——`DockPanel.LastChildFill` 会把 ✕ 拉伸飘到标题栏中间） |
| `src/CureStation/ScanNoticeWindow.*` + `ViewModels/ScanNoticeViewModel.cs` | **扫码拦截提示窗（V0.0.99）**：红线拦截（防呆/禁放回原库位/禁混装/禁往在制库位加新产品）时讲清"为什么没扫进去、下一步怎么做"，纯告知一个"知道了"按钮；经 `IDialogService.ShowScanNotice` |
| `src/CureStation/SlotBindingWindow.*` + `ViewModels/SlotBindingViewModel.cs` | **库位绑定管理窗（V0.0.125，管理员+ 设置 ▾ →【库位绑定】）**：模态、`ChromeDialogWindow` 骨架（无边框自绘+圆角）；两页签（RadioButton+Command 切视图，Visibility 触发器）：① 库位绑定——每库位卡（库位码/空闲或在制·禁止整盘清空/上料确认/件数/【清空本库位】〔`CanClear` 在制置灰〕/逐件 SN+口径+【移除】）；② 待放回产品——DataGrid（SN/原库位/取出前已固化/取出时刻/【解除】）；`SlotBindingCardItem`/`SlotBindingProductItem`/`SlotTakeOutRow` 显示投影；`SlotBindingViewModel(session, trace, confirm, log)` 装载快照+台账、命令逐件移除/清空/解除、Confirm 二次确认、`DismissTakeOut` 后台 `Task.Run`+`UiInvoke`、StatusText 结果提示；入口 `MainViewModel.OpenSlotBindingCommand` → `Gate(Admin,"库位绑定管理")` → `IDialogService.ShowSlotBinding(session, trace)`（`DialogService` 传 `Confirm`+`LocalLogService.Write`，`FakeCureDialogService` 桩记会话/追溯库）；解绑只清运行期绑定/台账，不改状态机/不删历史行 |
| `src/CureStation/SlotReloadWindow.*` + `ViewModels/SlotReloadViewModel.cs` | **放回产品固化口径确认窗（V0.0.99）**：接着之前固化继续（累计达标）/ 完全重新开始 / 取消，三决策；两个数字（已固化多久、还要固化多久）由 VM 算好摆出；经 `IDialogService.AskSlotReloadBasis` |
| `src/CureLine.Core/Comms/ScannerOptions.cs` | 扫码枪配置 `[Scanner]` 节（**Serial/Tcp 双模式，V0.0.78；V0.0.79 起缺省=现场 TCP 预置**）：`Mode` 缺省 Tcp（显式 Serial 才走串口）+ TCP 三键（`TcpIp` 缺省=`FieldTcpIp` 现场常量、空值 ini 自愈回预置/`TcpPort` 缺省 8899/`TriggerCommand` 缺省空=不发）+ 串口五键（Enabled 缺省 0=不自启连接/PortName/DeviceKeyword/串口参数）+ DebugLog + `Norm*` 规范化（非法值回缺省，坏值不喂驱动）；**V0.0.99 起无会话超时键**（上料结束只认二次扫库位码，`SessionTimeoutSeconds` 全落点已删） |
| `src/CureLine.Core/Comms/ScannerBarcodeService.cs` | 子模块 `IScanner` 宿主封装（Serial/Tcp 双模式，V0.0.78 起 TCP=经枪侧 DTU 透传 `ScannerTcpService`，Serial=`ScannerService`）；TCP **触发指令红线=必须显式取 NormTriggerCommand 缺省空串，绝不落子模块缺省 "LON"**（透传枪自动连续读码）；Start/Dispose 后台调用，日志桥接 `LocalLogService`，事件转发 |
| **Core 共享（IO 家族，P1 新增）** | |
| `src/CureLine.Core/ViewModels/` | 下沉的 VM 基建（`ViewModelBase`/`RelayCommand`，namespace 不变） |
| `src/CureLine.Core/Comms/IoPointTable.cs` | IO 点表模型 + `PointTableValidator`（重复绑定两道闸）+ `PointTableSnapshot` |
| `src/CureLine.Core/Comms/IoPointTableStore.cs` | `config/pointtable.json` 存取 + `BuildDefaultTemplate` 缺省模板（自愈） |
| `src/CureLine.Core/Comms/IoBus.cs` | `IPointTableBus` + 真机 `ModbusPointTableBus`（逐块读写/RMW 写 DO/5s 重连）+ 演示 `MockPointTableBus` |
| `src/CureLine.Core/Comms/IoCouplerConnectionTester.cs` | IO 耦合器连通测试（三态文案，先测再存） |
| **程序①（策略预置 + IO 测试，V0.0.20 三轮新增）** | |
| `src/CureStation/ViewModels/CuringPolicyViewModel.cs` | 策略窗编排：预置库（IsPreset）/预置固定落到「自定义」（V0.0.130 单按钮【套用为自定义策略】`ApplyToCustomCommand`，无套用目标下拉）/三拦截/先改副本/「自定义」恒存在（防删+自愈）/改名跟随/可视化预览数据（`SlotPreviewItem` 四档色键）/生效中徽标（`ActiveName`）；光栅带单行 9 列五项随策略（开关文案两字：`禁用/启用`、`关闭/开启`） |
| `src/CureStation/ViewModels/IoTestViewModel.cs` + `IoTestWindow.*` | IO 通讯测试窗：点表驱动仓位卡网格（DI 只读灯/DO 点击钮）+ 一键遍历跑马灯 + 共享总线（关窗 Detach） |
| **Core 共享（软件授权家族，V0.0.62 起真源收口 kaleidoscope）** | |
| `src/CureLine.Core/Security/LicenseHost.cs` | **授权唯一接线层**（宿主对 kaleidoscope `Kaleidoscope.Security` 薄封装的桥）：`Setup()` 幂等注入两覆盖点（产品 ID=`ProductCureLine` 0x434C / 注册表根=`Software\CureLine\License`）+ **演示模式自管**（`IsSimulated` 现读 `config.ini` `[setting] Simulate=1`；`Refresh` 演示态短路不调原生核；`IsProductionAllowed` = `IsSimulated \|\| LicenseGate.IsProductionAllowed()`；演示态 `TryActivate` 返回 null——V2.10.10 原生核已移除 mock 放行开关）+ 顶栏/激活窗文案转发（StateText/ShortStatusText/DetailText 保留本项目口径，含演示分支）+ `StateChanged` 边沿事件（子模块无事件，`Refresh` 差分产生）+ `TryActivate`（era 档内挑战收口 + 补发边沿）+ **V0.0.123 `CheckFeature(int)` 业务功能授权校验**（演示态短路 true；真实态转发 `LicenseGate.CheckFeature` 走原生核 HMAC 令牌；feature 1=启动采集 2=周期巡检 3=上报发送 4=导出记录 5=保存配置 6=诊断探针；**严禁加任何可注入放行后门**）；业务层只许调 `LicenseHost`，勿直碰子模块静态类 |
| `src/CureLine.Core/Security/IdleLogoutMonitor.cs` | 登录空闲超时监视（V0.0.93）：活动打点+超时判定纯逻辑（假时钟可测）；打点在程序① MainWindow ctor `InputManager.PreProcessInput`，驱动在主窗刷新拍，登出收口 `MainViewModel.OnIdleLogout`（静默+日志）；上限=ini `[setting] AutoLogoutMinutes` 缺省 15、0=不启用 |
| `extern/kaleidoscope/Kaleidoscope/Security/`（子模块真源，V2.10.10） | 授权薄封装（**勿私改，跨仓库改动需用户批准**）：`KxNative`（加载同目录 `KxSecurityNative.dll`，按序号取导出）+ `LicenseGate`（P/Invoke 薄封装，原 public API + `CheckFeature`；门禁判定/验签/指纹/五态状态机/防回拨（ini `WaterMark` + 注册表 + `max(BuiltOn, exe 时间)` 下限）全在 native 核；`Refresh` 先调 `SelfCheck` 完整性自检，失败强制未激活；Debug 开发兜底 `KX_DEV_LICENSE` 仍在 `#if DEBUG` 内）+ `LicenseCodec`（产品常量/设备码前缀，完整托管编解码移至 `LicenseCodec.Full.cs` 供测试/签发源码链接）+ `LicenseBridges`（仅留 SQLite 水位桥签名，native 不消费；mock 开关已移除）；`LicenseStateIni.cs` 已随 native 化删除 |
| `extern/kaleidoscope/native/KxSecurityNative/` + `extern/kaleidoscope/Tools/` | **原生授权核真源与加固工具（V2.11.0 起在子模块，V0.0.121 曾暂落宿主后迁回；宿主不再保留 `native/` 与 `scripts/build-native.ps1`）**：`KxSecurityNative.def` + `include/kx_license_api.h` + `src/kx_security.cpp`（x64 `/MT`，`.def` 序号 NONAME 导出，含状态文件 `MainSetting\LicenseState.ini` 的 UTF-8 ini 读写与水位；敏感常量全部编译期 XOR 去明文；含 CureLine/HJVision/Aging 三个产品）；子模块 `Tools/build-native.ps1` 构建到 `bin/{Debug|Release}`（plain）与 `bin/{Debug|Release}-guard`（`-ReleaseGuard` 反调试 + `integrity.dat` 清单校验，`-OutDir` 可指定落点）；`Tools/make-integrity.ps1` 生成/校验签名清单；`Tools/IntegritySigner/` 签发器；`Tools/harden-release.ps1` 宿主发版加固唯一入口（guard native 覆写 + 明文扫描 + 库混淆断言 + 生成并校验 `integrity.dat`；V2.11.2 加 `-SkipNative`/`-AllowRenamedPublicApi`）；V2.11.2 起另有 `Tools/obfuscate-host.ps1`（Obfuscar 宿主统一混淆入口，CureLine 不接入）；5 个 csproj 的 `BuildNativeSecurity` 目标与 `Content` 拷入子模块 plain 产物到输出目录 |
| `src/CureLine.Core/ViewModels/LicenseActivationViewModel.cs` + 两程序 `LicenseActivationWindow.*` | 激活窗 VM（设备码/状态/原因/激活码输入/命令）+ 两程序各自 XAML（文案产品名不同；V0.0.94 参照 HJVision SoftActivation 重做：424 窄卡+状态胶囊四档（`StatusKind`/`StatusShort` 派生）+悬浮胶囊标题卡+foot 条；程序②主题字典 Warn 三键随此补齐）；演示模式隐藏入口并禁用命令 |
| `src/CureStation/App.xaml.cs` / `src/CimGateway/App.xaml.cs` | 启动门禁（`LicenseHost.Setup`→`Refresh`，`IsProductionAllowed && CheckFeature(1)`，未授权弹窗，关闭即退出；`ShutdownMode=OnExplicitShutdown` 到主窗建好恢复）+ 每小时巡检（`IsProductionAllowed && CheckFeature(2)`，失效即退）；程序① **V0.0.126 启动提速**：建表+预置账号播种移出 UI 启动路径（主窗首帧后 `StartDatabaseBootstrap` 后台跑，登录/账号窗入口 `WaitDatabaseBootstrap` 收口）；**V0.0.130** 启动授权窗关闭后清 `MainWindow = null`（防已关闭授权窗残留引用） |
| `tools/LicenseIssuer/` | **厂商签发工具**（.NET 8 WPF，不随客户版分发；V0.0.121 起源码链接子模块 `Security/LicenseCodec.Full.cs` 真源，不再引用 `Kaleidoscope.dll`、不需要 native DLL）：GUI 粘贴设备码签发 + `--generate`/`--issue 设备码 P\|T 天数` 命令行；按设备码前缀自动识别产品。私钥 `LicenseSignKey.dat` 已 ignore，禁止入库/外发 |
| **Core 共享（业务既有）** | |
| `src/CureLine.Core/Services/LocalLogService.cs` | 本机操作日志落盘（截 50 字写文件，全量上界面；进程内最近 300 条缓存供日志窗开窗预填） |
| `src/CureLine.Core/Modes/MultiMachineGateway.cs` | 多机网关：触发→JSON→POST→回写 + Manager（Modbus 底座已接，业务零改动） |
| `src/CureLine.Core/Comms/ModbusStationClient.cs` | **真机底座（P2 新增）**：`IStationClient` 的 Modbus TCP 实现——地址="剥 R/D 取数字"=协议地址、字符串 2 字节/寄存器 big-endian、分帧 125/123，三语义集中一处 |
| `src/CureLine.Core/Comms/`（机台侧） | `IStationClient` + 真机 `ModbusStationClient` + 模拟 `SimulatedStationClient` + 连通测试 `StationConnectionTester`（V0.0.32 去 PLC 化命名，三菱客户端已删；kaleidoscope 外部类型 PlcMasterConfig 等保留原名） |
| `src/CureLine.Core/Mes/` | 模型/配置/日志/HTTP/参数记忆（16 字段 + 扩展字段字典）+ `MockMesServer`（内置模拟 MES 桩，仅 Simulate=1 且 URL 空/占位时接管，自配 URL 透传） |
| `src/CureLine.Core/Mes/Posting/` | **整线过账配置驱动引擎（V0.0.115）**：`MesPostingProfile`（三层模型 Defaults/Tasks/Items + 校验器）/ `MesPostingProfileStore`（`config\mes_posting.json` 缺件生成预置、坏件备份 .bad 自愈）/ `MesPostingPreset`（本项目 6 条网线 12 工站、按 xls K 列真源 + 示例地址 R50001 起）/ `MesPostingEngine`（后台轮询 `Switch/SwitchStop` → 逐项取值 7 源 → 按接口组包 POST → `ApiDone`/`TaskTriggered` 观测）。入口接线在 `CimGateway/ViewModels/MainWindowViewModel.InitPosting`（随 InitMulti/RestartConnections 重建）；**换项目只改 JSON**，引擎无项目常量 |
| `src/CureLine.Core/Data/CureRecordStore.cs` | `cure_record` 表 CRUD（V0.0.32 由 PLCtable 改名，项目未上线无兼容包袱）+ `ComputeStats` 纯统计 |
| `src/CureLine.Core/Infrastructure/` | INI/SQLite/路径/语言/启动配置/机台连接配置（`StationConfig.cs`：StationConfigStore/Validator） |
| `tests/CureLine.Tests/` | 713 用例 xUnit（`Mocks/`：本地桩 MES / 网关标准报文 / Fake 对话框两套 / 静态快照隔离 `TestScope`（V0.0.123 加 `EnableSimulatedMode()` 给业务点测试显式开演示态）/ `ScriptedPointBus` 状态机桩，加用例直接复用；`LicenseTests` 18 例锁 kaleidoscope 接线与双产品授权（门禁/激活链走测试输出目录带入的真 `KxSecurityNative.dll`；编解码走源码链接 `LicenseCodec.Full.cs`；演示用例临时写隔离 `config.ini`；V0.0.123 增 `CheckFeature` 演示短路与业务点拦截）——有厂商私钥环境自动加跑真码激活链 3 例，无钥自动跳过；`SlotBindingTests` 30 例锁扫码上料三段式 + 防呆 + 放回三道闸（V0.0.125 改原库位仅本轮在制拦 + 新增放行/解绑逐件/清空/重算口径用例）；`SlotBindingManageTests` 7 例（V0.0.125：绑定管理窗 VM 两页签/移除确认取消/在制禁清空闲清/解除待放回异步/口径窗文案/主窗管理员+门禁）；`ConfirmDialogTests` 4 例（V0.0.126 通用确认/提示弹窗 VM）；`SlotProductTraceStoreTests` 26 例（V0.0.126 增惰性建表 1 例）+ 
   `TraceReportViewModelTests` 11 例锁追溯库、SN 模糊/通配符转义与报表窗；`ScannerConfigTests` 8 例锁扫码枪配置窗校验/预置/落盘；`KaleidoscopeUiContractTests` 锁子模块 WPF 样式键契约） |
| `docs/重构设计_20261028.md` | 两程序拆分施工图（边界/点表布局规律/Phase 划分/风险） |
| `tools/confuse_release.crproj` | **发版混淆配置（V0.0.118；V0.0.122 起只管宿主三 DLL）**：ConfuserEx 四件套（anti tamper/constants/ctrl flow/anti ildasm，`renamer` 故意关闭——WPF 绑定/Newtonsoft.Json/反射按名）；模块=CureStation.dll/CimGateway.dll/CureLine.Core.dll（apphost exe 原样）；子模块 `Kaleidoscope.dll` 自 V2.10.12 起由库 Release 构建自动 Obfuscar 混淆（不在此重复列）；由 `tools/build.ps1 -Pack` 自动执行（stage 铺 .NET 8 运行时作 probe），产物 `tools/ConfuserEx/out/`（工具与中间目录已 gitignore，缺失自动镜像下载） |
| `tools/DocShot/` | **文档截图 harness（V0.0.50 重作）**：`run_docshot.ps1` 一键 build 两程序→build harness→组装 runner→起 exe 全自动；**完全后台静默纪律（用户拍板）**——所有窗（含两主窗）`ShowActivated=false`+`ShowInTaskbar=false`+Left/Top=-20000 离屏，绝不抢焦点/不进任务栏/不落用户屏幕；**成品口径=RTB 优先**（`ShotRtb` 按 DPI 缩放渲染视觉树——无 DWM 阴影黑边、与窗口位置无关），PrintWindow 降为兜底（离屏下拍出黑边已被用户目检否决）；镜头名与文档引用全对齐（`cs-workorder-operator/admin.png` 三级视角、`cs-main-idle/flow/dark.png` 三帧；V0.0.115 程序②增 `gw-posting.png` 已进白名单），万象清单校验走 `check_config.py`（`IMG_WHITE` 25 张=程序①18+程序②7、`DEV_ONLY_IMGS`/`CUSTOMER_BANNED`/`REQUIRED_IMGS`/`DOC_TITLES`）+`check_docs.py --pdf`（6 份培训文档标题/配图/客户版禁词/PDF >50KB；内部版断言覆盖各自全部白名单切片图），6 份 md 与 `docs/pdf/` 随 V0.0.124 同步（操作员/客户技术工艺/内部 × 两程序）；**深色帧换装坑**：斜杠 URI `"/Themes/Dark.xaml"` 相对 Application 根（harness=DocShot 组件 404 FATAL）——必须手 Build `pack://…/CureStation;component/Themes/Dark.xaml` 并**按 Source 认出主题槽替换**（盲替 merged[0] 会把主样式字典换没，半坏视觉），`ThemeManager.Current` 私有 setter 反射同步防顶栏按钮文案不符；工单镜头演示数据用种子 `WorkOrderBook` 不落盘（R1 纪律） |

## 构建与验证命令

```powershell
# ★ 一键全链（V0.0.111 起推荐；发布唯一入口；V0.0.123 起接入 ReleaseGuard + integrity.dat）：
#   子模块原生授权核 KxSecurityNative 按配置构建（plain，宿主测试用）→ 子模块按配置构建（Release 自动 Obfuscar 混淆 Kaleidoscope.Security）→
#   Kaleidoscope.UI → 主方案 → 全量测试 →
#   Release 无兜底+库混淆断言（KX_DEV_LICENSE 必须为 0、Kaleidoscope.dll 无 KxSecurityNative.dll/KxNative 明文且公开名保留，
#   且两程序目录带 KxSecurityNative.dll 哈希一致）→（-Pack）ConfuserEx 混淆宿主 DLL →
#   混淆版启动冒烟（harden-release：guard native 覆写 + 生成签名 integrity.dat，验证启动通过）→
#   组装 out 发布包（包内宿主 DLL=混淆产物 + harden-release 加固（guard native + integrity.dat + 校验 PASS）+
#   库混淆断言，禁入 pdb）
powershell -ExecutionPolicy Bypass -File tools\build.ps1                              # Debug 自测
powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Configuration Release -Pack  # 正式发版（自动混淆）
#   -SkipTests 可跳过测试（仅临时确认能编译）；-Version 可指定包名版本（缺省读 CHANGELOG）
#   -NoAntiTamper 混淆降级档（仅冒烟因 anti tamper 冲突失败时用，默认全开）
#   打包强制 Release（Debug 含开发授权兜底，脚本直接拒绝）
#   混淆配置 tools/confuse_release.crproj（anti tamper/constants/ctrl flow/anti ildasm，
#   rename 全局关闭）；ConfuserEx 二进制在 tools/ConfuserEx（gitignore，缺失自动镜像下载）
#   模块口径：CureStation.dll / CimGateway.dll / CureLine.Core.dll（apphost exe 原样）；
#   Kaleidoscope.dll 由子模块 Release 构建自动混淆（V2.10.12 起，不列入 ConfuserEx 模块）

# 全量构建（0 警告 0 错误）
dotnet build CureLine.slnx --nologo
# 全量测试（720/720 全绿，串行，约 30s；含本地 HttpListener 桩 MES 端到端
#   + 模拟链路 VM 全链路用例：按钮→注入→扫触发→POST 内置桩→回写→观测
#   + 授权 18 例——其中真私钥激活链 3 例依赖 tools/LicenseIssuer 私钥，
#   无钥环境自动跳过；Release 配置同样全绿，测试项目随 $(Configuration)
#   引用子模块同配置产物并通过 BuildNativeSecurity/Content 自动带入同配置
#   KxSecurityNative.dll（plain，普通测试无需 integrity.dat），Debug-only 兜底设置
#   在 LicenseTests 里用 #if DEBUG 收口）
#   【V0.0.127】测试输出目录的完整性清单由测试工程 csproj 的 AfterBuild 自动重签
#   （tools/gen_test_integrity.ps1：清单按产物 SHA256 签，构建改哈希即失效；
#    Release 下托管侧独立完整性校验缺清单一律判未激活——签名私钥缺失的机器上
#    Release 测试会红，属预期，Release 测试需在签发机跑）
dotnet test tests/CureLine.Tests/CureLine.Tests.csproj --nologo
# 原生授权核单独构建（授权相关改动后；csproj 的 BuildNativeSecurity 目标会自动调它；
#   真源在子模块 Tools\build-native.ps1，加 -ReleaseGuard 可单独出 guard 版）
powershell -ExecutionPolicy Bypass -File extern\kaleidoscope\Tools\build-native.ps1 -Configuration Debug
# 厂商签发工具（授权相关改动后同步构建；源码链接 LicenseCodec.Full.cs，不依赖 Kaleidoscope.dll；
#   私钥 LicenseSignKey.dat 不进仓库）
dotnet build tools/LicenseIssuer/LicenseIssuer.csproj --nologo
# 子模块改动后（VS MSBuild，net472，原样沿用上游命令；配置要与随后主构建一致）
& "D:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe" `
  "extern/kaleidoscope/Kaleidoscope/Kaleidoscope.csproj" `
  /p:Configuration=Debug /p:Platform=AnyCPU /t:Build /nologo /v:m
# GUI 冒烟：Start-Process 起 exe，确认进程存活 + config/DataBase/log 生成，再 Stop-Process
#   （程序①起 CureStation.exe，看 config/pointtable.json 自愈落盘 + 30 张仓位卡）
# 模拟联调：config.ini [setting] Simulate=1（两程序同名键，无真机跑全流程）——
#   CimGateway（程序②，exe 同名）直起即模拟 8 机台网关；CureStation 直起即 Mock 总线按仓位流转演示
# 发布红线自检（包内 Kaleidoscope.dll 必须为 0；>0 = 混进了 Debug 子模块产物）：
#   PowerShell 读 DLL 字节后按 UTF-16LE 解串搜 KX_DEV_LICENSE（tools/build.ps1 第 6/9 步已内置）
#   + 两程序输出目录与发布包都必须带 KxSecurityNative.dll 且与 native 构建产物哈希一致
#     （tools/build.ps1 第 6/9 步已内置）
#   + Release 的 Kaleidoscope.dll 必须是库自动混淆版：LicenseGate/IsProductionAllowed 公开名在、
#     KxSecurityNative.dll 与 KxNative（ASCII+UTF-16LE 双偏移）明文消失
#     （tools/build.ps1 Test-ObfuscatedSecurity，第 6/9 步已内置）
#   + V0.0.123 起冒烟目录与发布包均经 harden-release 加固：KxSecurityNative.dll 为 guard 版
#     （与 plain 哈希不同）、integrity.dat 存在且 make-integrity.ps1 -Verify PASS、
#     清单含两程序 DLL + CureLine.Core.dll + Kaleidoscope.dll + KxSecurityNative.dll、包内无 pdb
#     （tools/build.ps1 第 8/9 步已内置）
```

## 已知坑（复刻 heritage，改前必读代码注释）

- 网关 DATA 拆包地址算法**无补零**（`R17900+30=R17930`）；空值写 `" "` 占位；
  失败回写 STATUS=2/MSG=NG。MES 侧约定，勿改。
- 统计"明日"只比 `Day` 数（跨月有误差）、L/R 只看第 4 字符——老项目口径，
  保持一致，修了就是行为分叉。
- ~~多机键名跳号（PLCIP2..7,9,10）~~ **V0.0.32 已解除**（用户拍板项目无 PLC、未上线无兼容包袱）：ini 键中性化连续命名 `StationUse`/`StationIp1..8`/`StationPorts`，数据库 `CureLine.db3`（原 PLCdatabase.db3）、表 `cure_record`（原 PLCtable）；现场删旧 db/ini 旧键无害（自愈缺省）。
- **Modbus 底座三语义（P2.1 起生效，全在 `ModbusStationClient` 一处）**：
  ① 地址="剥 R/D 前缀取数字"=Modbus 协议地址（0x0000 起保持寄存器），
  残缺/超 65535 拒收走失败链，绝不误写寄存器 0——**待真机联调确认
  CIM 侧寄存器表与该假设一致**；② 字符串 2 字节/寄存器 big-endian
  （首字节装高位，"NG"→0x4E47）；V0.0.20 起现场字节序校准**零改代码**——
  config.ini `[setting] StringByteOrder=SwapBytes` 翻转（`SwapStringBytes`
  开关 + `SwapPairs` 字节对交换，Pack/Unpack 纯函数本体与单测不动）；
  ③ 分帧 FC03≤125 / FC10≤123 寄存器，网关 DataLength=799 字节必须分块，
  中间块失败整次失败（与老项目整串写同口径，勿加事务）。
- `config/` 目录 kernel32 不会自动建，`App.OnStartup` 已确保；删库不怕，
  `EnsureDatabase` 自建表。
- 老项目第 1 台设备名英文译错（抄第 2 台的），本项目已修正。
- **IO 总线两坑（P1 起生效，② V0.0.41 更新为分组读）**：① DO 写必须"读-改-写"
  单寄存器位，整寄存器覆盖会误伤同寄存器其它仓位的三色灯；② DI/DO 扫描按
  "块×方向"分组共用一帧（`ScanPlanner.BuildScanPlan` 纯函数：同块同方向
  9 点一帧，10 台现场=20 帧/250ms 周期），块状布局地址不连续（32 地址只用
  16 位），**禁用** kaleidoscope 连续 `ReadAllInputs`。
- **多台耦合器现场语义（V0.0.41 起，全在 `BuildMachineTemplate`/`ScanPlanner`
  一处）**：① 一台机台 = 10 列 × 上中下 3 层 = 30 仓位，每列 1 台町洋
  NEMO GFNB-1A3A（1 块 = 16DI+16DO），**IP 现场现值 192.168.1.20~.29 已
  预置为缺省模板**（自愈/批量生成共用；设备名"IO耦合器1~10"）；②
  GFNB 寄存器占位 DI@0x1000(FC04)/DO@0x2000(FC03·FC06) 已对照官方手册
  6.4/6.5 节核实一致（另有位区 FC02/FC05@0x0000 可用但无需）；③ 多台
  生成器设备 **TimeoutMs=300**——多台串行建连 3s/台会拖首轮 30s（真机
  自愈测试用例 34s 的教训），LAN 300ms 快失败快重连；④ "测试连接/测试
  全部"测的是编辑区草稿值（先测再存），结果列表留最近 50 条；⑤ 校验器
  拦跨设备重复 IP:端口与重名；⑥ **热更红线**：两程序所有连接/参数配置
  保存即生效——程序①点表保存→`StartBus` 整换总线（状态机 Attach 流程
  不丢），程序②网关配置保存→`RestartConnections()`（后台 Dispose 旧
  `MultiMachineManager`→`InitMulti` 重建→复用 `ConnectMulti` 后台重连）；
  **程序化重启链路已删**（`RestartApp`/`IsRestarting`/接口方法/Fake 桩/
  语言 key 全清），勿再以"重启生效"为口径加回；⑦ **点表绑定表直编
  （V0.0.45）+ 设备切换回显**：`SelectedDevice` setter 必须联动
  `SyncDeviceEditor`（设备名/IP/高级参数全套回显——此前漏调的 bug 用户
  目检发现；全删设备 null→null 不触发 setter，手动清编辑区）；绑定表
  **行内直改写穿 Raw**（`PointBindingRow` 可编辑属性即 Raw 的门面，
  无编辑面板草稿——`Edit*` 七属性/ApplyBinding/FlushSelectedToRaw 链
  已删勿加回；物理点/语义键唯一冲突由保存前校验统一拦，行内不重复拦）；
  角色/方向下拉的 ItemsSource 用 `x:Static`（DataGridColumn 不在可视
  树，绑 DataContext 无效）；V0.0.46 补手感三件：绑定表必须显式
  `IsReadOnly="False"`（App.xaml 隐式 DataGrid 样式缺省 True=只读展示
  表口径，不显式覆盖则全列改不了点击无反应）；
  角色/方向列=TemplateColumn+**常驻 ComboBox**（单击直接出下拉——
  DataGridComboBoxColumn 的下拉只见于编辑态，缺省单击只选中像"没反
  应"）；文本列单击即编辑（`PointTableWindow` code-behind
  PreviewMouseLeftButtonDown，缺省双击才进编辑）；加删行双边同步 Raw
  集合与行集合；点号列 V0.0.47 起同行内可编辑（原先只读注释称"加删行
  才是正路"但【＋添加行】固定位号 3、走不通——现场换接线本能换 UI 路径；
  列绑 `Bit` 纯序号，X/Y 前缀语义由方向列表达，`BitText` 派生文本已删）。
   ⑧ **点号列"显示 vs 编辑"两口径（V0.0.48）**：显示=按钮行右端"点号显示"
   **单下拉**（用户拍板简单化设计：一个下拉能表达的不拆"进制+勾选+前缀
   下拉"四件套）六形态——`BitDisplayStyle`（`TerminalXY`=端子号 X8/YF
   缺省丝印口径 / `TerminalIQ`=I/Q IEC / `Hex0x` / `Dec` / `Oct` / `Bin`），
   选择即落盘 config.ini [setting] `PointBitStyle`（非法回缺省，Theme 同款
   自愈；程序①专用 UI 键不进 AppConfig）；编辑=模板列 `BitEdit` 当前形态
   裸数字（端子号口径下带本行方向前缀 X/I 或 Y/Q 也能吃，解析失败弹回
   原值）；越界/重复照旧保存前校验统一拦。**Bit 存储恒为十进制 int**，
   状态机/通讯/校验零感知；点号=块内物理端子位（16 位寄存器位号），误改
   =绑错端子静默失灵——三道闸已有（UI 数字弹回/保存校验/StartBus 兜底），
   语义误改属直编固有风险，用户拍板不加保存前确认弹框，靠"测试连接+
   IO 测试窗"现场验证。
- **机台总监塔灯+蜂鸣（V0.0.65 起，全在 `IoPointTableStore`/`SlotCuringMachine`
  /`PointTableViewModel` 一处）**：① 现场口径=全机**一台**四色塔灯（红/黄/绿/
  蓝）+蜂鸣，图纸宿主=第 2 台耦合器 DO 段位 11~15（Y103B~F）；业务键恒
  `(false, BeaconXxx/Buzzer, 0, 0)`（机台级不挂仓位），五角色 `IsMachineLevel`
  判定+校验器强制 Rack/Level 清零，全机只许一套（双套=跨设备语义键重复被
  全场查重拦）；② **模板生成**：`BuildDefaultTemplate(withBeacon)` 五件套落
  **本设备第 1 块** DO 位 11~15（FunctionName=角色文案）；`BuildMachineTemplate
  (beaconDeviceIndex)`：**-2=自动档（缺省，≥2 台挂第 2 台/单台挂唯一台）**、
  -1=不生成、显式序号越界当场抛——批量生成/演示自愈走自动档；点表窗单台
  【生成缺省模板】V0.0.66 起显式传 `withBeacon:true`（单台模板也带塔灯），其余
  既有调用缺省不生成；**与仓位灯同块同帧，ScanPlanner
  零分帧变化**（改塔灯位号需同步 IoBusTests 的"20 帧/周期"断言）；③
  **状态机聚合 `RefreshMachineBeacon`（仅 _sync 锁内）**：优先级红 > 绿 > 黄
  （V0.0.67 黄绿互换，现场口径"没有来料在固化=黄灯待料"）——
  任一仓位 AlarmGrill→红+蜂鸣长鸣；否则任一 Curing/**WaitingGate（等门控
  也算在固化任务中）**→绿（设备运转中）；否则黄常亮（待料待机=无固化任务，
  含全空/Done 放行待取/取完）。**蓝不写**（现场自接）；
  挂点五处=StartCuring 尾/等门控分支/OnTrayLeft 尾/SetGrillAlarm 尾/Pump 尾
  （每拍兜住到点放行+自愈补写）——新增可改变聚合态的转移必须挂点，否则
  塔灯滞后到下一拍；EnsureLamp 逐路去重=稳态零网络写，未绑定塔灯时
  WritePoint 静默 false **零网络成本**（桩 ScriptedPointBus 直录——老用例的
  `Assert.Empty(bus.Writes)` 依赖"聚合态不变=零写"成立，改挂点前先想稳态）；
  ④ **旧点表 Load 自愈补塔灯（V0.0.66，2026-11-06 拍板推翻 V0.0.65"不迁移"）**：
   `IoPointTableStore.EnsureBeaconFive` 在 Load 成功后补光式自愈——只在全表
   **无任何机台级角色**时按自动档补宿主五件套；已有塔灯（成套/手工半套）=
   幂等不动，宿主块 1 DO 位 11~15 被其它角色占用=放弃不补（防补出同位语义键
   撞车拦保存、弄坏现场手工接线表）；**只补内存不落盘**（INI 自愈同款"读时
   回填"语义），点表窗保存时自然落盘；自愈动作进 reasons 供调用方记日志；
   ⑤ IO 测试窗机台级点不进 30 卡网格（Rack>0 过滤原样），顶部
  "机台总监"专条一排灯钮（与仓位卡共用 `DoPointBtnTemplate` 资源），通道
  注册进 _points 零特判；点表窗仓位列机台级显示"机台"。
- 点表布局三键可改现场分叉：`DiStartAddress`/`DoStartAddress`/
  `BlockStrideRegisters`（缺省 0x1000/0x1010/0x20，块 K 线性外推）；
  改动必同步 `PointTableTests` 的地址断言。
- `TryEnsureConnected` 建连是同步等待（最多 `TimeoutMs`=3s），会阻塞
  轮询线程一拍——骨架期可接受，P2 提速再改异步。
- **程序② 主窗业务化语义（V0.0.51 起，全在 `MainWindowViewModel`/`StationPanelViewModel` + `MultiMachineGateway` 观测事件）**：① 统计口径=进程内观测累计、重启清零（对账以日志为准，不落盘不做第二本账）；② MES 状态点只反映最近一次报文结果（不做心跳 ping——无触发时"连通"是假象）；③ 卡片灯四态优先级 Red>Gray(未启用)>Yellow(今日有失败)>Lime/Green——Yellow 是观测增强，通讯语义零改动；④ "未启用"态来自"已配置为不连接本工站"日志关键词（AddLog 内聚判定，中英双语关键词）；⑤ 日志窗全量窗（-1）收**全部机台**日志（旧口径只收无主日志与"全部机台"语义不符、窗恒空——已修正勿回改）；`GetAllCachedLogs` 合并 8 台缓存按行首时间戳排序（格式固定字符串序=时间序）；⑥ 演示触发器仅 Simulate=1（随机台随机接口预置最小 JSON+触发字，走真机同链路），真机零影响勿在生产代码调用；⑦ 新 UI 文案一律走 `Tr()`+词典（本次补 6 接口短名+汇总条共 20 余条）；⑧ XAML 触发器死区坑全中招预防：灯色/点色/消息底色的缺省值全部写进 Style Setter；
⑨ **模拟触发按钮 + 内置模拟 MES 桩（V0.0.52，全在 `MockMesServer`+VM）**：顶栏
「模拟触发」仅 `Simulate=1` 渲染（真机模式 Visibility 折叠、命令也有 `_useSim`
双保险），单击注入一击=预置 JSON+触发字置 1，机台×接口按 `_mockTick` 轮转
（连点 6 下覆盖 6 接口），未连接时代替用户连接（`_simClients` 空且
`ConnectEnabled` 才触发）、连接中忽略；`_simClients` 是 (Id,Client) 元组表
（卡片日志归属要机台号），别退回裸客户端表；**桩接管规则**：`Simulate=1` 且
URL 为空或含占位主机 `192.168.120.129`（=MockMesServer.PlaceholderHost，即
config.sample.ini 缺省样例）才指向内置桩（端口 5012~5021 逐试，全败回 null
退"URL 未配置"失败链），**自配 URL 一律透传**、桩地址只填内存静态值不写
config.ini（网关配置窗保存会 AppConfig.Load 刷回 ini 原值，故
RestartConnections 后要重调 FillPlaceholderUrls）；桩 NG 规则：报文
`RC_NO="NG"` 回 STATUS=2/MSG=NG（演示拒绝→报警窗）；Simulate=1 下 VM 构造
即自动连接（演示开箱即亮）；⑩ **测试静态隔离红线**：直接改写 MesConfig/
AppConfig 静态值的测试类必须挂 TestScope（MesLayerTests 曾因无隔离把
`http://x/30` 泄漏给后续测试，模拟链路用例首当其冲半数概率挂——已补）；模拟
链路用例装配显式清空 6 URL，超时转储带计数+失败原因+Http Error 原文。
- **主窗仓位网格（V0.0.19 起，V0.0.20 加双架分组）**：① 10×3 最小下限
  （`BuildSlots` 的 `Math.Max` 垫底，常量与 `SlotLocationCode` 同源）——
  点表只配 1 架也铺 30 张卡，属展示口径勿当 bug 报；② 集合**行优先**
  （先层后架）是布局契约——乱序会"层"错行，改前先看
  `MainVm_Slots_RowMajorOrder` 用例（注意：双架时平铺 `Slots` 是"整层跨架
  连续"（先层后架），主窗实际渲染走 `RackGroups` 的**组内**行优先，两序不同
  勿混）；③ 卡片主标题=客户库位编码（Date Matrix）——V0.0.20 起走
  `EncodeInRack`（按**架内站号**换算，每台架各自一套 A01~J12），`Encode`
  本体（客户约定锚点）不动，扫码绑定也走架内口径；④ 默认最大化启动 + 卡片
  无固定宽高（拉伸均分），改布局别把固定 Width/Height 加回去；⑤ **双架分组
  契约**（V0.0.20）：全局架号每 10 站切一组（`RackGroupOf`），主窗绑
  `RackGroups`（组标题"N号固化架"+组内 10×3+标题条仅组数>1 显示），外层
  `UniformGrid Rows=GroupCount` 纵向均分；组内卡与平铺 `Slots` 同批实例；
  ⑥ **XAML 触发器死区（V0.0.46 修徽章死文案的血泪）**：Style 触发器想
  改的属性（卡状态胶囊/状态词的 `Text`、副文的 `Visibility`），缺省值
  必须写进 Style Setter——写在元素标签上是**本地值，优先级高于 Style
  触发器**，触发器永远不生效（徽章橙底+写"空闲"的根因：底色 Border
  的 Background 没写本地值所以活了，TextBlock 的 Text 写了所以死）；
  排查口诀："触发器改不动＝找标签上的本地值"。
- **状态机语义五键（P3.1 起，P3.1 补丁加第④条，V0.0.63 加第⑤条，全在 `SlotCuringMachine` 一处）**：
  ① 流程"到位即计时"——托盘 OFF 即回空闲灭灯（中途取件计时作废记日志）；
  ② 计时状态**缺省不持久化**——断电/重启后托盘在架
  的仓位重新计时（宁可重计也不放行没固化够的货）；**策略勾 `PersistMinutes`
  才持久化**（`config/curingstate.json`，状态变化即全量重写，重启按记录续算，
  断电时间计入固化时长；CuringStateStore，删文件即回退重计）；③ 策略热切换：
  新到位仓位开计时现取当前策略（激活即热更）；在制仓位默认按开计时那一刻
  锁定的时长走完，**宿主收口调 `ApplyPolicyHotChange`（V0.0.58）做单向热更
  ——只延不缩**：新解析值比锁定值大才延长并同步重写 curingstate.json，调小
  一律不动（调小立即生效=自动放行没固化够的货，工艺红线；Gate/Done 不参与）；
  持久化恢复也用记录里的锁定时长（热更延长后记录同步更新）；④ WaitingGate
  不落盘——没开计时，重启重走门控；
  ⑤ **光栅报警（V0.0.63 口径，V0.0.64 根治复位时序，客户口径"计时不变，
  报警复位"，写红灯唯一口 `SetGrillAlarm`）**：计时中光栅被挡（人手伸入；
  原始电平按 ⑥ 极性解释）→红灯独亮（黄绿让位）+边沿日志，光栅双全让空
  （GrillClear 与门控同源）→复位（红灯灭黄灯复亮）；`AlarmGrill` 态位比对
  短路防重复边沿刷写；亮/复位都**不动** `StartedAt`（唯一打断计时的仍是
  托盘离开）；
  WaitingGate（本来就在等门控）与 Done（取件伸入正常动作）不报警；到点
  放行时绿灯接替红灯（日志带"报警随放行解除"）；报警态不落盘——重启对齐/
  断电续算恢复按光栅快照重判（人手仍在架内则重新报警），恢复/取件路径红灯
  补写 false 防残留；**卡牌联动（V0.0.67 改口）**：`SlotStatus` 快照带出
  `AlarmGrill` 标志，`RackSlotViewModel.Refresh` 报警标志优先于 Curing 分支
  切 Alarm 口径（红卡+胶囊"占用"）——计时中报警 Phase 仍是 Curing，红灯 DO
  反推分支轮不到（V0.0.63 的"UI 零改动纯反推"口径已废：精确态路线下卡牌
  报警显示不出的根因即缺标志）；单位切换重拼 `RefreshUnitText` 同判标志防
  报警态闪回"计时中"字面。
  **复位双保险（V0.0.64）**：① 边沿路径=让空边沿×快照双确认——总线轮询
  契约（两总线同款）**先整拍换快照再统一发边沿**，边沿处理时 `GrillClear`
  必能看到本边沿新值（V0.0.63 曾"边沿先于快照发出"致真机复位判定恒
  false、红灯挂到到点/取件——已根治，勿回改发边沿顺序）；② 兜底路径=
  Pump 每秒 `AlarmGrill 且快照双让空→立即复位`（边沿错过最迟 1 秒），
  稳态补写巡回含红灯补灭；测试桩 `ScriptedPointBus.SetInput` 是"先快照
  后边沿"，与生产总线顺序（改后）一致，双保险用例已锁。**模拟耦合器
  输入信号的全链路剧本收在 `GrillAlarmSimulationTests`（正/反/现场极性
  三剧本，用户拍板的交付验收用例）**。**复位被拒可见化（V0.0.68）**：报警态中
  让空边沿到达但判定被拒（另一侧光栅仍挡=人手还在架区不复位的客户
  口径）时记边沿日志"复位暂缓、红灯保持（L=挡/空 R=挡/空）"——现场
  报"复位不了"先拿 log grep"光栅"定位：只有报警行无拒绝行=边沿没到/
  版本早于 V0.0.64；有拒绝行=文本直接给哪侧信号没让空；有复位行灯不
  灭=写 DO 失败走 IO 测试窗复测——**拒绝只记边沿（稀疏），Pump 兜底
  不带此日志（每秒会刷屏）**，`GrillSideText` 是文本拼装唯一出口。
  **复位模式二选一（V0.0.69，人工复位/自动复位；V0.0.71 缺省翻转为人工）**：
  Manual（缺省）=人工复位——**边沿与 Pump 兜底双双 Auto 门槛不复位**
  （让空日志统一"人工复位模式待确认，红灯保持"），唯一解除口=
  `ManualResetGrillAlarm(rack,level)`（红灭黄复亮+蜂停+塔灯回绿，日志
  "人工复位确认（L=x R=x）"——`SetGrillAlarm` 加 `manual` 参数），
  `GetAlarmSlots()` 是弹窗清单取数唯一口（层→架升序）；Auto=自动复位（上述
  全部现行为）；模式=构造第 5
  可选参 `Func<GrillAlarmResetMode>? resetModeProvider` **每拍现取**
  （null=恒 Auto，勿缓存——策略切换下一拍生效）；到点放行/取件离开
  路径人工档保留。宿主接线=`MainViewModel.GetActivePolicy()?.GrillResetMode
  ?? Manual`（V0.0.96 起随策略保存/激活，旧 `GrillAlarmResetModeHub` 与 ini
  键已删）+ 弹窗编排
  `GrillAlarmResetCoordinator`（清单差分热更=用户拍板"报警期间新库位
  进窗就见、解除即删行"+弹窗开关小账本，纯 VM 可测）+
  `GrillAlarmResetWindow`（右下角非模态单例；用户 ✕ 记"用户表态"、
  程序化收窗 `SilentClose` 不记）；复位请求事件必须 `Task.Run` 后台调
  状态机（写灯=网络 IO，铁律 2）；`IDialogService` 新增
  ShowGrillAlarmReset/CloseGrillAlarmReset 两方法+FakeCureDialogService 桩。
  **⑥ 光栅信号极性（V0.0.72；V0.0.99 用户现场实测拍板：光栅为常闭）**：
  `GrillSignalPolarity{BlockedOff=遮挡OFF（**缺省**，被挡 OFF/让空 ON）/
  BlockedOn=遮挡ON（常开型光栅）}`；状态机**唯一解释口
  `IsBlocked(raw, polarity)`**（null=不让），门控 `GrillClear`、计时中报警边沿、
  自动/人工复位、重启对齐复核、`GrillSideText` 日志全部经它——**禁止在调用点
  直判 `== true`**（换光栅品牌/反接只改配置，散写会漏改一处就反一半）。
  构造第 7 可选参 `Func<GrillSignalPolarity>? grillPolarityProvider` 每拍现取
  （**null=恒 BlockedOff**，Core/测试缺省同口径）；宿主接线=策略字段
  `CuringPolicy.GrillPolarity`（V0.0.96 起随策略保存/激活，旧
  `GrillSignalPolarityHub` 与 ini 键已删）+ 策略窗画布下方光栅条
  【常开｜常闭】分段按钮（**常闭=BlockedOff 缺省** / 常开=BlockedOn，随策略
  保存、激活后生效；V0.0.74 从参数条勾选框下移改档）；演示
  `MockPointTableBus.GrillPolarityProvider` 跟随同一激活策略（null 缺省=常闭，
  演示剧本电平与状态机同口径，否则勾取反后演示永远不报警/一直报警）。注意主窗
  卡片的 `GrillText` 恒显示**原始电平**（L:ON R:OFF，排障看硬件真值），
  "挡/空"语义只在状态机日志里。**换极性只改策略窗那一处**（或改属性缺省），
  勿在别处散写 `BlockedOn`。
  **⑦ 报警总开关（V0.0.90，用户拍板"关闭则不报警，默认开启"）**：
  `grillAlarmEnabledProvider`（构造第 8 可选参 `Func<bool>?`，边沿/心跳
  每拍现取，null=恒开启=既有行为、Core/测试缺省零改动）——false=整条
  报警链静默：被挡边沿吞掉（零写灯零日志）、StartCuring 开计时复核与
  RestoreFromRecord 续算复核跳过报警、Pump 兜底把已挂的报警当拍解除
  （`SetGrillAlarm` 第三解除来源参数 offNote="报警总开关已关闭"——红灯
  是开关压灭的不是让空的，日志带光栅读数说明人手可能还在架区；manual
  优先）；**重开开关的补报兜底**=Pump 每拍"计时中被挡未报警→补报"
  （关闭期间被挡漏掉的下一拍补上，不等下次光栅边沿）。**门控闸不受
  开关影响**——`GrillGate`（托盘到位要光栅让空才开计时）是工艺防呆，
  报警总开关只关红灯/蜂鸣/复位窗，勿顺带关掉门控。宿主接线=策略字段
  `CuringPolicy.GrillAlarmEnabled`（V0.0.96 起随策略保存/激活，缺省 true；
  旧 `GrillAlarmEnabledHub` 与 ini 键已删）+ 策略窗光栅带
  "光栅报警"滑块开关（ToggleButton 与门控开关同款 GrillSwitch，文字
  "开启/关闭"（V0.0.130 两字化；门控为"禁用/启用"）；光栅条列 7→9 列）。双保险收敛：策略激活→
  `MainViewModel.LoadPolicyBook` 后台 Task.Run 立即调状态机
  `ApplyAlarmSwitch`（红灯当场灭/"报警复位"窗清单即清）+ Pump 尾每拍兜底
  （最迟 1 秒生效；开启态快速路径零动作）。
  **⑧ 上料抑制（V0.0.98；V0.0.99 扩到"完全没扫码"的库位）**：
  `loadPendingProvider`（构造第 9 可选参 `Func<int,int,bool>?`，边沿/心跳每拍
  现取，null=恒不抑制=Core/测试缺省）——true=该库位的**上料流程还没做完**
  （操作员已扫库位码、货还没上完——手和产品会挡住光栅，报了是误报；**连库位码
  都还没扫的托盘也算**——托盘刚放上、手还没离开就挡了光栅）→ 该库位报警链
  **整条静默**（被挡边沿吞掉：零写灯/零日志；StartCuring 开计时复核与
  RestoreFromRecord 续算复核跳过报警；Pump 补报兜底同样跳过）；抑制解除（上料
  确认=二次扫同库位码）后**下一拍按快照补报**（不漏报）。**门控闸不受影响**
  ——`GrillGate`（托盘到位要光栅让空才计时）是工艺防呆，勿顺带关掉。宿主接线=
  `MainViewModel` 的 `loadPendingProvider: (rack,level) =>
  _bindings.IsLoadUnconfirmed(rack,level)`（会话侧真源见扫码绑定语义②）。
  **⑨ 报警终止（V0.0.98）**：`TerminateCuring(rack,level,out curedSeconds)`
  ——报警现场确认后选【终止计时】时把该库位计时停表：Phase 转新增的
  `SlotPhase.Terminated`（黄灯灭、不放绿灯、不再等到点），实际已固化秒数随出参
  返回入库追溯；托盘离开按**实际已固化时长**记账（非计划时长）；终止时刻随
  `CuringSlotRecord.TerminatedAt` 落盘（断电恢复仍是终止态，不续算）。
  **⑩ 续接基线（V0.0.99）**：`resumeBaselineProvider`（构造第 10 可选参
  `Func<int,int,int>?`，托盘到位那一刻现读，null=恒 0=不缩短）=该库位本轮
  "进入前累计已固化分钟"的**最小值**（续接件前段时长）→ 本盘时长 =
  计划 − 基线（下限 1 分钟，累计达标口径：之前 8h + 计划 24h → 本次 16h 即
  放行，累计正好 24h）。宿主接线=扫码会话 `GetResumeBaselineMinutes`（见扫码
  绑定语义②⑨）；开计时日志带"续接：前段已固化 X，本次累计 Y"。

  **光栅五项统一跟随策略（V0.0.96 用户拍板"不要出现某一个不跟随策略"；
  V0.0.127 加第五项"报警延时"）**：
  门控 `GrillGate` / 报警总开关 `GrillAlarmEnabled` / 信号极性 `GrillPolarity`
  / 报警解除 `GrillResetMode` / **报警延时 `GrillAlarmDelaySeconds`（秒，缺省 1.0）**
  全部是 `CuringPolicy` 字段，随策略保存/激活/
  套用整组切换；策略窗只编辑草稿（保存/激活才落库），运行期状态机与主窗
  编排器读激活策略（`MainViewModel.GetActivePolicy`），策略窗 XAML 文案
  统一"随策略保存，激活后生效"。**不再有任何光栅全局 ini 键**——旧
  `[setting] GrillAlarmResetMode` / `GrillSignalPolarity` / `GrillAlarmEnabled`
  三键与其静态中枢类均已删除，勿再加回。

  **⑪ 光栅报警延时（V0.0.127，现场误报反馈）**：被挡**持续**达到阈值才报警
  （0=立即=老行为；Core 独立/测试缺省=0，程序①现场=策略值，缺省 **1.0 秒**=
  行业常规：光栅本体响应 10~30ms、抖动/掠过 0.2~0.5s，监控型光栅防误报常规
  0.5~1s）。状态机口径：`SlotRuntime.GrillBlockedSince` 记遮挡起点（首次观测到
  被挡置位、让空清零、再次被挡重新计时）；边沿与 Pump 两条报警路径统一走
  `GrillAlarmDue`；**门控闸不加延时**（托盘到位要光栅让空才计时是工艺防呆）。
  状态机经 `grillAlarmDelayProvider`（构造末位参数）注入，宿主接
  `GetActivePolicy()?.GrillAlarmDelaySeconds`。策略窗光栅条新增【延时】秒输入
  （0~60，非法回弹），校验器加范围校验（>60s 等于关报警，不许落盘）。
  **V0.0.130 布局恢复单行 9 列（撤回 V0.0.128 两行分组）**：【延时】并入"光栅
  报警"同格；`GrillSwitch`/`GrillSegment` 缩窄（字号 12、内边距 8,5 / 10,5、
  撤分组 MinWidth），`MinWidth=1180` 一行放得下；开关文案两字（门控 禁用/启用、
  报警 关闭/开启），FallbackValue 同步。

  **⑫ 光栅信号监控日志（V0.0.127，与延时同批）**：每次光栅 DI 变化记一条原始
  读数（侧别 + 原始 ON/OFF + 按当前极性的挡/空解释 + 当前双侧摘要）；同仓位
  1 秒内连续变化合并计数（防刷屏，铁律 4）；遮挡开始/恢复让空各记一条并带遮挡
  时长（短暂遮挡明写"未达报警延时阈值，忽略"），报警日志带"遮挡持续 N 秒"
  → 现场看日志即可判定误报根因（物料掠过/对位漂移/线路抖动/真有人）。

  改流程先改 `SlotCuringMachine` 头注释与
  `SlotCuringMachineTests` 断言。
- **权限门禁语义（V0.0.49 三级角色起生效，全在 `OperatorStore` +
  `MainViewModel.Gate` 一处）**：① 账号体系两程序各自独立——程序①
  `operators` 表三级 `OperatorRole`（Operator 操作员 < Admin 管理员 <
  Dev 开发者），主程序 `users` 表 admin/dev，互不相干（分机部署）；
  ② 预置三账号：operator/123456、admin/123456、dev/dev123（App.OnStartup
  三参 `EnsureSeeded`，**播种直写库走私有 `SeedUser`**——`AddUser` 对
  Dev 角色有"不开放创建"边界，会拦预置装配曾致 dev 播不进库，勿再绕回
  AddUser 播种）。**自愈播种语义（V0.0.49 收尾实测定）**：App 每次启动
  都调且幂等无害——先清 level 存 `Level1~4` 文本的旧口径残行（老库会占住
  预置名致 operator/dev 种不进、登录失败；未上线无兼容包袱），再对预置名
  **缺谁补谁**、在册者不动（不覆盖运行期改过的密码——`Seed_` 两用例锁定）；
  上线必改，文档不得记录现场真实密码；
  ③ **防锁死红线（换口径）**：dev 账号**永不可删**（谁删都拒）、密码只有
  dev 本人可改、Dev 角色不开放创建（预置唯一）——系统永远留最高权限钥匙；
  "改级别"功能已删（换角色=删了重建），`SetLevel` 勿再出现；
  ④ 未知/脏 level 文本按操作员兜底（安全侧：错降无害错升危险）；旧库存量
  Level1~4 文本 `FromText` 就地映射（L4→Admin、L1~3→Operator）——纯防老
  测试库崩，勿据此新增"兼容老分级"逻辑；
  ⑤ 门禁矩阵（三级）：工单/日志=登录即可；工艺策略/IO 测试/过账配置/
  演示开关/用户管理/库位绑定管理（V0.0.125）=管理员+；点表配置/扫码枪配置=开发者专属且 **admin
  登录后设置下拉里直接没有这两项**（`ShowPointTableItem` /
  `ShowScannerConfigItem` → XAML DataTrigger 收起项，不是置灰；扫码枪
  配置连未登录/operator 也没有——`ShowScannerConfigItem == Dev`）；演示
  开关收管理员的理由：Mock 边沿会照常驱动状态机与过账链（影响生产数据
  口径）——改门禁只动 `MainViewModel.Gate` 调用处；
  ⑥ **设置整钮禁用=未登录+operator**（`IsSettingsEnabled` → XAML 半透明
  触发器；V0.0.95 未登录也禁用——下拉全是管理功能，置灰比逐项 Gate 拦直观；
  悬停反馈走 `SettingsToolTip` + `ToolTipService.ShowOnDisabled`，禁用态
  点击无响应一概无弹窗）——不是逐项隐藏，勿拆成逐项控制；
  ⑦ **改密双通道（V0.0.93 用户拍板推翻 V0.0.49"登录窗改密面板已删勿加回"）**：
  ① **登录窗"修改密码"**（登录页"记住密码"上方移位后其下、登录钮左侧）——
  改的是**自己的密码**：先验旧密码（`Verify` 拿到本人角色作 actor）→ 两次
  一致 → `PasswordHasher.ValidateNewPassword(new, old)`（≥6 位/不得与旧相同
  ——UI 与 Store 同一口径）→ `SetPassword(user, new, actor=本人角色)`；防锁死
  红线不受影响（dev 密码只有 dev 本人可改——登录窗先验旧密=本人到场）；勾了
  "记住密码"的账号改密后**记忆密文同步换新**（否则下次回填旧密码必登录失败）；
  成功切回登录面板并把新密码填进登录框，`TipIsError=false` 绿条提示。同窗
  面板互斥切换不弹新窗（`IsChangeMode` + XAML 两 StackPanel Visibility 缺省值
  写 Setter 纪律）；View 层四密码框各自 Wire（登录/旧/新/确认），键盘链按
  模式分发（改密模式 Esc=返回登录不关窗）；
  ② **用户管理窗重置**（`AccountManagerWindow`）由 admin/dev **重置他人**
  （免验原密码，立即生效；新密码 ≥6 位）；admin 可重置 operator+admin
  （含自己）、dev 可重置所有人（含自己）；用户管理窗操作方法开头有
  CanXxx 兜底（RelayCommand 直调 Execute 不判灰，程序态调用也拦）+
  Store 层 actor 兜底（AddUser/RemoveUser/SetPassword 全带 actor 参数），
  双层防线勿拆；
  ⑧ 工单窗 Flush 有门禁兜底：级别不够的字段回读盘上原值（防绕过 IsEnabled
  直改 VM 属性越权落盘）；编辑权三档（V0.0.49）：`CanEditDaily` 数量/清零
  （operator+）、`CanEditRoute` 途程、`CanEditProcess` 制程+上传使能
  （admin+）；
  ⑨ **登录窗记忆语义（V0.0.20 对齐 mFormLogin 的保留部分）**——记住密码
  复用 `RunModeSettings`（DPAPI 密文存 config.ini [setting]，SavedUser +
  RememberToken_<账号>，ini 永无明文），用户名一改就跟出该账号记忆（命中
  回填+勾选，未命中清空+取消勾）；登录窗改密成功且该账号有记忆时**同步换新
  密文**（V0.0.93 链路随改密面板回归恢复）；登录成功也保存记忆；用户名下拉=
  在册账号实时表（ListUsers），
  不是登录历史文件；登录密码框双向接线（VM→框回写靠"值不同才走"防互踢），
  键盘链统一在 View 层 PreviewKeyDown（按钮禁用 IsDefault/IsCancel——
  下拉展开时回车/Esc 放行）；`ListUsers` 排序走 case 表达式定权
  （Dev>Admin>Operator——level 现存文本，字母序与权限序不一致，勿改回
  `order by level desc`）；
  ⑩ 顶栏登录态格式="角色短名：账号"（`ShortName`，如"管理员：admin"，
  不带 LEVEL 字样——UI 口径 V0.0.20 二轮定）；登录窗下拉
  编辑框/下拉项/密码框三处文本左缘对齐是 UI 契约（V0.0.50 实测重定）：
  **编辑框文本左缘=FreshCombo 模板 `PART_EditableTextBox` Margin 8 定标**——
  ComboBox 上挂 Padding 无效（现行模板无 Padding 消费点，旧"左 17"口径已
  失效勿回写）；**下拉项直接继承 App.xaml 隐式 ComboBoxItem Padding 8,4**
  （Popup 边框1+Padding2+Item8=11 与编辑框同线；登录窗本地
  ItemContainerStyle Padding=19 覆盖已删，那是旧模板的左拉补丁，方向相反
  曾致下拉项文本右偏约 13px）；密码框对齐契约不变且动输入框内边距须
  放大截图核对——`FreshPwdInput` Padding 左 3
  是实机像素定标值（PasswordBox 内部渲染无 TextBoxView 内缩，同抄
  FreshInput 的 6 会让密码首字符偏右约 3 逻辑 px，V0.0.30 校准）；
  顶栏连接**短词+悬停全文**两段口径（V0.0.37 推翻"全文不截断"——用户
  目检拍板顶栏抓重点，长文堆栏面挤爆还截不完整）："ConnectionText"=短词
  （`DeriveConnectionShort` 派生：起停/配置/演示态原样，连通="已连接"，
  部分台在线保"N/M 台已连"，全断/一目连接错误的全文="未连接"）；
  `ConnectionDetailText`=详情全文（总线摘要/设备错误串）只走悬停
  ToolTip——错误长文永远不写回顶栏文本，勿再回滚全文字口径。
  ⑪ **登录空闲自动退出（V0.0.93，全在 `Core/Security/IdleLogoutMonitor`
  + `MainViewModel.OnIdleLogout`/`MainWindow` ctor 打点三处）**：登录后
  连续无键鼠操作达 `[setting] AutoLogoutMinutes`（缺省 15，0/负/非法=不
  启用；ctor 读一次缓存，改 ini 重启生效）→ 静默登出（**不弹框**——超时
  即人已离岗；日志一行 + 顶栏回"未登录" + 门禁三件通知对称收回）。接线
  三件：打点=MainWindow ctor 挂 **进程级** `InputManager.PreProcessInput`
  （主窗/弹窗/菜单的鼠标键盘都算活动，纯内存打点）；驱动=`_refreshTimer`
  500ms 拍顺带 `Tick()`；上限 provider 每拍现取（先例 resetModeProvider）。
  **基线契约**：登录成功即 `NotifyActivity()`（开程序晾久了才登录若沿用
  开程序基线，登录后下一拍就"超时"）；触发后基线重置防连发。监视器测试
  经 VM ctor 可选参注入假时钟（DispatcherTimer 测试态不走泵，Tick 手动调）。
- **策略窗时间单位语义（V0.0.53 起，V0.0.56 删秒档+主窗联动，真源在
  `DurationUnit`（src/CureStation/ViewModels/DurationUnit.cs）+ 两 VM 各自
  消费）**：① 页面可切 **时/分**（秒档已删——用户拍板没有秒级的固化；
  `PolicyTimeUnit` 枚举 Hours=0/Minutes=1；**缺省单位=时（V0.0.84，2026-11-09
  用户拍板）**：缺键/空值/非法值/存量 ini "Seconds"（档已删）开机一律自愈回
  Hours，现场显式写 Minutes 读盘为准不受缺省影响），**仅显示/输入口径**——
  `CuringPolicy` 的 int 分钟
  存储、状态机计时、断电续算、过账时间单位一律不动；
  ② **策略窗↔主窗联动（用户拍板）**：策略窗 `TimeUnit` setter 唯一写点 →
  `DurationUnit.Change()` 落盘记忆 + 广播 `Changed` → 主窗 MainViewModel 订阅
  → 全部卡片 `RefreshUnitText()`（数值/进度不动只换字面，状态词"剩X"用
  `_lastCuring` 缓存重拼）+ 统计条"⚡码·剩X"重拼——**不等 500ms 拍**；重开
  策略窗/主窗走 `LoadFromIni()` 重读（盘上为准）。勿回滚成"两窗各读各的"；
  ③ **小时口径（"智能省略零段"）**：产物在 `DurationUnit.Text`（整串：
  "2小时0分"→"2小时"、"1小时28分"、"0小时47分"→"47分"（0 段
  省略）、0 兜底"0分"）与 `DurationUnit.SplitBig`（卡片大数字四段交替：
  数字段 26 号、单位字"小时/分"11 号=与"分"后缀同规格——V0.0.56 二轮用户
  拍板；第二段组仅 >1 小时有值，卡内显隐走 `RemainHasTail`）；分钟口径保持
  旧显示（大数字纯数字+"分"后缀、副文"N 分"）；卡片文本
  `RemainNum1/RemainUnit1/RemainNum2/RemainUnit2/RemainHasTail/TotalDisplay`
  只换字面，`RemainMin/TotalMin/ProgressPct` 恒分钟数值（勿把小时数写进数值属性）；
  ④ 切换时策略窗编辑区/仓位行文本按"旧单位解析→分钟→新单位格式化"重写
  （`0.####` 精度整分钟无损往返，`TryParseDisplay` 支持小数、AwayFromZero
  四舍五入到整分钟）；画布数字/ToolTip、浮层摘要、图例四档、Expander 标题
  全走 VM 派生属性，勿在 XAML 写死时间文案；
  ⑤ **架号/层号恒十进制解析**（`ParseIndexOrError`，不走单位换算——否则小时
  模式下架号 3 被当 180 分钟绑错仓位，V0.0.53 实测坑）；
  ⑥ 选择记忆 `[setting] PolicyTimeUnit`（程序①专用 UI 键，**缺省=时**（V0.0.84
   2026-11-09 拍板），非法回缺省 Hours，
  与 PointBitStyle 同款自愈）；**文本拼装全收 UI 层**：Core `SlotStatus`
  已无 `StateText`、`SlotStatistics.NextClose` 返回最小项不给全文——加显示
  场景勿回 Core 拼带单位的串；
  ⑥a **状态机日志时长文本也跟随单位（V0.0.61）**：`SlotCuringMachine` 照
  `clock`/`log` 同款注入新增 `durationText` 可选参数（缺省 null="X 分钟"
  老口径——Core 依旧零单位态），宿主主窗注入 `DurationUnit.LogText`——
  小时口径"开始固化计时 2小时"/"共 2小时"/续算"剩 47分"，分钟口径保持
  "X 分钟"老字样（历史日志观感零变化）；日志是边沿即时文本，切单位
  不重打历史行；`LogText` 纯函数后台线程安全，勿让 Core 反过来读 ini 单位；
  ⑦ **窄卡缩放（V0.0.56 三轮，用户拍板"等比缩放"）**：卡片大数字行与副文
  行各外包 `Viewbox`（`Stretch=Uniform`+`StretchDirection=DownOnly`）——
  宽度够原样 26/11 号、不够整行等比缩；勿改成缩字号/换行方案（已否决）。
- **策略窗关窗链（V0.0.53 修，勿回退）**：保存/激活/套用成功 → VM
  `CloseDialog=true` + `RequestClose(true)` → View（`CuringPolicyWindow`
  订阅 DataContextChanged）设 `DialogResult=true` 关窗 → 主窗刷新激活策略并
  提示"已保存"。**缺这条链时窗口不关、ShowDialog 恒 false、主窗不刷新不提示，
  用户会误判"添加策略没保存"**（V0.0.53 用户实测反馈的根因）；失败路径不发
  RequestClose。落盘走 `TrySave`（异常弹可见原因），且先落盘成功才
  `ApplyDraftToSelected`（写盘失败不污染内存策略）。
- **策略预置/套用语义（V0.0.20 三轮起；V0.0.57 用户拍板「自定义恒显 +
  开窗即显生效策略」；V0.0.130 底部按钮恢复直给布局，全在 `CuringPolicy.IsPreset`
  + `CuringPolicyViewModel`）**：① **「自定义」恒存在**（唯一系统缺省策略）：
  删除一律拦（弹提示给出路）+ 载入库缺它时自愈补回（缺省 24 小时=1440 分钟插队首，
  与 BuildDefaultBook 同口径；只补内存，保存时自然落盘）——预置模板有
  缺省落点、激活名失效时 ResolveActive 兜底回它，程控不停摆；② 预置策略
  （IsPreset=true，出厂模板）可选中查看/编辑，但保存/激活/删除一律 VM 层
  拦下——唯一出口底部单按钮【套用为自定义策略（保存并激活）】
  （`ApplyToCustomCommand`/`ApplyToCustom`，V0.0.130）：目标**固定「自定义」**，
  编辑内容**整体替换**写入「自定义」（不残留旧覆盖行）并**激活它**
  （`ActiveName = "自定义"`，执行完 CloseDialog + RequestClose）；已删
  `ApplyTargets`/`ApplyTargetName`/`SyncApplyTargets`/`ApplyTemplateCommand`/
  `ApplyTemplate` 与 XAML 套用目标下拉（V0.0.57 的可选目标/用户自建落点已撤回，
  勿加回）；③ 非预置策略可自由【激活并生效】任意一条；**改名跟随**：
  仅保存被改名的策略恰是当前生效策略时，激活名同步
  换新名（否则激活名悬挂、重启 ResolveActive 兜底回缺省 24 小时，现场时长
  凭空变）；④ 打开窗口缺省选中当前生效策略（ResolveActive），列表项
  "生效中"徽标=本项名==`ActiveName`（INPC 属性 + XAML MultiBinding +
  `StringEqualsConverter` 比对——Core 模型不背 UI 态）；⑤ 老版本 JSON 无
  IsPreset 字段反序列化 false=全按自定义，兼容零迁移；⑥ 保存链=先改副本：
  BuildDraftFromEditor 产草稿→**草稿替换选中项进库校验**→过了才
  ApplyDraftToSelected+落盘（改名撞车不污染原对象，对齐 AgingTestSystem
  大扫荡教训）；⑦ 可视化画布（**V0.0.43 起是主编辑区，"点格子直接改"；
  V0.0.44 起策略编辑面板与每仓位覆盖行表整体删除**——职能全被画布+浮层
  替代，三项参数（名/全局/门控；断电续算 V0.0.129 起恒生效已无开关）收一行参数条、每层覆盖折叠进
  左列，`AddSlotRow/RemoveSlotRow/SelectedSlotRow` 链已删勿加回，
  `SlotRows` 集合保留=画布写值的数据模型；**清除覆盖=ClearSelectionOverride
  （删行恢复跟随层/全局，设了能删闭环）**；**格子定尺寸 64×58 +
  ItemsControl 定宽 PreviewGridWidth=列数×68（VM 属性）——尺寸不随窗口/
  文字浮动，想调改 Border Width/Height 与 68 步进配套改）**：
  SlotPreviewItems=RackCount×LevelCount 格（与主窗网格同源，DialogService
  从点表算最大架/层传入，下限 10×3），编辑任一时长 RebuildPreview 实时反映；
  格色三态：普通=时长四档（绿<60/黄/橙/红≥180）、**特殊=主题蓝 Accent**
  （IsSpecial 按 SlotMinutes 覆盖字典**存在性真识别**，非数值推断——覆盖值
  恰好等于层/全局时仍算特殊）、选中=FgStrong 描边（与特殊蓝并存）。
  画布交互：**左键单击=选格浮层输时长、左键拖框=框选（橡皮筋透明只描边、
  Ctrl 叠加）、Ctrl+单击=加选/减选、点空白/Esc=清选择、中键拖动=平移
  （左键已让给选择）、滚轮缩放、双击空白复位（格子上双击不复位）、
  右键适应图像**。
  选择真源=VM `_selectedKeys` 键集合（格子对象每次 RebuildPreview 全新
  重建引用，选中态按键恢复——勿依赖 item.IsSelected 自身）；浮层应用=
  `ApplySelectionCommand` 逐格写 SlotRows（有则改无则增）→ 行通知自动
  重建；**全选应用=改全局（V0.0.55 用户反馈）**：选中格铺满画布（架×层
  一个不少）时【应用】升格为设全局时长——同步编辑区全局框 + 清空仓位/层
  覆盖（"每格同值"语义上就是全局，否则 30 条冗余覆盖把值盖住、全局框停
  旧值看着"不同步"）；非全选照旧写仓位覆盖行、全局不动（用例锁定
  `PolicyVm_CanvasApplySelectAll_PromotesToGlobal` 等 3 例）；
  浮层焦点必须 `Dispatcher.BeginInvoke`（鼠标 up 内同步 Focus 被
  WPF 点击聚焦覆盖）。缩放/平移/命中矩形在 View 层（TransformToVisual
  宽高乘 scale），业务零耦合（CuringPolicyWindow.xaml.cs）；
  ⑧ **保存即三重热更反馈（V0.0.58，收口在 `MainViewModel.LoadPolicyBook`）**：
  保存返回 true → 主窗重读策略库 → ① 顶栏 `PolicyText` 带全局时长
  （"策略：自定义 · 全局1440分"（小时口径"全局24小时"），随显示单位换口径——`RefreshPolicyText`
  是 LoadPolicyBook 与 OnDisplayUnitChanged 双入口，勿再散写）；
  ② `SlotCuringMachine.ApplyPolicyHotChange` 在制单向上调（状态机四键③）；
  ③ 空闲卡"计划 X"预览下一拍（≤500ms）立见新值（`RackSlotViewModel.PlanText`，
  仅 Idle 有值、策略未知="计划 —"，非空闲态不给——托盘在架/灯在亮有各自
  副文或无计划语义）。此前"改全局时长主界面没更新"的观感根因=②不可行
  （在制调小=放行未固化货，工艺红线）+①③缺反馈，勿回退顶栏纯名字口径。
- **IO 通讯测试窗语义（V0.0.20 三轮，全在 `IoTestViewModel`）**：① 通道
  清单完全来自点表（Role≠Reserved、架层>0），仓位卡补占位保持三格齐整
  （Exists=false 不响应点击）——**换项目零代码**，勿写死通道表；② 共享
  主窗 `IPointTableBus`（不另建 TCP），WritePoint 一律 Task.Run 后台
  （内部 TCP IO，UI 线程禁网络铁律），失败灯弹回快照真值不误导；③ 一键
  遍历=500ms/路跑马灯（只动本拍两路，同寄存器其它位靠总线 RMW 保位），
  停止自动全 DO 关闭；④ 总线 Error/ConnectionChanged 后台线程触发——
  订阅处立即 UiInvoke 封送，**窗口 Closed 必须 Detach()**（停计时器/
  停遍历/退订，防悬挂订阅）。
- **单线过账语义（P3.2 后半起生效，全在 `CuringMesPoster`/`CuringMesOptions`
  一处）**：① 触发映射=老项目命令字——托盘到位=进站（API0030 I）、托盘
  离开=出站链（先 API0027 外层数组后 API0030 O）、出站被接受（STATUS=1）
  →已生产+1（0027 失败只报警不挡累计）；② **只发真实边沿**——重启对齐
  （AlignFromSnapshot）不发三事件，防 MES 重复过账；③ 失败只记日志+顶栏
  状态，**不弹窗不重传**（老项目写机台报警位+弹窗，差异已登记）；④ 门槛
  双保险=开关开+URL 非空，关时不产生网络请求；⑤ **锁内事件红线**：状态机
  三事件在 _sync 锁内触发，处理器禁止同步回调状态机公共方法（重入死锁），
  只做轻量投递；⑥ 物料上传（API0032）按**按钮工位**取槽（不走全局配置
  Side——自动进/出站才用配置工位）；⑦ WaitingGate 离开在 Arrive 口径下补
  出站（固化 0 秒，有进必有出），Start 口径没发进站则出站也不发；**Terminated
  （报警终止）离架=与"计时中取件"同口径**（`PostAbortOut` 控制，V0.0.100
  补漏——此前 Terminated 落 `_` 恒不发，进站已报却永不报出站）；⑧ BC_NO=
  工单批次物料条码（批次级过账），板级产品 ID 上报走程序②整线网关（架构
  差异已登记）；⑨ **双架工位映射**（V0.0.20）：自动进/出站按全局架号查
  `[CuringMes] RackSides`（"11-20:L" 架号段:工位，非法段忽略，空=全用
  Side），`MAC_NO/MAC_LOC_NO` 随工位取（L 工位可选 `MacNo_L/MacLocNo_L`，
  留空回落主值）；解析走 `SideOfRack` 使用时现算不缓存（配置窗保存是 new
  实例直赋属性的路径，缓存会漏更新）。改口径先改 `CuringMesPoster` 头注释
  与 `CuringMesPosterTests` 断言；配置键名勿改（现场已按样例部署）；
  ⑩ **双工位开关（V0.0.38，现场实拍无双工位→缺省关）**：`[CuringMes]
  DualSide` 0=单工位——`SideOfRack` 恒回 Side（RackSides 残留配置也忽略，
  防把唯一工单引到空 L 槽）、工单窗只显 Side 侧一套面板且文案全去 R/L
  字样、R/L 子标题随 `ShowPanelHeaders` 隐藏（V0.0.93 单列两卡重排——
  **视图↔槽映射恒定** R↔Right/L↔Left，Sync/Flush 不判开关——隐藏
  侧数据原样往返）、顶栏过账文本不带工位字样；1=老双架双面板口径全量
  回归（映射+Mac*_L+R/L 两枚上传钮）。过账配置窗勾选（管理员+/热生效）。
  **主窗底部工单带同口径（V0.0.47 补齐——V0.0.38 漏网）**：双工位 R/L 两卡并排
  （`WoCardColumns`=2）；单工位只显 Side 侧一张卡（`ShowWoCardR/L`，列数=1 独占
  整宽）+ 去"R/L 工位·"字样、隐藏卡数据照常刷新；顶栏文案与工单带显隐统一走
  `MainViewModel.ApplyPostOptions`（ctor + 配置窗热更唯一出口，勿再散写两份）；
  ⑪ **"过账工位"下拉仅双工位勾选时显示**（V0.0.42，用户拍板：单工位常显
  R/L 选择易误会要配双工位）——隐藏但 `EditSide` 照常 Sync/Flush，ini
  `[CuringMes] Side` 缺省 R 原样往返、`SideOfRack` 语义不变，勿把该属性
  当死代码删。
- **扫码绑定语义（P3.3 起生效，全在 `SlotBindingSession`/`SlotLiveStateStore`/
  `ScannerBarcodeService` 一处）**：① **扫码枪双模式（V0.0.78 起 TCP 现役）**——
  现场枪为 SH-5000-GHD（自动连续读码）：**TCP 方式**=枪串口接 Eport E10 型
  DTU（串口转以太网，DTU socket 已配 TCP-SERVER/8899/Rout=uart 落 NVRAM；
  改前是遗留死 TCP-CLIENT 169.254.254.96:8888），上位机复用子模块
  `ScannerTcpService` 作 TCP 客户端连入按行收码（CR/LF/CRLF 兼容，实测
  "条码+CR"毫秒级零丢失）；**串口方式（替代接线）**=枪经"网口转 USB 转接线"
  直插工控机成虚拟串口，复用 `ScannerService`（WMI 找口/3 秒心跳/静默重连，
  `ScanConfig.Mode="Serial"` 必须写死——子模块缺省 Tcp）。**TCP 触发指令红线**：
  `ScannerBarcodeService` 必须显式取 `ScannerOptions.NormTriggerCommand`
  （缺省空串=连上不发），**绝不能落子模块 `ScanConfig` 缺省 "LON"**（基恩士
  口径；透传枪收到任何指令都被 DTU 当串口数据写进枪可能干扰读码）；
  旧 UDP 推送已弃用（DTU 断电重启不恢复、可靠性差——勿回退）；
  ② **三段式会话（V0.0.98 用户拍板改）**：扫库位码（`SlotLocationCode.TryDecode`
  严格 A01~J12）= **开始该库位上料**（清该库位上一轮产品绑定并落盘）→ 逐个
  扫产品码 = **追加**进该库位产品清单（**一个库位可放多个产品**；同库位重复
  扫同一 SN 不重复入库，只提示）→ **再扫一次同一个库位码 = 上料结束**
   （`LoadConfirmed=true`，抛 `LoadConfirmed` 边沿）；
   `SlotBindingRecord.ProductCodes` 是产品清单（旧版单值 `productCode` 落盘件
   读时**一次性迁进**清单，迁移后盘上即新格式——不是并存的第二套口径）；
   **上料未完成确认 = 该库位不报光栅报警**（见状态机语义⑧"上料抑制"，
   `IsLoadUnconfirmed` 是唯一查询口——V0.0.99 起**连库位码都没扫**的托盘也算：
   现场刚放托盘、手还没离开就挡了光栅，属正常动作，不是异常）；
   ③ **没有超时**（V0.0.99 用户拍板："二次扫库位码就代表绑定结束，按这个逻辑
   判断就好"）——`[Scanner] SessionTimeoutSeconds` 键/配置窗字段/样例 ini/
   文档/测试**全落点已删**，勿再加回；【取消】按钮仍在（放弃本次待绑）；
   扫错码 3 秒浮层提示且**不改变会话阶段**；
   ③a **防呆（V0.0.99）**：上个库位的绑定流程还没结束就扫了**别的库位码** →
   **拦截**（`LocationFlowNotFinished`，不再自动切换）——两个库位的上料流程同时
   悬着，操作员自己也说不清刚才那盘扫码算不算数；宿主弹窗提示"A01 绑定未结束，
   请再扫一次 A01 结束绑定"（`ScanNoticeWindow`，纯告知一个"知道了"按钮）；
  ④ **取件作废**：状态机 `TrayLeft` 边沿调 `Remove` 清该库位绑定，落盘/刷新
  一律 `UiInvoke` 回 UI（状态机锁内禁 IO；重启对齐 `AlignFromSnapshot` 不发
  `TrayLeft`，故重启不会清在架绑定）；⑤ **未绑定只提示不拦截**（客户口径）：
   统计条扫码胶囊红实底白字"⚠ N 个在架托盘未绑产品" + 卡片库位码正下方红字"未绑定"；**卡片只显示"已绑 N 件"
   （V0.0.98 用户拍板：一个库位可能有十几个产品，卡片上显示单个 SN 根本显示不
   下——V0.0.80~V0.0.86 的 SN 显示整块退役：动态行数区 1~4 行分档 / 摘要「头6+…
   +尾10」/ 小屏自适应降档（`SnMaxRowsForCardHeight` + `UpdateSnCardHeight` +
   主窗卡高实测钩子）全部删除，只剩单行固定高 16 的"已绑 N 件"行，mid 补偿两档
   （行可见=20 / 隐藏=0，属性 `BindingRowMargin`）——完整 SN 与固化时长去【追溯】
   报表查）**；日志只记新出现的边沿，固化/过账流程零依赖绑定簿；
   **扫码引导胶囊（V0.0.120 醒目化，主窗统计行中间）**：`MainViewModel.ScanState`
   四态单口径（`RefreshScanState` 唯一写点，与文案分支一一对应，XAML 单触发器
   互斥值无动画叠加竞态）——`Off` 灰弱（白/玻璃底灰字：未启用/未配置/未连接，
   不呼吸）· `Wait` 蓝实底白字（已连接待扫库位码，2.2s 柔呼吸）· `Product`
   黄实底深字（已扫库位待产品码，2.2s 柔呼吸，右侧出【取消】）· `Warn` 红实底
   白字（在架托盘未绑，1.0s 快呼吸）；图标 `Geo.Scanner` 描边+文字 13px SemiBold，
   前景色经 `Border.Tag` 传 Brush；实底六键 `Brush.ScanPillWaitBg/Fg`、
   `Brush.ScanPillProductBg/Fg`、`Brush.ScanPillWarnBg/Fg`（Light/Dark 同名异值）。
   ⑤b **放回再加工产品（V0.0.99 建，V0.0.125 收窄原库位禁回）三道闸 + 口径确认**：中途取出的产品再加工完
   放回时——① **原库位本轮未结束才禁放回原库位**（`ReturnToOriginBlocked`：判据 `originSlotBusyProvider` = 状态机 `IsSlotCuringRunActive`，只有原库位 **Curing/Done/Terminated**〔已开计时且托盘未离开〕才拦——同一盘固化时长必须统一；**原库位已离架空闲 / 新一轮 WaitingGate（托盘刚放上未开计时）时允许同一产品放回原库位**，按新库位口径走下面的口径弹窗，`SlotReloadPrompt.IsOriginLocation` 供文案改口"原库位上一轮已结束，本次仍放回库位 X"。**不要再改回"终身禁回原库位"**：待放回台账只在绑定成功 `AddBound` 后才清，放回原库位若在 ① 就先拦，永远到不了 `AddBound` → 死锁〔现场"拿出后怎么也无法重复放入该库位"的根因〕；`IsSlotOccupied` 含 WaitingGate **只用于** `SlotOccupiedBlocked`/整盘清空禁止，不可拿去当原库位禁回判据——正常放回时托盘已先放到原库位〔WaitingGate〕，会永远误拦）；
   ② **禁往在制
   库位加新产品**（`SlotOccupiedBlocked`：`SlotCuringMachine.IsSlotOccupied`
   判"托盘在架且已进入固化流程"——同一库位产品的固化时间必须统一）；③ **禁混装**
   （`CureBasisConflict`：口径由**第一个**产品定档，后来者口径不同即拦截）；
   ⑤b（续）：放回时（新库位或已空闲的原库位）`resumeDecider` 弹窗问固化时长口径——【接着之前固化继续】
   （累计达标：之前已固化 8h + 计划 24h → 本盘再固化 16h 即放行，累计 = 计划）
   /【完全重新开始】（前段作废）/【取消】（不绑定，**V0.0.100 起单独归类
   `ReloadCancelled` 走 3 秒轻浮层确认**——不是红线拦截，勿弹"扫码被拦截"
   窗；三道闸四个拦截 Kind 才走 ShowScanNotice）；库位本轮时长取各续接件
   前段时长的**最小值**（宁多勿少：库里每件产品的累计固化都 ≥ 计划时长），由
   `SlotCuringMachine.resumeBaselineProvider` 在托盘到位那一刻现读；取出台账
   真源=追溯库内存索引（`SlotProductTraceStore.TryGetTakeOut`，启动时后台装载，
   UI 线程零 DB IO）。
  ⑤c **人工解绑（V0.0.125，管理员+ 设置 ▾ →【库位绑定】；分两类，不做万能删绑）**：
   ① **库位绑定**：`SlotBindingSession.RemoveProduct(rack,level,sn)` 逐件移除误扫件
   （**任何状态含在制都允许**；只清运行期绑定 + `ResumePriorMinutes` 该键 + 重算
   `CureBasis`〔剩续接=Resume/剩其他=Fresh〕，移空删整条记录；等待该库位时删空回等
   库位码）；`ClearSlot(rack,level)` 整盘清空（**在制库位禁止**——按
   `slotOccupiedProvider` = 状态机 `IsSlotOccupied`〔含 WaitingGate/Curing/Done/
   Terminated〕为真 → `SlotUnbindResult.BlockedOccupied`；空闲才清；在制只能用
   RemoveProduct 逐件纠正，防整盘清空绕过"同库位固化时间统一"红线）；两方法均
   `Persist` + `Changed` + 解绑日志；`IsSlotOccupiedByMachine` 供窗内显示在制/清空
   置灰；② **待放回履历**：`SlotProductTraceStore.DismissTakeOut(sn)` 把该 SN 的
   "中途取出"历史行盖 `takeout_dismissed=1`（**不删历史行**，报表仍可查）并移出内存
   台账；`LoadTakeOutIndex` 过滤 `COALESCE(t.takeout_dismissed,0)=0`（重启不再入账）；
   `EnsureSchema` 老库缺列自动 ALTER 补列（缺省 0）；解除后该 SN 按全新件处理
   （可回原库位、不弹口径窗），以后重新上料再被中途取出时新记录缺省 0 会重新入账；
   宿主入口 `MainViewModel.OpenSlotBindingCommand` → `Gate(OperatorRole.Admin,"库位绑定管理")`
   → `IDialogService.ShowSlotBinding(session,trace)`；窗 `SlotBindingWindow` +
   `SlotBindingViewModel`（两页签：库位绑定卡片列表〔在制置灰/逐件移除/清空〕、
   待放回 DataGrid〔解除〕；Confirm 二次确认 + `DismissTakeOut` 的 DB 写走
   `Task.Run` + `UiInvoke`〔铁律 2〕）；**解绑只清运行期绑定/台账，不动状态机相位/
   计时/计划、不删追溯历史行**，每次操作落日志（session log 与 `LocalLogService`）；
   窗口内操作经 `Changed` 即时刷主窗卡片/胶囊（`OpenSlotBinding` 关窗后再兜底刷一次）；
   不要提供"直接改 `slot_live_state` / 删追溯行"的旁路；
   ⑥ 线程：`ScannerBarcodeService.Start/Dispose`
  必须后台调（Dispose 最坏等心跳线程 3 秒），两个事件在子模块后台线程触发、
  订阅方必须封送；⑦ 配置两桶按方式生效（V0.0.78）：Tcp 方式=`TcpIp` 非空即
  目标（`TcpPort` 有 8899 兜底；**TcpIp 代码缺省=现场预置值
  `ScannerOptions.FieldTcpIp`，ini 空值/缺键在 ReadStr 层自愈回预置——
  无"持久未配置"态，想不连 TCP=切 Serial 或关 Enabled**）；**Enabled
  代码缺省也=1（V0.0.81 收口，2026-11-07 复盘补丁实测二次踩"未启用"坑后
  翻转：部署目录重建/新构建覆盖部署后开箱即连，不再手工点一次配置窗保存；
  显式 Enabled=0=唯一关闭口）；且启动装配 `InitScanner` 先调
  `ScannerOptions.EnsureDefaultsPersisted()`——[Scanner] 节缺的键按出厂缺省
  字面回填 ini（幂等，已写键一律不碰），文件所见即程序所得**；Serial 方式=
  `PortName` 固定口优先，留空则
  `DeviceKeyword` WMI 找口；**当前方式**目标为空=不启动（Enabled=0 同理，
  `HasPortTarget` 模式感知），且**启动装配与保存热换的"不启动"分支沿记一行
  跳过原因日志（2026-11-07 补，`ScannerOptions.SkipReasonText` 唯一文案源、
  服务 Start 拦截同串）——此前 Enabled=0 启动完全静默，现场"胶囊=未启用 +
  日志无提示"排障无头**；**非当前方式**的桶不拦校验、原样落盘（切回方式
  时保留各自上次配置，数值坏也有 Norm* 兜底），程序其余功能零影响；
  ⑧ 绑定簿是**生产追溯数据**（重启保留，现场可打开核对），不是配置——
  `slot_live_state` 的绑定组只回到"全部未绑定"，不影响程控；
  ⑧b **启动恢复竞态闸与起点自愈（V0.0.130，现场 V0.0.129 仍从 24h 倒计时的根因）**：
  `ModbusPointTableBus.PollOnce` 首轮扫描先 `ConnectionChanged(true)` 再同拍发
  `PointChanged` 托盘在架边沿；恢复任务未读完库时前者对齐延后、后者却被
  `OnTrayArrived` 当新到位从 24h 重计并覆盖 `slot_live_state.curing_started_at`
  ——`SlotCuringMachine` 新增 `_restorePending`（未就绪吞托盘边沿）/
  `TryRestoreFromProvider`（恢复就绪但启动对齐时快照尚无该托盘的首次边沿按恢复
  记录续算）/`_restoreSettled`（本进程已处理库位离开再到位走新计时，不复活旧
  记录），勿回退；已迁移库若被 V0.0.129 写脏：`RestoreOnStartup` 在
  `IsMigrated() && !IsStartFixed()` 时走 `RepairMigratedStartsFromTrace`——Curing
  行起点取追溯（未结束行真实开计时/最早 bound_at 兜底）与库行起点的较早者、绑定组
  写空补齐、缺行补插（`app_meta` 键 `slot_live_state_start_fix_v1`，只做一次）；
  现场口径：**按入库/绑定（到位）时间倒推剩余时长**；回归用例锁在
  `SlotCuringMachineTests` 3 例 + `SlotLiveStateCoordinatorTests.RestoreOnStartup_RepairsPollutedStartFromTrace`；
  ⑨ **配置窗（V0.0.77 建，V0.0.78 双模式化，V0.0.79 缺省=现场预置；V0.0.93
  单列简化）**：「设置→
  扫码枪配置」仅 dev 可见可进（门禁双保险见权限门禁语义⑤）；`ScannerConfigWindow`
  VM `ScannerConfigViewModel` 负责回显（停止位 `1/1.5/2` ↔ ini
  `1/15/2`）/
  **按方式分桶校验**/落盘/【检测串口】（`SerialPort.GetPortNames`，唯一口自动
  回填；仅串口方式显示）；**连接方式双 Radio（V0.0.93，原勾选框）**——TCP 钮
  双向绑 `EditUseTcp`、串口钮 **OneWay + `InverseBoolConverter` 取反只显示**
  （两只都双向取反会互踢：WPF 同组自动取消的另一只 ConvertBack 先写回错值，
  回写链必须唯一）；区块显隐 `ShowTcpSection`/`ShowSerialSection`——Visibility
  缺省值必须写进 Style Setter 再 DataTrigger 切，XAML 触发器死区纪律；TCP
  区块=IP/端口/触发指令（"留空=不发"红线进 ToolTip），串口低频参数（波特率
  四件+调试日志）收折叠 Expander；V0.0.93 起右列接线指引整卡撤下（关键口径
  浓缩成顶部"保存即生效"一行，细节进各字段 ToolTip；`IniPath` 属性随之删除）；
  **保存即热重建连接**：主窗 `ApplyScannerOptions()` 读盘 → 绑定簿 `Snapshot()`
  带入新会话（在架绑定不丢、等待产品码阶段重置）→ UI 退订旧服务 → 后台
  `lock(_scannerLifecycleGate)` 内"旧 Dispose → 新 Start"串行（串口独占 +
  子模块 Dispose 最坏等心跳线程 3 秒；退出释放同锁），UI 零阻塞。手工改 ini
  仍需重启；`config.sample.ini` 按现场 TCP 口径预置 `Enabled=1` + `Mode=Tcp` +
  `TcpIp=192.168.1.220` + `TcpPort=8899` + `TriggerCommand=`（空），串口组键
  留作替代路径；**出厂缺省=同一套现场预置（V0.0.79，`ScannerOptions` 常量/
  缺省承载）**——配置窗首次打开回显即完整现场 TCP 形态（勾 TCP + 预置
  IP/8899 + 指令空），仅"出厂缺省形态（未启用 + 串口桶全空 + TcpIp 仍=
  FieldTcpIp）"把【启用】勾上作建议、**只预填不落盘**；串口关键字/COM 口
  不代填（V0.0.77 的 USB 预填已随 TCP 缺省化撤销），改过 TcpIp/定位/确认过
  Enabled=0 的机器原样回显不打扰。
- **软件授权语义（V0.0.62 起真源收口 kaleidoscope 子模块 `Kaleidoscope.Security`；
  V0.0.121 起子模块 V2.10.10 授权核下沉原生 DLL `KxSecurityNative.dll`，`LicenseGate`
  退为 P/Invoke 薄封装——子模块/原生核勿私改，跨仓库改动需用户批准；宿主侧唯一接线
  `Core/Security/LicenseHost`）**：
  ① **放行唯一口**=`LicenseHost.IsProductionAllowed`（**属性**非方法——
  `IsSimulated || LicenseGate.IsProductionAllowed()`；试用/永久/演示=true，未激活/过期/
  指纹不符=false）——业务层别自己读 ini 判断；演示态另取 `LicenseHost.IsSimulated`
  （宿主现读 `config.ini [setting] Simulate=1`，原 `LicenseBridges.IsMockLicensed` 桥
  已随 V2.10.10 移除）；② **真源链与覆盖点**：`LicenseHost.Setup()` 幂等注入两件——
  产品 ID（`ProductCureLine`=0x434C，**必须在首次 Refresh 之前**，否则本产品码被判
  "别家产品"）、注册表水位根（`Software\CureLine\License`，与子模块缺省 HuaJiVision
  根共机不踩值）；状态文件/构建日期走子模块缺省（`StateIniPathOverride` 不设、
  `BuiltOnOverride` 缺省 2026-11-04 同本项目）；**演示模式改由宿主自管**（不再有子模块
  演示桥/SQLite 水位桥）：`IsSimulated` 现读 ini 不缓存（配置窗热改下一拍即生效）、
  `Refresh()` 演示态短路不调原生核、`TryActivate` 演示态返回 null、演示文案走宿主分支；
  两程序 `App.OnStartup` 顺序固定 `Setup→Refresh→门禁`；③ **授权记录**：
  exe 同目录 `MainSetting\LicenseState.ini`（**原生核内部读写，只认 UTF-8 ini**，宿主
  不设 StateIniPathOverride；旧托管 `LicenseStateIni` 已删）——Fingerprint/LicenseCode
  两键，每次 Refresh 对码原文重新验签（手改记录只会让授权失效，不能延期）；删文件即
  回退未激活；④ **era 挑战值（30 天档）**：SHA256(指纹+"|ERA|"+档号) 前 4 字节，档号=自
  2026-01-01 每 30 天 +1（UTC 计档跨时区不抖）——**档内设备码/挑战恒定**，激活窗
  重开、换码切换免重签；跨档自动滚动，旧档签的码报"设备码已刷新"重新抄设备码
  送签即可（防重放正常语义，勿"修复"）；`TryActivate` 比对 payload 挑战 vs 当前
  档；已激活机器 `Refresh` 只验签+指纹不比对挑战（换窗/重启不影响已激活）；⑤
  **防回拨两存储 + 双下限（V0.0.121 起，旧 SQLite 水位退役）**：状态文件 `WaterMark`
  键 + 注册表 RegRoot 取最大，再与构建常量 BuiltOn（2026-11-04）/exe 文件时间取大
  做下限，容差 1 小时（原生核内完成；旧 SQLite `app_meta` 键 `LicenseWaterMark` 不再
  消费；`LicenseBridges.SqliteWaterMarkGet/Set` 签名仍在但 native 不消费，宿主不注入）；
  ⑥ **启动门禁**：未授权弹激活窗、关闭仍未授权即 Shutdown（启动期
  `OnExplicitShutdown`，主窗建好恢复 `OnLastWindowClose`）；运行期每小时巡检
  失效即退；⑦ **演示模式** `[setting] Simulate=1`：宿主 `Refresh()` 短路免调原生核、
  `IsProductionAllowed` 直接 true、`CurrentState` 保持原状、文案显示"演示"——仅联调，
  不得用于生产；激活窗 UI 隐藏入口+命令双保险；⑧ **换码切换（热更，双向）**：已激活
  （Trial/Permanent）状态下输合法新码即覆盖切换授权类型，落盘+`Refresh` 即刻生效
  （无需重启、无需先清授权）；era 档内免重签（V0.0.60 时代"重开窗必须重签"口径已由 era
  取代）；两主窗 VM 订阅 `LicenseHost.StateChanged`（宿主差分边沿事件：子模块无事件，
  `Refresh` 前后比对产生；子模块 `TryActivate` 内部 Refresh 绕过宿主差分，
  **`LicenseHost.TryActivate` 成功后必须补发 `PublishStateEdge`**）刷顶栏+记
  操作日志一行（事件在调用线程触发——App 巡检在 UI 线程、直接赋值无需封送；
  程序① Dispose 对称退订）；⑨ **开发自动授权（仅 #if DEBUG 二进制存在，真源在
  `LicenseGate` "开发自动授权"区段）**：Debug exe 真实状态不可用（无码/过期/
  指纹不符）时注入 90 天内存态 Trial（不落盘不碰水位；真码/演示态优先不被盖；
  锚=exe 编译时间与 BuiltOn 取大——**重新编译才会续期**，90 天没重编也判过期提示重编）；
  发布必须 Release 编译（整段剔除，反编译无后门），Debug exe 禁止外发；手测真实
  激活/换码/过期用 env `KX_DEV_LICENSE=off`（0/false 同义）关兜底（原
  `CURELINE_DEVLICENSE` 键名已随沉库改为 `KX_DEV_LICENSE`）；⑩ **测试纪律**：子模块
  `LicenseGate` 是静态类（无假指纹/假时钟/临时密钥注入点），`LicenseTests` 走沙箱
  四件（`StateIniPathOverride`→%TEMP% 且手写无 BOM UTF-8 `[License]` ini、
  `RegRootOverride`→`TestLicenseWaterMark` 测试键、env `KX_DEV_LICENSE="0"` 关兜底
  保真态、`AppPaths.BaseDir` 隔离临时目录防演示用例读写真实 config.ini——Dispose
  全还原）+ 测试输出目录由 csproj `Content` 带入同配置 `KxSecurityNative.dll`
  （`BuildNativeSecurity` 自动构建）；编解码走源码链接 `LicenseCodec.Full.cs`，门禁/
  激活链走真 native 核；激活链语义（试用到期/时钟回拨/换码成功）需假时钟或真私钥——
  真私钥激活链 3 例依赖 `tools\LicenseIssuer\LicenseSignKey.dat`（缺失自动跳过），
  注入类语义锁定在 kaleidoscope 回归探针回归；测试不得碰真机注册表测试键之外的宿主
  水位；`KxSecurityNative.dll` 缺失时按未激活锁定属预期（排障先看测试输出目录是否
  带该 DLL）；**V0.0.123 起业务点调 `LicenseHost.CheckFeature`，给业务点的测试用
  `TestScope.EnableSimulatedMode()`（临时目录写 `[setting] Simulate=1`）显式开演示态，
  不默认开启（Simulate 会改变部分 VM 模拟按钮/自动连接/HintText 断言）**；
  ⑪ **业务功能授权校验（V0.0.123，feature 1~6）**：唯一入口=`LicenseHost.CheckFeature(int)`
  （`IsSimulated \|\| LicenseGate.CheckFeature(featureId)`——演示态短路不碰原生核，
  真实态走原生核 `KxLicCheckFeature`：`GuardOk(false)` 完整性/调试器门控 + 状态放行 +
  HMAC-SHA256 令牌核验）；落点=feature 1 启动采集（两程序 `App` 启动门禁，与
  `IsProductionAllowed` 复合判定）/ 2 周期巡检（每小时巡检失效即退）/ 3 上报发送
  （`CuringMesPoster.CanPost`、`MesPostingEngine.Post`，失败记日志/Notify 跳过不发送）/
  4 导出记录（`TraceReportViewModel.ExportCsv` 失败置状态栏提示不弹保存框）/
  5 保存配置（`GatewayConfigViewModel`/`MesPostConfigViewModel`/`ScannerConfigViewModel`
  的 Save；`PointTableViewModel.Save` 未接）/ 6 诊断探针（`MesDebugViewModel.Upload`、
  `GatewayConfigViewModel` 测试连接/测试全部、`PointTableViewModel` 测试连接/测试全部）；
  失败一律"拒绝继续 + 可见提示"，不改状态机/业务数据；**红线：不得在宿主生产代码新增
  公开可注入授权放行委托/测试后门**（测试只走 `Simulate=1` 或真私钥激活链）。
  发布加固（V2.11.0 起）：`tools/build.ps1` 冒烟与打包调子模块 `harden-release.ps1`，
  部署目录/包内 native 为 guard 版 + 签名 `integrity.dat`；guard 下 `Refresh` 先
  `SelfCheck` 完整性自检，失败强制未激活，`CheckFeature` 的 `GuardOk(false)` 失败返回
  `KXLIC_ERR_INTEGRITY`(-6)；**`integrity.dat` 必须基于最终定稿文件生成后不得再改受保护
  文件**（否则验签/哈希失败）；普通 `dotnet build`/`dotnet test` 仍用 plain native 无需该文件。
- **发布包子模块配置口径（V0.0.111 起，唯一真源=5 个引用 Kaleidoscope 的 csproj HintPath；
  V0.0.121 起另加原生授权核断言；V0.0.122 起另加库自动混淆断言；
  V0.0.123 起 native 真源迁入子模块并接入 ReleaseGuard + `integrity.dat` 发布加固链）**：
  ① 现象（V0.0.110 发布包实测）：宿主全部工程 HintPath 硬编码 `bin\Debug`，
  于是 `dotnet build -c Release` 也把 Debug 版 `Kaleidoscope.dll` 拷进
  `bin\Release\net8.0-windows\`——包内该 DLL 二进制实测 `KX_DEV_LICENSE=2`，
  LicenseGate 的「开发自动授权」兜底随包出厂（"Debug exe 禁止外发"因此形同虚设，
  因为 Release exe 也带着 Debug 子模块）；② 修复：5 个 csproj
  （`CureLine.Core`/`CureStation`/`CimGateway`/`CureLine.Tests`/`DocShot`）
  HintPath 一律 `bin\$(Configuration)\Kaleidoscope.dll`，
  `Kaleidoscope.UI` 同款 `WPF\bin\$(Configuration)\net8.0-windows\`（V1.6.0
  目录按平台重构，WPF 工程从 `Kaleidoscope.UI\` 移到 `Kaleidoscope.UI\WPF\`）；
  `LicenseIssuer` 自 V0.0.121 起不引用 `Kaleidoscope.dll`，改源码链接
  `LicenseCodec.Full.cs`；③ 验证方法
  （脚本已内置）：读 DLL 字节按 UTF-16LE 双奇偶偏移解串搜 `KX_DEV_LICENSE`
  ——Release 必须 0，Debug 大于 0 属预期；另断言两程序输出目录与发布包内
  `KxSecurityNative.dll` 存在且与子模块 `native\KxSecurityNative\bin\Release\` plain 产物
  哈希一致（V0.0.123 起真源迁子模块）；自 V0.0.122 起另断言 Release 三处
  `Kaleidoscope.dll`（子模块 bin、两程序输出、发布包内）通过 `Test-ObfuscatedSecurity`：
  公开名 `LicenseGate`/`IsProductionAllowed` 在且 `KxSecurityNative.dll`/`KxNative`
  （ASCII+UTF-16LE 双偏移）明文消失（库 V2.10.12 起 Release 自动 Obfuscar 混淆的指纹；
  Debug 明文属预期仅 INFO 提示）；**V0.0.123 起**冒烟目录（步骤 8）与发布包（步骤 9）
  均调子模块 `harden-release.ps1 -TargetDir <目录> -Files <两程序 DLL,CureLine.Core.dll,Kaleidoscope.dll>
  -KeyFile tools\LicenseIssuer\LicenseSignKey.dat -ForceNative`（自动补 `KxSecurityNative.dll`）：
  覆写 ReleaseGuard native 并断言与 plain 哈希不同、扫描 native 无敏感明文、断言
  混淆指纹、生成签名 `integrity.dat`、再以 `make-integrity.ps1 -Verify` 复核 PASS，并断言
  清单含四个受保护文件名；发布包保密自检另禁入 `*.pdb`；
  ④ 代价与纪律：Release 构建依赖
  子模块原生授权核与子模块 `bin\Release` 存在且新鲜（子模块 Release 混淆需 Obfuscar 工具，
  缺时自动下载到子模块 `Tools\obfuscar\`，需联网或预放缓存 + 本机 .NET Framework 4.7.2
  引用程序集），**发布一律走
  `tools/build.ps1 -Configuration Release -Pack`**（子模块原生授权核 plain 构建→子模块
  按配置建并自动混淆→UI 库→主方案→测试→无兜底/native 哈希/库混淆断言→ConfuserEx 混淆→
  混淆版加固冒烟→打包加固并自检 guard native/`integrity.dat`/库混淆指纹），禁止手工拼包；
  `integrity.dat` 包含 base64 签名，由 `LicenseSignKey.dat` 私钥经 `IntegritySigner` 生成，
  **私钥永不进包、永不入库**；生成 `integrity.dat` 后不得再改动受保护文件（改文件须重跑
  harden-release 重新生成）；⑤ 测试项目同样跟随配置——
  `LicenseTests` 里设置 `LicenseGate.EnvKeyDebugLicenseOff` 的两处必须包在
  `#if DEBUG`（Release 子模块无该常量、无兜底可关），测试工程由 csproj
  `BuildNativeSecurity`/`Content` 自动带入同配置 plain `KxSecurityNative.dll`，
  `dotnet test -c Release` **690/690** 已实测全绿（V0.0.121 起 688，V0.0.123 起 690）。
- **模态弹窗"切后台再切回自动找回"护栏（V0.0.88 建，V0.0.92 用户实测加固，
  全在 `Core/Infrastructure/ModalForegroundGuard` 一处）**：① 现象=主界面开着
  ShowDialog 弹窗时把软件切到后台（Win+D 等）再切回，前台落到被模态禁用的
  主窗——"看得见点不动"像死机，真弹窗压在后面；② 机制=主窗 HwndSource 挂
  WndProc 收 `WM_ACTIVATEAPP(wParam=TRUE)`（跨应用回前台广播）+ 主窗
  `Activated`（V0.0.92 双保险第二条——进程内 Alt+Tab/任务视图选中被禁主窗
  不发跨应用广播）→ Dispatcher 延迟一拍把"还活着的最上层模态弹窗"
  Restore+Activate 回前台（最小化先恢复 WindowState）；③ **判据红线：不锚定
  "哪个窗是主窗"**——存在"可见且被禁"的窗口 ⇔ 有 ShowDialog 在跑（WPF
  ShowDialog 禁本线程全部其它窗口；项目无窗口级 IsEnabled 手动赋值，非模态
  窗零误伤），目标=可见 enabled 的最后一个（Application.Windows 序=打开序，
  多层弹窗自动取真正接客层）。**Application.MainWindow 随激活漂移**（模态
  弹窗打开后指向弹窗），V0.0.88 靠它判主窗曾致判据整体失灵、护栏不动作
  （用户实测 Win+D→任务视图点主窗切回复现）——判定"谁是主窗"只能用
  Install 锚定的 `_mainWin` 引用，快照判据永不写主窗身份；④ 接线只有两程序
  App.xaml.cs 主窗 Show() 后各一行 `Install(win)`，新增弹窗零接线；
  MessageBox 是 Win32 原生对话框（不进 Application.Windows、不禁 WPF
  IsEnabled），判据覆盖不到，靠 OS owner 关系兜底，现场若反馈再升级自绘
  确认窗；⑤ 改判据先补 `ModalForegroundGuardTests` 用例（快照 record 纯
  函数可测，8 例）。

## 文档同步（每次任务收尾自查）

- **`CHANGELOG.md`**：关键改动记一笔（范围 + 为什么）。
- **`README.md`**：新增功能/可见行为/配置键任一变化即同步。
- **`docs/重构设计_20261028.md`**：两程序拆分架构演进（Phase 状态/点表布局）变化即同步。
- **`config.sample.ini`**：新增配置键同步（见铁律 8）。
- **代码注释**：中文 UTF-8，小白能看懂，写完自查编码。
- **提交前自检**：`git status` + `git diff`；用户不要求 commit 时只留工作区改动。
