<div align="center">

# CureLine

**固化车间程控 + CIM 整线过账 · .NET 8 WPF 上位机双程序**

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)
![WPF](https://img.shields.io/badge/UI-WPF-5C2D91)
![数据库](https://img.shields.io/badge/SQLite-3.x-044A64?logo=sqlite&logoColor=white)
![通讯](https://img.shields.io/badge/Modbus-TCP-00599C)
![测试](https://img.shields.io/badge/xUnit-713%20passing-brightgreen)
![平台](https://img.shields.io/badge/OS-Windows-lightgrey?logo=windows11&logoColor=white)

一套 .NET 8 解决方案：两个可独立部署的 WPF 上位机程序（固化程控 + CIM 整线过账），共享一个业务内核。

</div>

---

## 两个程序

### 程序① CureStation —— 固化程控

IO 耦合器（Modbus TCP）**30 仓位**程控（双架 60）：

| 浅色主题（缺省） | 深色主题 |
| --- | --- |
| ![程序①主窗浅色](docs/images/cs-main-curing.png) | ![程序①主窗深色](docs/images/cs-main-dark.png) |

- **主窗仓位网格**：卡片即客户库位编码（A01~J12）+ 状态胶囊 + 倒计/进度条；
  扫码绑定显示"已绑 N 件"，未绑定红字提示（不拦截流程）。
- **仓位状态机**：托盘到位 →（光栅门控）→ 黄灯计时 → 绿灯放行 → 离架回空闲；
  断电续算默认生效（重启自动从数据库恢复在架产品与已固化时长）、断连自动对齐。
- **光栅五项随策略**：门控 / 信号类型（缺省常闭）/ 报警总开关 / 报警解除
  （缺省人工复位）/ **报警延时**（缺省 1 秒）——计时中被挡红灯报警 + 蜂鸣，
  人工确认才解除；**被挡持续超过延时才报**（托盘/料车掠过、手瞬时伸入不误报）；
  上料未确认期间静默不误报。
- **工艺策略窗**：时长三级覆盖（仓位 > 层 > 全局），画布点格子直接改、
  框选批量应用；时/分单位切换全界面联动；光栅控制带单行五项随策略保存；
  预置模板单按钮【套用为自定义策略（保存并激活）】固定落到「自定义」，
  自定义策略【激活并生效】【仅保存】。
- **机台总监塔灯**：红 = 报警（+蜂鸣长鸣）/ 绿 = 运转中 / 黄 = 待料，
  全机聚合自动写灯。

- **扫码上料三段式**：扫库位码开始 → 逐个扫产品码 → 再扫一次同库位码结束；
  一库位可放多产品，绑定落盘重启不丢。放回件三道闸防呆：**原库位本轮固化已开计时
  且托盘未离架**时禁放回原库位、禁往在制库位加新产品、禁混装，放回时弹窗问固化
  时长口径；原库位已离架空闲/新一轮托盘刚放上后，同一产品可放回原库位（弹窗提示
  “原库位上一轮已结束，本次仍放回库位 X”，绑定成功后自动清待放回台账，V0.0.125
  消死锁）；扫码枪 TCP / 串口双接入（TCP 现役），配置窗保存即热重建连接。
- **库位绑定管理（管理员+，V0.0.125）**：「设置 ▾ → 库位绑定」两个页签——
  ① 库位绑定（逐件【移除】误扫产品，**在制库位也允许**；【清空本库位】仅空闲库位，
  在制置灰由 Core 兜底拦）② 待放回产品（【解除】待放回履历，之后按全新件处理、
  重启不再入账）；解绑只清运行期绑定/台账，不改固化计时与计划，追溯历史行保留。
- **单线过账**：托盘到位 = 进站、离开 = 固化时间 + 出站，出站被接受自动
  累加"已生产"；全参数界面可配、保存即热生效。
- **IO 点表配置窗**：设备增删 / 批量生成 / 绑定表行内直编（中文语义），
  保存前物理点 + 语义双校验；IO 通讯测试窗一键遍历验接线。
- **固化追溯报表**：库位 ↔ 产品 SN 全程留痕（绑定 / 计时 / 离架 / 结束原因），
  实际固化按**秒**记录（**不足 1 分钟显示秒**——取出前只固化几十秒也如实
  显示"25秒"，不再被分钟取整成 0；满 1 分钟按分钟显示，如"18分"/"8小时"；
  未开计时显示"—"）、起止时间=日期时间选择器（日历 +
  双针时钟表盘，点选即时生效）、格子面板筛库位（与主窗排布一致）、SN 任意片段
  模糊查询（`%`/`_` 按字面量）、明细/汇总两页签（汇总同样按 SN/结束原因筛库位）
  + 分页 + 导出 CSV（含实际固化分钟/秒两列）。

| 工艺策略画布 | IO 点表配置 |
| --- | --- |
| ![工艺策略画布](docs/images/cs-policy.png) | ![IO 点表配置窗](docs/images/cs-pointtable.png) |

| IO 通讯测试 | 单线过账配置 |
| --- | --- |
| ![IO 通讯测试](docs/images/cs-iotest.png) | ![过账配置窗](docs/images/cs-mespost.png) |

| 扫码枪配置 | 固化追溯报表 |
| --- | --- |
| ![扫码枪配置窗](docs/images/cs-scanner.png) | ![固化追溯报表窗](docs/images/cs-trace-report.png) |

| 工单信息（管理员视角） | 用户管理 |
| --- | --- |
| ![工单信息窗](docs/images/cs-workorder-admin.png) | ![用户管理窗](docs/images/cs-operators.png) |

| 登录（三级权限） | 日志悬浮窗 |
| --- | --- |
| ![登录窗](docs/images/cs-login.png) | ![日志悬浮窗](docs/images/cs-log.png) |

### 程序② CimGateway —— CIM 整线过账

MES 整线网关（6 条网线 / Modbus TCP 统一底座，内部按 8 槽建、前 6 槽显示）：
**触发 → JSON → POST → 回写**。无边框自绘 + 浅色/深色双主题。

![程序②主窗](docs/images/gw-main.png)

- **顶栏（V0.0.39 精简）**：CIM 标志 + 时钟 + 授权状态；连接设备 / 模拟触发
  （仅演示模式）/ 日志 / 登录 / 设置 ▾（网关设置、过账映射、调试、修改密码、
  快捷方式、软件激活、语言、主题）/ 系统三钮。
- **整线汇总条 + 6 线体过账卡片（3×2）**：在线/启用、今日过账成败（进程内累计、
  重启清零）、MES 端点最近报文、扫描周期；卡片含心跳灯、今日三数、6 接口状态
  微表与最新消息行，可切单台看 8 列接口明细 + 最近触发流。
- **6 条网线**（客户 12/10 口径）：Offline-A / Offline-B / Offline-C /
  Assembly line（本程序执行）+ 固化架(A线) / 固化架(C线)（固化程控执行，
  本程序只展示）——主窗 6 张卡、映射窗 6 条线体一一对应。
- **整线过账映射（配置驱动，V0.0.115）**：`config\mes_posting.json` 定义
  「哪个工站的哪个触发字 → 往哪个接口的哪个字段填什么值」，K 列全部上报项
  都在文件里；**现场在「设置 ▾ → 过账映射」窗（登录后可见）直接改触发字 /
  PLC 地址 / 类型 / 系数 / 小数位 / PRA_CODE / 字段，保存即重载引擎**（不重启、
  不重连机台；详见 [配置手册](docs/整线过账_配置手册_20261210.md)）。
  出厂 `Enabled=false` 不发送，确认地址后打开；固化架两条线体只读展示。
- **模拟演示（`Simulate=1`）**：6 线体开机自动连接、每 7 秒定时 + 顶栏「模拟触发」
  手动注入，内置模拟 MES 桩（5012 起）自动应答——无任何外部依赖即可全链路演示。
- **配置 / 调试 / 日志 / 报警四窗**：网关设置（dev 专属，机台连接 + 接口地址两页，
  **保存即热重建连接、无需重启**，测试连接用表单草稿值直测）；MES 调试窗
  （6 接口表单，共用 16 字段 + API0033 专有 17 字段 = 33 行按接口显隐，可存
  `mes_params.json` / 手动上传）；三列日志窗（全部机台 / 分机台，清空只清显示）；
  非模态报警窗（每台报一次弹一次，失败不自动重传）。
- **登录与改密**：`admin` / `dev` 两档账号（密码 PBKDF2 哈希 + 记住密码 DPAPI
  密文）；改密为独立窗——admin 只能改自己（需旧密码），dev 可代改他人（免旧密），
  新密码 ≥6 位。

| 网关设置（dev 专属） | MES 调试窗 |
| --- | --- |
| ![网关设置窗](docs/images/gw-config.png) | ![MES 调试窗](docs/images/gw-debug.png) |

| 过账映射（6 条网线 / 工站 / 上报项，PLC 地址现场配置） |
| --- |
| ![过账映射窗](docs/images/gw-posting.png) |

| 日志窗 | 登录窗 | 修改密码窗 |
| --- | --- | --- |
| ![日志窗](docs/images/gw-log.png) | ![登录窗](docs/images/gw-login.png) | ![修改密码窗](docs/images/gw-changepwd.png) |

---

## 快速开始

```powershell
# 1. 拉代码（含子模块）
git clone https://github.com/lq700212/CureLine.git
cd CureLine
git submodule update --init

# 2. 一键构建 + 全量测试（推荐；需已装 VS 的 MSBuild + C++ 工具链——
#    子模块是 net472 老式工程、授权核是原生 x64 DLL）
#    顺序固定：KxSecurityNative 按配置构建 → 子模块按配置构建（Release 自动混淆 Kaleidoscope.Security）→
#    Kaleidoscope.UI → 主方案 → 全量测试
powershell -ExecutionPolicy Bypass -File tools\build.ps1

# 3. 正式发版（Release + 测试 + "无开发授权兜底"/native DLL 哈希/库混淆断言 + 打 out 发布包）
powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Configuration Release -Pack

# 4. 模拟联调（无真机）：把 exe 同目录 config/config.ini 里 [setting] Simulate=1
#    - CimGateway 直起即模拟 6 线体自动连接，每 7s 自动触发 + 顶栏「模拟触发」
#      按钮手动注入；MES URL 未配置时内置模拟桩自动应答（全链路自洽演示）
#    - CureStation 直起即 Mock 总线按仓位流转演示（主窗设置下拉可即时切换）
```

> **为什么要按配置分别编译原生授权核与子模块**：宿主对子模块是「引用编译产物」，
> HintPath 写成 `bin\$(Configuration)\Kaleidoscope.dll`；子模块 `LicenseGate` 的
> 「开发自动授权」兜底整段在 `#if DEBUG` 内——**Release 构建必须引用 Release 子模块
> 产物**，发布包才不含 `KX_DEV_LICENSE` 兜底。同时授权核 `KxSecurityNative.dll`
> 是 x64 原生 DLL，必须与 exe 同目录（缺失按未激活锁定）。V0.0.123 起原生核真源与
> 构建/加固工具已迁入子模块（`extern/kaleidoscope/native/KxSecurityNative/` +
> `Tools\build-native.ps1`），手工构建时务必先按同一配置编原生核
> （`extern\kaleidoscope\Tools\build-native.ps1 -Configuration Release`）再编子模块
> （`MSBuild Kaleidoscope.csproj /p:Configuration=Release`），否则编译或运行失败
> （失败可见，不会静默沿用旧 Debug 产物）。`tools/build.ps1` 已把这条链固化，
> 并在 Release 构建后自动断言包内 DLL 无兜底且 native DLL 哈希一致。
>
> **库 Release 自动混淆（V0.0.122 / kaleidoscope V2.10.12 起）**：子模块的 Release
> 构建自动用 Obfuscar 2.2.50 混淆 `Kaleidoscope.Security` 并产出混淆版
> `bin\Release\Kaleidoscope.dll`（只混淆 Security 命名空间、保留 public API 名、
> 加密字符串、隐藏内部类型；Debug 保持明文）——宿主引用即得，无需各自再配混淆。
> `tools/build.ps1` 在 Release 会断言子模块 bin、两程序输出与发布包内三处
> `Kaleidoscope.dll` 均为库混淆版（`KxSecurityNative.dll`/`KxNative` 明文消失、
> `LicenseGate`/`IsProductionAllowed` 公开名保留）。
>
> **发布加固（V0.0.123 / kaleidoscope V2.11.0 起）**：库把防调试 + 完整性校验链沉淀为
> 通用工具——`Tools\build-native.ps1 -ReleaseGuard` 产出 guard 版原生核（反调试 +
> 签名 `integrity.dat` 清单校验）、`Tools\harden-release.ps1` 一步完成 guard native
> 覆写 + 明文扫描 + 库混淆断言 + 生成并校验 `integrity.dat`（受保护文件=两程序 DLL +
> `CureLine.Core.dll` + `Kaleidoscope.dll` + `KxSecurityNative.dll`）。CureLine 的
> `tools/build.ps1` 在 `-Pack` 冒烟与打包阶段自动调用（签名私钥只在本机签发工具目录，
> 不进仓库/不进包）；**普通 `dotnet build` 仍用 plain native 无需 `integrity.dat`**，
> 发布包内带 guard native 与 `integrity.dat`，篡改任一受保护文件或被附加调试器都会
> 被原生核拦截（授权失效 / 功能校验返回完整性错误）。`integrity.dat` 生成后不得再改
> 受保护文件，改文件须重跑加固重新生成。
> **V0.0.124 / kaleidoscope V2.11.2** 起工具链通用化：新增 `Tools\obfuscate-host.ps1`
> （用 Obfuscar 的宿主统一混淆入口，CureLine 走 ConfuserEx 不接入）、`harden-release.ps1`
> 增加 `-SkipNative` / `-AllowRenamedPublicApi`、`build-native.ps1` 的 stamp 改为源指纹 + 产物
> 哈希两行（防 Debug/Release 共用 `-OutDir` 误跳过）、库混淆模板加 `UseUnicodeNames=true`；
> CureLine 的调用参数与加固口径不变（仍 `-ForceNative` 一步完成 guard native + 签名清单）。
> **V0.0.127 / kaleidoscope V2.11.7** 起完整性校验**按项目隔离** + 托管侧独立校验：
> ① 子模块 V2.11.5 起托管层自带完整性验签（`IntegrityGuard`）——**Release 构建下缺
> `integrity.dat`、清单缺 `VERSION` 行、验签不过一律判未激活**（软件激活不了）；
> ② V2.11.7 起清单 header 与验签公钥支持构建期注入（`/p:KxIntegrityInjected=true`
> + `KxIntegrityHeader` + `KxIntegrityPubKeyB64`）——CureLine 用**本项目专属**口径：
> header `CURELINE-INTEGRITY-V1`、公钥 `tools/integrity-pubkey.txt`（入库，非秘密）、
> 签名私钥 `tools\LicenseIssuer\tools/IntegrityKey`（DPAPI，gitignore，不入库/不入包），
> **与激活码私钥分离**（激活码私钥泄露不牵连完整性清单）；
> ③ `tools/build.ps1` 四处同源：子模块构建注入 → guard native 构建注入 → 清单写
> `VERSION` 行（版本真源=CHANGELOG 最新版本，`/p:Version` 注入程序集版本）→ 复核；
> ④ 测试输出目录同样生成清单（测试工程 csproj 的 `AfterBuild` 自动重签：清单按产物
> 哈希签，构建改哈希即失效）。
> ⚠️ **换钥连带影响**：完整性公钥换新后，旧包清单用旧私钥签——**新程序验旧包会失败**
> （现场表现=软件被判未激活）→ **现场必须整包替换**（不能只换 exe）。
> ⚠️ **换钥后必须走 `tools\build.ps1` 重建**（宿主对子模块是"引用编译产物"）：子模块库
> 内嵌的公钥是构建那一刻的值，只换公钥文件不重建子模块就会"库用旧公钥验签、清单用
> 新公钥签"→ 托管侧判未激活；测试链已内置同源校验（扫库内嵌公钥 vs
> `tools/integrity-pubkey.txt`，不一致直接报错）。
> **V0.0.128 / kaleidoscope V2.11.8** 起授权加固三项补强（基于一次实测评估后的
> 真实缺口，不是重复造轮子）：
> ① **放行票据（主判定令牌化，双向核销）**——`KxLicIsAllowed` 原本返回裸 int，托管侧
> 拿到 bool 无法辨别它被没被内存 hook / IL patch 改成 true；现改为 native 签发一次性票据
> （独立密钥域 + 独立账本，与 feature 令牌互不冒充）→ 托管侧**回传 native 核销**两步都
> 成功才算放行。伪造 bool 返回值失去意义，伪造票据也不可能（密钥只在 native 内存）。
> ⚠️ 旧 native 无该导出 → **从严判不放行**：发布包必须换含 V2.11.8 的 native。
> ② **反调试补强**——硬件断点检测补查 Dr7 使能位（补"下了断点但当前不在断点上"的
> 漏判形态）+ 线程隐身（仅发布态启用）。
> ③ **完整性清单覆盖全包**——清单从 4 个文件扩到 **21 个**（顶层全部 dll/exe +
> deps/runtimeconfig json + `runtimes\win-x64\native\*.dll`），第三方 DLL 与依赖解析
> 入口不再能被替换注入（实测 6 组篡改 100% 拦截）。
> ⚠️ **现场影响**：清单现也覆盖**入口 exe 与依赖 json**——替换/改名 exe 或改依赖 json
> 都会判未激活；发布包应**整体替换**而非单文件热更。

---

## 账号与权限（三级角色）

| 账号 | 角色 | 权限 |
| --- | --- | --- |
| `operator` | 操作员 | 工单基础字段/数量/清零、日志；**无设置入口**（整钮禁用） |
| （未登录） | — | 顶栏只能登录；设置下拉同样整钮禁用，悬停提示"请先登录"（V0.0.95） |
| `admin` | 管理员 | 工艺策略 / IO 测试 / 过账配置 / 用户管理 / 演示开关（**无点表项**） |
| `dev` | 开发者 | 全部功能（含点表配置）；账号**永不可删**（防锁死红线）；可重置所有人密码 |

- 预置初始密码见首次登录提示，**上线必改**；
- 改密两通道：登录窗"修改密码"改**自己**的密码（验旧密码，≥6 位）；admin/dev
  在用户管理窗**重置他人**密码（免验原密码，立即生效）；
- 密码存 SQLite（PBKDF2 哈希，无明文）；"记住密码"按账号各记各的（DPAPI 密文）；
- **空闲自动退出**（config.ini `[setting] AutoLogoutMinutes`，缺省 15 分钟，0=不启用）：
  登录后连续无键鼠操作（弹窗内操作也算活动）达到上限自动退回未登录态——静默
  不弹框，日志一行 + 顶栏回"未登录"；改后重启生效。

程序② CimGateway 账号独立（`users` 表，与程序①不共用）：仅 `admin`（普通管理）/
`dev`（最高权限）两档，无操作员角色；无用户管理窗，改密走「设置 ▾ → 修改密码」
独立窗；网关设置仅 `dev` 可见，过账映射 / 修改密码 / 快捷方式 / 软件激活需登录；
记住密码按账号存 DPAPI 密文（改密后需用新密码登录一次刷新记忆）。

---

## 软件授权（kaleidoscope Kaleidoscope.Security，ECDsa 激活码）

- **真源收口（V0.0.62；V0.0.121 子模块升 V2.10.10；V0.0.122 升 V2.10.12；
  V0.0.123 升 V2.11.0；V0.0.124 升 V2.11.2）**：授权判定在 kaleidoscope 子模块 `Kaleidoscope.Security`——
  V2.10.10 起**验签/设备指纹/五态状态机/防回拨水位整体下沉到原生 x64 DLL
  `KxSecurityNative.dll`**（C++ `/MT`，`.def` 序号导出），托管 `LicenseGate`/`KxNative`
  只是 P/Invoke 薄封装，防反编译绕过；**该 DLL 必须与 exe 同目录部署**（缺失按未激活
  锁定）。宿主侧只有一层薄接线 `src/CureLine.Core/Security/LicenseHost.cs`——注入
  产品 ID 与注册表根两覆盖点 + 演示模式宿主自管 + 顶栏文案 + 状态边沿事件 +
  `CheckFeature(featureId)` 业务功能授权校验（V0.0.123：1 启动/2 巡检/3 上报/4 导出/
  5 保存配置/6 诊断探针；演示模式短路放行，真实态走原生核 HMAC 令牌核验），业务层
  只调 `LicenseHost`。原生核源码在子模块 `extern/kaleidoscope/native/KxSecurityNative/`
  （V2.11.0 起敏感常量全部编译期 XOR 去明文），由子模块 `Tools/build-native.ps1`
  构建（各工程 `BuildNativeSecurity` 目标自动调用）；编解码完整托管实现
  `LicenseCodec.Full.cs` 供测试与签发工具源码链接。**V2.10.12 起库 Release 构建
  自带 Obfuscar 自动混淆**：只混淆 `Kaleidoscope.Security`、保留 public API 名、
  隐藏内部类型与成员并加密字符串（`KxSecurityNative.dll`/注册表根等不以明文出现在
  IL 里），宿主无需再单独配混淆。**V2.11.0 起发布链带 ReleaseGuard 原生核 +
  签名 `integrity.dat`**（篡改程序文件/附加调试器会被拦截，见构建章节）。
- **方案**：ECDsa P-256 非对称签名，私钥只在厂商签发工具，程序内置公钥
  验签——反编译只能拿到公钥，无法离线伪造激活码。
- **设备码**：`CURE-<指纹8HEX>-<挑战8HEX>-<校验4HEX>`；指纹=本机四因子
  （MachineGuid + 主板/磁盘/CPU）SHA256 前 4 字节；挑战值=**era 口径**——
  按"指纹 + 30 天档号"确定性派生（SHA256 前 4 字节），**档内恒定**：
  30 天内重开激活窗/激活后换码（限期↔永久切换）免重签；跨入新档设备码
  自动刷新（旧码作废，重新抄设备码送签即可）。
- **两产品隔离**：与 HJVision 共用同一把密钥对，靠激活码 payload 产品 ID
  区分（CureLine=`0x434C` / HJVision=`0xFFFF`）——HJVision 的激活码不能
  激活 CureLine，反之亦然；设备码前缀 `CURE`（HJVision 保持历史 `HUAJI`）。
- **试用 / 永久**：厂商按设备码签发，试用 1~255 天（从签发日起算）或永久；
  授权记录存 exe 同目录 `MainSetting\LicenseState.ini`（由原生核内部读写，
  只认 UTF-8，激活窗自动维护，现场不要手工编辑），每次启动对记录原文重新验签。
- **防回拨**：时间水位取最大——状态文件 `WaterMark` 键 + `HKCU\Software\CureLine\
  License`（CureLine 专属注册表根，与子模块缺省 HuaJiVision 根共机不踩值），
  并与构建日期、exe 文件时间取大做下限，容差 1 小时；试用机改系统时间绕不过
  过期判定。（原 SQLite `app_meta` 水位键已随 V2.10.10 退役，不再消费。）
- **门禁**：两程序启动即校验（`App.OnStartup` 先 `LicenseHost.Setup` 再
  `Refresh`），未授权弹激活窗，关闭仍未授权则退出；运行期每小时巡检；
  主窗顶栏常显授权状态（永久/试用剩 N 天/未激活/已过期/指纹不符/演示），
  设置下拉「软件激活」可随时打开激活窗；主窗 VM 订阅 `LicenseHost.
  StateChanged` 边沿即时刷新顶栏并记一行操作日志。
- **换码切换（热更）**：已激活状态下再输一枚合法新激活码即可切换授权类型
  （限期↔永久双向）——把激活窗当前显示的设备码发厂商签新码，粘贴后落盘
  覆盖旧记录、立即生效，顶栏状态随状态变更事件即时刷新，无需重启；era
  档内免重签，跨档旧码被拦"设备码已刷新"（防重放语义，属正常防线）。
- **演示模式**：`[setting] Simulate=1` 免激活放行（V2.10.10 起改由宿主
  `LicenseHost` 自管：现读 `config.ini`、`Refresh` 短路不调原生核；
  配置窗热改后下一拍 Refresh 即生效；仅联调演示，不得用于生产）。
- **开发自动授权（仅 Debug 构建）**：Debug 编译的程序在真实状态不可用时
  自动注入 90 天内存态试用授权（不落盘、不污染水位），开发机验证
  功能免输激活码；该段逻辑由 `#if DEBUG` 编译——**Release 客户版二进制里
  不存在**，发布必须 Release 编译，Debug exe 不外发。手测真实激活/换码/
  过期流程时设环境变量 `KX_DEV_LICENSE=off`（0/false 同义）关闭注入。
  **发布包的子模块 DLL 也必须是 Release 产物**：宿主 5 个工程按
  `$(Configuration)` 引用子模块（Debug→`bin\Debug`、Release→`bin\Release`），
  `LicenseIssuer` 改为源码链接 `LicenseCodec.Full.cs`、不再引用该 DLL；
  发布一律走 `tools/build.ps1 -Configuration Release -Pack`（脚本会断言包内
  `Kaleidoscope.dll` 不含 `KX_DEV_LICENSE` 且是库自动混淆版，并断言两程序目录与
  包内 `KxSecurityNative.dll` 存在且与 native 产物哈希一致；V0.0.111 修复前实测
  该值为 2，即 Release 包混入了 Debug 子模块）。
- **签发工具**：`tools/LicenseIssuer`（厂商内部，不随客户版分发；编解码
  源码链接 kaleidoscope `LicenseCodec.Full.cs` 真源，不需原生 DLL，支持
  `--generate`/`--issue 设备码 P|T 天数` 命令行签发）。私钥
  `LicenseSignKey.dat` 已加入 `.gitignore`——丢失=已发激活码全部作废，
  外泄=可伪造任意激活码，禁止入库/外发。

---

## 架构（MVVM）

```mermaid
graph LR
    subgraph CureStation["程序① CureStation"]
        A1[主窗/策略/点表/过账/工单/用户]
    end
    subgraph CimGateway["程序② CimGateway"]
        A2[多机网关视图/调试/日志]
    end
    subgraph Core["CureLine.Core（共享业务）"]
        C1["固化工艺家族 Curing/*<br/>仓位状态机 SlotCuringMachine + 策略 + 扫码绑定 + 过账"]
        C2[IO 点表家族 Comms/*]
        C3[ModbusStationClient 真机底座]
        C4[VM 基建 + MES + SQLite/INI]
    end
    K["extern/kaleidoscope 子模块<br/>Modbus/HSL 通讯 + Flowing 状态机原语 + Security 授权"]
    A1 --> Core
    A2 --> Core
    C1 --> K
    C2 --> K
    C3 --> K
```

- **仓位状态机**（`Curing/SlotCuringMachine`）：托盘到位 →（光栅门控）→ 黄灯
  计时 → 绿灯放行 → 离架回空闲，含断电续算（数据库恢复）、断连对齐、光栅报警/复位；
  **政策源 / 灯写账本等供给侧原语收口 kaleidoscope 子模块
  `Kaleidoscope.Flowing`**（V0.0.106 起换库，新信号源一律继承库基类）。
- **View**（XAML 纯绑定）← **ViewModel**（状态+命令，`ViewModelBase` 管通知与
  跨线程封送）→ **Model/Core**（业务，可测）；开窗/提示唯一出口 `IDialogService`。
- xaml.cs 只做三件事：设 DataContext、转交 PasswordBox 密码、转发关窗；
  VM 禁止碰 Window/MessageBox/Dispatcher。

---

## 目录

```text
CureLine/
├── src/
│   ├── CureLine.Core/    共享业务：IO 点表 / 固化工艺 / 过账 / 通讯底座 / VM 基建
│   ├── CureStation/      程序①固化程控（30 仓位主窗 + 6 功能窗 + 双主题）
│   └── CimGateway/       程序②CIM 整线过账（网关视图 + 配置/调试/日志窗）
├── tests/CureLine.Tests/ 733 例 xUnit（本地桩 MES / 状态机桩 / Fake 对话框）
├── extern/kaleidoscope/  子模块（独立仓库 V2.11.2）：Modbus/HSL 通讯 + Flowing 原语 + Security 薄封装（Release 自动 Obfuscar 混淆）+ 原生授权核 native/KxSecurityNative（ReleaseGuard 去明文）+ Tools 加固工具（build-native/make-integrity/harden-release/obfuscate-host/IntegritySigner）
├── docs/                 拆分设计 + 培训手册（md/pdf）+ 配图 docs/images/
├── tools/build.ps1       一键构建/测试/发版（子模块原生核 + 子模块按配置建并自动混淆 + 无兜底/native 哈希/库混淆断言 + harden-release 加固（guard native + 签名 integrity.dat）+ 打包）
├── tools/DocShot/        文档截图 harness
├── tools/LicenseIssuer/  软件授权签发工具（厂商内部，私钥不入库）
└── config.sample.ini     现场配置样例（含逐键注释）
```

---

## 文档导航

| 手册 | 程序① 固化程控 | 程序② 整线网关 |
| --- | --- | --- |
| 操作员 | [固化程控_操作员手册](docs/固化程控_操作员手册.md) | [整线网关_操作员手册](docs/整线网关_操作员手册.md) |
| 客户技术工艺 | [固化程控_客户技术工艺手册](docs/固化程控_客户技术工艺手册.md) | [整线网关_客户技术工艺手册](docs/整线网关_客户技术工艺手册.md) |
| 内部 | [固化程控_内部手册](docs/固化程控_内部手册.md) | [整线网关_内部手册](docs/整线网关_内部手册.md) |

- [两程序拆分设计](docs/重构设计_20261028.md) —— 架构边界与 Phase 路线
- [整线过账 MES 数据项与接口映射](docs/整线过账_MES数据项与接口映射_20261210.md) —— K 列 43 项 → 6 接口
- [整线过账 配置手册](docs/整线过账_配置手册_20261210.md) —— 现场改 `mes_posting.json`
- [整线过账 初版交付说明](docs/整线过账_初版交付说明_20261210.md) —— 实测步骤 + 客户确认清单
- [AGENTS.md](AGENTS.md) —— 维护规范（开工必读）｜[CHANGELOG.md](CHANGELOG.md) —— 版本日志
- 6 份培训手册（固化程控 / 整线网关各 操作员 / 客户技术工艺 / 内部）与 V0.0.124 行为同步；
  配图 25 张由 `tools/DocShot/check_config.py` 白名单锁定，`check_docs.py --pdf` 校验
  标题 / 配图 / 客户版禁词 / PDF 齐全；PDF 版在 `docs/pdf/`（由 `md_to_pdf.py` 生成，均 >50KB）。

---

## 配置自愈

`config/` 目录的 JSON/INI 缺失或损坏都会自动按缺省模板重建（点表 / 工艺
策略 / 工单数据库 / 整线过账映射 `mes_posting.json`），开箱即用；所有配置键见
[`config.sample.ini`](config.sample.ini) 逐键注释，整线过账映射见
[`config.sample.mes_posting.json`](config.sample.mes_posting.json)。
两程序连接参数、Web 接口地址、扫描周期全部支持界面修改并
**保存即热生效**，无需重启。

---

## 渲染排障（显卡异常 / 远程会话对照）

界面圆角与窗口投影全部走 WPF 硬件加速。个别现场显卡驱动异常（花屏 / 黑块 /
闪烁 / 投影发糊），或在远程桌面 / 虚拟显示器下怀疑 GPU 渲染有问题时，可用
环境变量一键切**纯 CPU 渲染**做对照——不改任何配置、不影响正常机器：

```powershell
$env:CURELINE_SOFT_RENDER = "1"     # 1=纯 CPU 渲染；不设或 0=正常硬件渲染
.\CureStation.exe
```

启动日志的 `Tier=` 行会追加 `RenderMode=Default/SoftwareOnly`，以这行为准
（`RenderCapability.Tier` 在软渲染下仍可能报 2）。去掉该环境变量即恢复。

