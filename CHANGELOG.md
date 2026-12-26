# CHANGELOG — CureLine（原 PlcMesBridge，V0.0.24 更名）

> VB 老项目复刻融合版，两程序拆分演进中。版本规则：关键行为变化即记一笔。

## V0.0.130（2026-12-26，恢复竞态根治 + 起点自愈 + 启动弹 Owner 修复 + 策略窗恢复直给布局 + 蜂鸣器报警监听日志）

- **背景（用户现场反馈）**：用 V0.0.129 新包加载现场老库（`slot_live_state` 尚不存在，
  只有 `slot_product_trace` 31 条 `end_reason=0` 在架行，A02 13 件 / B03 18 件，
  `curing_started_at` 全为空）后，主界面**仍从 24 小时重新倒计时**；同时现场启动
  弹过 `程序遇到意外错误：无法将 Owner 属性设置为其本身`。
- **① 恢复竞态根治（`SlotCuringMachine`，根因）**：
  - 竞态链：`ModbusPointTableBus.PollOnce` 首轮扫描先发 `ConnectionChanged(true)`、
    紧接着同拍发 `PointChanged` 托盘在架边沿；若此时后台恢复任务还没读完库
    （`RestoreSource == null`），`ConnectionChanged` 触发的 `AlignFromSnapshot` 按
    V0.0.129 就绪闸**延后**，但紧跟的 `PointChanged` 边沿走 `OnPointChanged →
    OnTrayArrived` 直接把托盘当"新到位"从 24 小时重新开计时，并通过 `WriteSlot`
    把 `slot_live_state.curing_started_at` 覆盖成启动时刻——恢复源被清零/覆盖。
  - 修复：状态机新增 `_restorePending` 恢复闸（恢复数据未就绪期间托盘边沿静默，
    等宿主读完库后统一 `AlignFromSnapshot`）；新增 `TryRestoreFromProvider`（恢复
    已就绪但启动对齐时快照尚无该托盘——总线未连上/部分耦合器离线永远不会触发
    `ConnectionChanged(true)`——首次托盘边沿按恢复记录续算）；新增 `_restoreSettled`
    （本进程已处理过的库位后续离开再到位一律走新计时，旧恢复记录不复活）。
    恢复记录合法性过滤抽出 `FilterRestoreRecords` 两路同源。
- **② 已迁移库起点/绑定自愈（`SlotLiveStateStore` + `SlotLiveStateCoordinator`）**：
  - 新增 `app_meta` 键 `slot_live_state_start_fix_v1`（`IsStartFixed`/`MarkStartFixed`）。
    V0.0.129 现场首启被竞态覆盖成启动时刻的已迁移库，升级 V0.0.130 首启时按追溯
    流水仍在架（`end_reason=0`）的库位再对齐一次：`Curing` 行固化起点取"追溯起点
    （真实开计时，缺失则最早绑定时刻兜底）"与库行现起点的**较早者**（按入库/绑定
    时刻倒推剩余时长）、绑定组被写空则补齐产品清单/绑定时刻/上料确认/口径/续接
    前段、追溯仍在架但库行缺失则补插；只做一次（打标记）。
  - 未迁移老库仍走原迁移分支（迁移完成同步打 v2 标记，不重复自愈）。
- **③ 启动错误弹窗 `无法将 Owner 属性设置为其本身` 修复**：
  - 根因：WPF 在 `Application.MainWindow == null` 时会把第一个构造的 `Window`
    自动设为 `MainWindow`；若随后 `Owner = Application.Current.MainWindow`，目标恰
    是自己就抛 `InvalidOperationException`（典型：主窗尚未赋值前 `MainViewModel`
    构造里自愈/校验弹 `ConfirmWindow`）。
  - `CureStation/DialogService` 新增 `Prep<T>`（对齐 CimGateway `Prep`）：排除自身
    且仅挂当前可见窗口（已关闭的启动授权窗可能仍被 `Application.MainWindow` 引用）；
    全部 16 处弹窗/单例窗 Owner 赋值统一改走 `Prep`；`ConfirmWindow` 无 Owner 时
    `WindowStartupLocation=CenterScreen`。`App.OnStartup` 启动授权窗关闭后清
    `MainWindow = null`。
- **④ 工艺策略窗恢复直给布局**：
  - 光栅带恢复 V0.0.127 延时落地前的**单行 9 列**（`94ceced^` 布局）+ 并入
    【延时】秒数输入，撤回 V0.0.128 两行分组；`GrillSwitch`/`GrillSegment` 缩窄
    （字号 12、内边距 8,5 / 10,5）、撤 MinWidth，`MinWidth=1180` 一行放得下；
  - 开关文案三字→两字：门控 `禁用/启用`、报警 `关闭/开启`（XAML FallbackValue 与
    VM 注释/测试断言同步）；
  - 底部按钮恢复直给布局：删 `ApplyTargets`/`ApplyTargetName`/`SyncApplyTargets`/
    `ApplyTemplateCommand`/`ApplyTemplate()` 与 XAML 套用目标下拉；预置选中单按钮
    【套用为自定义策略（保存并激活）】→ `ApplyToCustomCommand`/`ApplyToCustom()`
    固定落到「自定义」（整体覆盖参数并激活，不残留旧覆盖行）；非预置选中
    【激活并生效】【仅保存】；预置拦截提示改【套用为自定义策略】口径。
- **⑤ 蜂鸣器报警监听日志（用户要求：日志里能确认报警是否真实触发）**：
  `SlotCuringMachine.WriteLampThroughBus` 写蜂鸣器（`IoPointRole.Buzzer`）时按写入
  结果进业务日志（`LogBuzzerWrite`）：
  - 报警触发：`机台蜂鸣器：报警长鸣 ON（写入成功）——报警已真实触发`；
  - 报警解除：`机台蜂鸣器：报警解除 OFF（写入成功）`；
  - 写入失败（蜂鸣器 DO 未绑定/耦合器离线）：`机台蜂鸣器：报警长鸣 ON 写入失败
    （报警已报但蜂鸣器未动作；请查蜂鸣器 DO 绑定/耦合器在线，心跳将自动补写）`
    / `报警解除 OFF 写入失败（蜂鸣器可能仍在响；心跳将自动补写）`；
  - 去重：成功写入由 `DedupEffectSink` 记账稳态不重写；失败不记账会被逐拍补写，
    同结果文案只打一次（不刷屏）；现场日志 grep `机台蜂鸣器` 即可核对。
- **测试**：新增 6 例——`SlotCuringMachineTests` 5 例（恢复未就绪时首轮托盘边沿
  不重计、就绪后空快照首次边沿按记录续算、恢复后离开再到位走新计时、蜂鸣器
  报警/解除写入成功日志、蜂鸣器写入失败日志只记一次不刷屏）+
  `SlotLiveStateCoordinatorTests` 1 例（已迁移库被竞态重计后按追溯绑定时刻修回并
  补回绑定）；策略窗用例改写/删 1 例（`ApplyTemplateCommand`→`ApplyToCustomCommand`、
  `PolicyVm_ApplyToCustom_TargetIsAlwaysCustom`；删 `ApplyTargets` 名单用例）。
  全量基线 **735/735**（Debug 实测）。

## V0.0.129（2026-12-26，断电续算入库 + 绑定真源迁 SQLite）

- **背景（用户现场反馈）**：现场关闭软件再打开，主界面正在固化计时的信息丢失——
  **已固化 19 小时变成 24 小时**（= 重新从头计时）；同时用户要求"软件打开时主界面
  能自动同步数据库中的信息，包括产品和库位的绑定、产品入库后到目前的固化时间"，
  并评估策略里的"断电续算"开关是否多余。
- **根因（现场库实证）**：拿现场工控机拷回的 `DataBase\CureLine.db3` 逐表核对：
  - `slot_product_trace` 31 行全部 `end_reason=0`（仍在架），库位 A02 13 件 / B03 18 件，
    `bound_at` / `load_confirmed_at` 齐全；
  - **`curing_started_at` 全为空、`planned_minutes` 全为 0** —— 开计时时刻**从未落库**。
  原因：现场工序是"托盘先到位（状态机开计时）→ 才扫码绑定"，而
    `MarkCuringStarted` 是 `UPDATE slot_product_trace` —— 开计时那一刻库里
    **一个产品行都还没有**，UPDATE 打空集 → 时刻永久丢失；
  - 恢复链路只认 `config/curingstate.json`，且由策略开关 `PersistMinutes` 控制
    （缺省关）→ 重启走"重新开始计时"分支 → 19 小时归零变 24 小时。
- **① 开计时时刻入库（根因修复）**：新增表 `slot_live_state`（**库位维度**实时态，
  一行一库位）承载"在架态"：
  - 绑定组：产品 SN 清单 / 固化口径 / 续接前段分钟 / 绑定时刻 / 上料确认时刻；
  - 计时组：相位 / **开计时时刻** / 锁定时长 / 终止时刻。
  开计时发生在库位维度，**与产品绑没绑无关** → 时刻不再丢（不再依赖产品行先存在）。
- **② 绑定真源从 JSON 迁到 SQLite**：`config/slotbindings.json` 删除，绑定随
  `slot_live_state` 一并存取。理由：现场更新软件整包替换程序目录时 `config\*.json`
  会被覆盖/丢失——绑定一丢主界面"已绑 N 件"全空、扫码白做；而数据库目录是现场
  单独拷贝备份的（本次用户正是靠拷贝 `DataBase` 找回现场信息）。
- **③ 断电续算开关删除**：`CuringPolicy.PersistMinutes` 与策略窗的"断电续算"
  复选框一并删除——恢复改为**恒生效**（有库记录就按记录续算，无记录才重新计时），
  开关已无存在意义（留着反而让人以为"不勾就不续算"）。
- **④ 启动恢复链路**：主窗启动后台读库 → 灌绑定会话（卡片显示"已绑 N 件"、
  扫码防呆/放回件原库位禁回等判定继续有效）+ 灌状态机计时恢复源 → 断电期间
  流逝的时间自然计入固化时长（19 小时不会变 24 小时）。
- **⑤ 老库迁移（现场现库直接可用）**：现场 V0.0.128 及更早的版本没有
  `slot_live_state`——首次启动自动从追溯流水的"未结束行"（`end_reason=0`）按架层
  聚合出在架态写进新表。**现场现库 31 条在架记录因此能直接恢复**（实测：A02
  13 件 / B03 18 件，起点取最早绑定时刻，剩余时长 = 计划 − 已固化，而非 24 小时
  从头计）。迁移只做一次（`app_meta` 打标记）——人工解绑不改追溯历史行，重复迁移
  会把解绑产品"复活"。
- **⑥ 就绪闸（竞态修复）**：总线连接可能早于数据库读取完成——恢复源未就绪时
  `AlignFromSnapshot` **整体延后**（什么都不做），等库读完再重试对齐；
  绝不在此刻"重新计时"把已固化时长清零（这正是 19→24 小时的最后一个坑）。
- **⑦ 架构调整**：状态机不再碰存储介质——持久化改为 `RuntimeChanged` 事件
  （宿主写 SQLite），恢复改为宿主注入 `restoreProvider`（纯内存读，状态机大锁内
  绝不做 DB IO）；扫码会话同样改为 `SlotChanged` 边沿（宿主写库）。
- **⑧ 落库合成口径**：绑定组（扫码会话）+ 计时组（状态机）**合成一行一次写完**
  （`slot_live_state`），不会出现"绑定写了一半、计时是旧的"两套账；两组都空
  （托盘取走）→ 删行。
- **测试**：`SlotLiveStateStoreTests` 新增 6 例（存取往返 / 整行覆盖 / 删行 /
  老库迁移聚合 / 已离架库位不恢复 / 坏 JSON 不抛）+ `SlotLiveStateCoordinatorTests`
  新增 5 例（绑定+计时合成 / 只改计时不丢绑定 / 两侧空则删行 / 启动恢复 /
  老库自动迁移）+ 状态机恢复用例重写（恢复源注入 / 无恢复源走重计 / 脏记录丢弃 /
  **恢复未就绪则延后对齐**）+ 绑定会话用例改走 `SlotChanged` 边沿。
  全量基线 **730/730**（Debug 实测）。

## V0.0.128（2026-12-26，授权加固三项补强 + 工艺策略窗光栅带排版重做）

- **背景**：上一版（V0.0.127）完成混淆加固链适配后，对"当前加固强度"做了一次**实测评估**
  （6 组篡改对照实验 + ILSpy 反编译实测），结论是：文件级/反编译级防线已很强，但仍有
  三个真实缺口。本次按缺口补强，不做重复造轮子。
- **① 主判定令牌化（放行票据双向核销）**：
  - **真实缺口**：`KxLicIsAllowed` 返回的是**裸 int**，托管侧拿到 bool 后无法辨别它是
    native 亲口说的，还是被**内存 hook / IL patch** 改成了 true。feature 令牌
    （`CheckFeature` → MES 组帧回传核销）此前只覆盖"数据出口"这一侧，**主判定路径没有票据**。
  - **做法**：子模块 native 新增两个导出（序号 31/32）：
    `KxLicIssueGrant`（在"授权态可用 + 完整性通过 + 无调试器"时签发一次性票据并记入
    native 内部账本）与 `KxLicVerifyGrant`（重算 HMAC 比对 + 查账本 + **一次性消费**）。
    托管侧 `LicenseGate.IsProductionAllowed()` 改为**签发→回传核销**两步都成功才算放行。
  - **为什么不用非对称签名**：离线软件要自证就得把私钥随包分发（提取成本不为零），
    而"托管侧持公钥验签"防不住"托管侧被整体改写"。双向核销把**信任锚点留在 native 内部**——
    伪造 bool 返回值失去意义（拿不到 native 签发的票据），伪造票据也不可能
    （密钥只在 native 内存，运行期还原、用完清零）。
  - **防"两张令牌互相冒充"**：放行票据用**独立密钥域 + 独立账本 + 独立域标签**，
    与 feature 令牌互不通用。
  - **新导出进入自校验守卫名单**（`CheckModuleCodeIntact` 的入口字节比对名单），
    防"只 patch 签发或核销其中一处"的单点绕过。
- **② 反调试补强**：
  - **硬件断点检测补 Dr7 使能位**：原实现只查 `Dr0~Dr3` 的**值**——调试器可以"下了断点
    但当前不在断点上"（寄存器值清零、Dr7 的 L0~L3/G0~G3 使能位仍置位），只查值会漏判。
    现补查 Dr7 的本地/全局断点使能位与 LE/GE 单步位。
  - **线程隐身**（`NtSetInformationThread(ThreadHideFromDebugger)`，仅 ReleaseGuard 发布态启用）：
    把当前线程从调试器线程枚举里隐藏——调试器附加后看不到本线程，就无法"挂线程下断点/
    改寄存器"做动态补丁，把动态补丁成本从"能附加就行"抬到"必须换别的注入手段"。
- **③ 完整性清单覆盖全包**：
  - **真实缺口**：清单此前只锁 4 个文件（两程序 DLL + Core + Kaleidoscope + native），
    **第三方 DLL（Newtonsoft.Json / HslCommunication / System.Data.SQLite / NModbus…）
    与 deps.json / runtimeconfig.json 不在清单内**——替换这些文件即可注入代码或改依赖解析，
    绕开整套清单校验。
  - **做法**：`tools/build.ps1` 新增 `Get-ProtectedFileList`，清单扩到 **21 个文件**
    = 顶层全部 dll/exe + deps/runtimeconfig json + `runtimes\win-x64\native\*.dll`
    （Windows 实际加载的原生库，含 SQLite.Interop.dll）。
  - **刻意排除**：非 win-x64 的 runtimes 子目录（本机不加载，纳入只让清单膨胀且每次校验
    多读几十 MB）、`config\config.ini` 等运行时产物（内容随运行变化，纳入必然误报）。
  - **断言升级**：打包段从"清单含这 4 个文件"改为"**清单逐个覆盖每个应受保护文件 +
    条目数与文件数一致**"——只断言"含某几个"等于留缺口。
  - **现场影响（必读）**：清单现在也覆盖**启动入口 exe 与依赖解析 json**——
    任何替换/改名 exe 或改 deps.json 都会导致清单校验失败 → 软件判未激活。
    这是预期行为（发布包应**整体替换**，不是单文件热更）。
- **④ 工艺策略窗光栅带排版重做**（用户目检反馈）：
  - **问题**：V0.0.127 给"光栅报警"组加了【延时】输入后，该组变成竖排两行，
    与其它单行项不在同一基线；且横向 `Grid` 的 `Auto` 列在窗口变窄时会把
    "常开/常闭""人工/自动"两组分段按钮**压变形（实测重叠）**。
  - **做法**：光栅带改为**两行分组**——行1 = 标志物 + 光栅门控（标题/副文/开关），
    行2 = 光栅报警（开关 + 延时同行）/ 信号类型 / 报警解除；三项单行、基线对齐、
    各自竖分隔；分段容器加 `MinWidth`（宽度不足时留白而不压扁按钮）；
    门控开关从行尾挪回标题右侧（`HorizontalAlignment=Left`），与标题一眼同组；
    行2 左缩进 54px（= 标志物宽 42 + 间距 12）与行1 标题文字左缘对齐。
  - **光栅延时的配置形态**：经确认**保持现状**（工艺策略字段，策略窗【光栅条】内编辑，
    缺省 1 秒，保存即热生效）——与"光栅五项统一跟随策略"（V0.0.96 用户拍板）口径一致，
    不引入第二处真源。
- **测试**：`LicenseTests` 新增 3 例（票据：未激活签发失败 / 伪造票据核销失败 +
  跨 nonce 失败 / 已激活态签发+核销+**重放失败**+换 nonce 绑定）。
  全量基线 **723/723**（Debug 实测；新增"已激活闭环"用例在有厂商私钥环境**真实执行**，
  非跳过）。

## V0.0.127（2026-12-26，子模块升 V2.11.7 混淆加固适配 + 光栅报警延时与信号监控）

- **背景**：① 子模块 kaleidoscope 上游已到 **V2.11.7**（V2.11.3~V2.11.7 五版加固：
  宿主混淆模板与 ConfuserEx 统一入口、独立完整性密钥、托管侧独立完整性校验、
  完整性校验按项目隔离），宿主发布链必须跟上——否则新库 Release 包会因
  "托管侧校验缺 integrity.dat / 清单缺 VERSION 行"被判未激活（现场表现=软件激活不了）；
  ② 客户反馈"**光栅还是有偶尔的误报**"：托盘/料车掠过、手瞬时伸入即亮红灯+蜂鸣，
  操作员要逐条人工复位，误报成了噪声；客户提议按"光栅持续时间"判定。
- **① 子模块升 V2.11.7 + 混淆加固链适配**：
  - 子模块指针 `f85102d`（V2.11.2）→ `9cde993`（V2.11.7）。
  - **完整性校验按项目隔离**（V2.11.7）：生成 CureLine 专属完整性密钥对——私钥
    `tools/LicenseIssuer/tools/IntegrityKey`（DPAPI 保护，gitignore，绝不入库/不入包），
    公钥 `tools/integrity-pubkey.txt`（入库，非秘密）；清单 header 固定
    `CURELINE-INTEGRITY-V1`（不再与其它宿主共用 `RFIDPOSTPRO-INTEGRITY-V1`）。
  - 构建链四处同源（`tools/build.ps1`）：
    ① 子模块 msbuild 注入 `/p:KxIntegrityInjected=true` + Header + PubKeyB64
       （托管侧 `IntegrityGuard` 读注入值，未注入才回落历史公钥）；
    ② 原生授权核 `build-native.ps1 -IntegrityHeader/-IntegrityPubKeyB64`
       （native 期望值 == 清单实际值——V2.11.7 踩坑记录：只验单侧会漏掉 header/公钥
       错配，现场表现=发布版恒判未激活）；
    ③ `harden-release.ps1` 传 `-Header/-PubKeyB64/-IntegrityPubKeyB64/
       -RequireIntegrityVersion/-Version`；
    ④ 清单写 `VERSION` 行 + 程序集版本号注入（`/p:Version`，版本真源=CHANGELOG
       最新版本；exe 文件版本 / 清单 VERSION 行 / 发布包目录名三处同源）。
  - **完整性签名私钥与激活码私钥分离**（V2.11.4 起口径）：清单改用完整性私钥签，
    激活码私钥只管激活码——激活码私钥泄露不牵连完整性清单。
  - 测试输出目录同样生成 `integrity.dat`（Release 下托管侧缺清单一律判未激活，
    授权用例必红）；清单必须在测试构建**之后**生成（构建改 DLL 哈希会让清单失效），
    测试用 `--no-build`。
  - ⚠️ **换钥连带影响（现场必读）**：完整性公钥换新后，旧包的清单是用旧私钥签的——
    **新程序**验旧包清单会失败（现场表现=软件被判未激活）→ **现场必须整包替换**
    （不能只换 exe）；旧包自带旧程序仍自洽，不受影响。
  - ⚠️ **换钥后必须走 `tools\build.ps1` 重建**（宿主对子模块是"引用编译产物"，
    不是 ProjectReference）：子模块库里的注入公钥是**构建那一刻**的值——只换公钥
    文件而不重建子模块，库用旧公钥验签、清单用新公钥签 → 托管侧判未激活
    （表现=授权用例莫名红、程序激活不了）。测试链已内置同源校验
    （`tools/gen_test_integrity.ps1` 扫库内嵌公钥，与 `tools/integrity-pubkey.txt`
    不一致直接报"请用 tools\build.ps1 重建子模块"，不等到授权用例炸才发现）。
- **② 光栅报警延时（随策略保存/激活）+ 光栅信号监控日志**：
  - 新增策略字段 `CuringPolicy.GrillAlarmDelaySeconds`（秒，缺省 **1.0**）：
    被挡**持续**达到该时长才报警（`0`=立即报警=老行为）。**行业常规 1.0 秒**：
    安全光栅本体响应时间 10~30ms，电气抖动与物料掠过多在 0.2~0.5s，监控型
    （非安全回路）光栅防误报的常规做法是"被挡持续 0.5~1s 才判有效遮挡"；
    1 秒能滤掉托盘/料车掠过，又短到操作员无感（红灯晚亮 1 秒）。
  - 状态机（`SlotCuringMachine`）：新增遮挡起点计时（首次被挡记起点 / 让空清零 /
    再次被挡重新计时），边沿与 Pump 两条报警路径统一走"遮挡时长 ≥ 阈值才报"；
    **门控闸不加延时**（托盘到位要光栅让空才计时是工艺防呆，加延时等于拖慢开计时）。
  - 策略窗光栅条新增【延时】秒输入（0~60，非法值回弹），随保存/激活落库；
    校验器新增范围校验（>60s 等于关掉报警，不许落盘）。
  - **日志增强（误报排查第一手数据）**：① 每次光栅信号变化记一条原始读数
    （侧别 + 原始 ON/OFF + 按当前极性的挡/空解释 + 当前双侧摘要），同一仓位
    1 秒内的连续变化合并计数（防刷屏）；② 遮挡开始 / 恢复让空各记一条并带遮挡
    时长，短暂遮挡明确写"未达报警延时阈值，忽略"；③ 报警日志带"遮挡持续 N 秒"。
    → 现场看日志即可判定误报根因（物料掠过 / 对位漂移 / 线路抖动 / 真有人）。
- **测试**：`SlotCuringMachineTests` 79 例全绿（新增 5 例：延时未到不报、到期才报、
  短暂遮挡忽略且日志写明、信号监控日志、延时 0 立即报、门控不受延时影响）；
  `CuringStationViewModelTests` 补策略窗延时编辑/回显/落库用例。全量基线 720/720
  （Debug 与 Release 均实测全绿；Release 下托管侧独立完整性校验走真实验签路径）。
- **顺手修两处既有问题**：① `PointTableVm_TestAll_ReportsPerDeviceResult` 脆弱点
  ——`AddDevice` 只带 Name+Ip（新设备端口是缺省 502）→ 该用例实际去连本机 502，
  并行跑时若别的用例占着 502 就会偶发红；现显式把两台都锁死"必然拒绝"的端口 1。
  ② `tools/DocShot` harness 桩漏了 V0.0.125 新增的 `IDialogService.ShowSlotBinding`
  → 截图 harness 从 V0.0.125 起就编不过（已补桩，截图链恢复）。

## V0.0.126（2026-12-23，确认/提示弹窗统一自绘风格 + 启动/界面卡顿优化）

- **背景**：① 库位绑定管理窗【解除待放回】弹出的确认框是原生 `MessageBox`
  （系统灰底方框+蓝问号），与软件圆角主题弹窗风格完全不搭（用户截图要求改同风格）；
  ② 用户反馈"固化程控编译启动后总是感觉有点卡"——复测定位：启动链路有同步 DB/
  建表重活、首帧 30 卡模板过重且悬停会打破投影缓存，另每拍重复拼字符串。
- **① 确认/提示弹窗统一软件风格（自绘，去原生 MessageBox）**：
  - 新增 `ConfirmWindow`（继承 `ChromeDialogWindow` 圆角骨架，品牌蓝渐变标题条+
    主题键 `Brush.Fresh.*`+ `FreshButton`/`FreshPrimaryButton`）+ `ConfirmDialogViewModel`
    （确认=取消+确定；纯提示=单【知道了】）。`DialogService.Confirm` / `ShowMessage`
    全部改走它，不再调 `MessageBox.Show`（嵌套模态时 Owner 取当前活动窗，确认框不会
    被父弹窗盖住；✕/Esc=取消，主按钮 IsDefault 回车=确认；后台线程调用兜底封送 UI）。
  - `App.WaitDatabaseBootstrap` 挂接：登录窗/用户管理窗打开前等待后台建表播种收口。
  - 测试：`ConfirmDialogTests` 4 例锁确认/取消/单按钮/标题兜底。
  - GUI 冒烟（临时目录 dev 登录→设置→库位绑定→待放回产品→解除）：确认框渲染与
    软件其它弹窗同族（蓝标题条/圆角/底栏取消+蓝色确定），点【确定】执行解除并回刷
    列表（2 件→1 件+底栏绿字），Esc 可取消关窗——截图目检通过（临时件已清）。
- **② 启动/界面卡顿定位与优化**：
  - **实测定位**（Dev Debug，Win32 `SendMessageTimeout(WM_NULL)` + 分段打点）：
    进程起→主窗出现约 1.1~1.8s（波动来自冷盘/系统负载；进程起→OnStartup ~0.4s、
    授权指纹/校验 ~0.1~0.3s、MainViewModel 构造 ~0.1~0.4s、MainWindow 解析 ~0.17s、
    `Show` 首帧 ~0.6s 其中 30 卡构建约 0.25s+WPF/D3D 首帧基线 ~0.35s）；空闲/悬停
    UI 线程 WM_NULL 平均 0.5ms、最大 ~10ms，500ms 拍单次 0.15~0.9ms——**不是刷新
    定时器卡，也不是内存/句柄问题**。真凶是启动期同步重活 + 卡片模板细节：
    `OperatorStore.EnsureSeeded`+`EnsureDatabase` 同步挡在主窗前（暖盘 ~80ms、冷盘
    实测 ~0.57s）；`SlotProductTraceStore.EnsureSchema` 同步跑 UI 线程（~20ms 暖/
    ~0.17s 冷）；每卡内嵌 5 个 TextBlock 的 ToolTip（30 卡=150 元素+绑定随首帧建出）；
    悬停描边改在挂了 `BitmapCache` 的投影垫层上→鼠标扫过就缓存失效重算高斯投影；
    Idle 计划文本/大数字文本每拍无条件重拼分配字符串。
  - **启动 DB 引导下沉**：`App.OnStartup` 删掉主窗前的 `EnsureDatabase`+
    `EnsureSeeded`，改在主窗首帧后 `StartDatabaseBootstrap()` 后台跑（不抢首帧
    XAML 解析/渲染的盘与 CPU）；`DialogService.ShowLogin`/`ShowAccounts` 入口
    `WaitDatabaseBootstrap()` 收口（正常 0 等待；超时/失败只记日志不拦窗）。
  - **追溯库后台建表 + 惰性兜底**：`MainViewModel` 构造把 `EnsureSchema` 与
    `LoadTakeOutIndex` 合入同一后台任务（UI 线程零 DB IO）；`SlotProductTraceStore`
    新增 `_schemaGate`/`_schemaReady` 与 `EnsurePrepared()`——所有 DB 公共方法入口
    未建表就先补建（幂等），保证扫码事件抢先到达也不会撞"no such table"；新增 1 例
    测试锁此语义。
  - **卡片轻量化**：ToolTip 五段合并为 VM 单字符串 `SlotTip`（`Refresh` 内容变化
    才重拼，XAML 单绑定替代 5 个 TextBlock；文案逐行与原五段一致）；悬停描边从
    投影垫层挪到内容层透明浮层边框（厚度随 Kind 对齐 1/1.5，不碰 `BitmapCache`
    缓存，视觉同旧）；`RackSlotViewModel` 大数字/副文按"分钟值+单位"缓存命中跳过
    重拼，`PlanText` 按"分钟+单位"缓存。
  - **验证**：`dotnet build` 0 警告 0 错误；全量 **713/713** 通过；温盘复测 VM 构造
    少 ~20~30ms（启动总时长仍受冷盘/WPF 首帧基线影响，已把可控同步重活全部移出
    主窗出现前路径）；GUI 目检卡片/悬停/提示正常、Mock 流程渲染正常。
- **文档同步**：AGENTS（关键文件/测试基线 713/启动性能口径）、README（徽章/示例/
  说明）、培训文档内部手册测试基线 713 并重转 PDF（`check_docs.py --pdf` ALL PASS、
  `check_config.py` 退出码 0）。

## V0.0.125（2026-12-23，库位绑定管理（管理员+解绑）+ 原库位禁回适用范围消死锁）

- **需求/背景**：现场测试反馈"把一个产品和库位绑定后，拿出来后续怎么也无法重复
  放入该库位"。根因两条：① 放回件"禁放回原库位"写成终身禁回——待放回台账只在
  `AddBound` 成功后才清，而放回原库位在 `BindProduct` ① 就被拦、永远到不了
  `AddBound`（死锁）；② 库位在制（状态机占用）时绑定簿已清/未清状态下没有人工解绑
  入口，且误扫无法撤销（整盘清空也被占用闸拦）。用户拍板两项都做：
  **先修原库位禁回适用范围消死锁 + 提供分类解绑（不做万能删绑）**。
- **① 原库位禁回适用范围（消死锁）**：
  - `SlotCuringMachine.IsSlotCuringRunActive(rack,level)`：判"本轮固化已开计时且
    托盘未离开"（`Curing`/`Done`/`Terminated`）——**不含 WaitingGate**（与
    `IsSlotOccupied` 刻意分开：正常放回时托盘已先放到原库位，处于 WaitingGate，
    不能误判成同一盘未结束；`IsSlotOccupied` 仍含 WaitingGate，服务"在制库位
    不许加新产品 / 不许整盘清空"）。
  - `SlotBindingSession` 新增构造可选参 `originSlotBusyProvider`（宿主注入
    `IsSlotCuringRunActive`；Core/测试缺省 null=恒否）。`BindProduct` ① 仅当
    "原库位==当前库位且 `originSlotBusyProvider`=true" 才返回 `ReturnToOriginBlocked`;
    原库位已离架空闲/新一轮 WaitingGate 放行进入续接/全新口径确认弹窗——绑定成功
    `ProductBound` → 追溯库 `AddBound` 清待放回台账（死锁消除）。
  - `SlotReloadPrompt.IsOriginLocation`（`LocationCode == PreviousLocationCode`）+
    `SlotReloadViewModel` 文案改口："原库位上一轮已结束，本次仍放回库位 X…"；
    新库位文案不变。
  - 宿主 `MainViewModel` 两处 `SlotBindingSession` 装配（InitScanner /
    ApplyScannerOptions）注入 `originSlotBusyProvider`；`ReturnToOriginBlocked`
    拦截弹窗文案改为“原库位本轮固化未结束…请放其他空库位，等原库位离架空闲后
    同一产品可放回原库位并弹口径窗”。
- **② 解绑功能（管理员+，分两类）**：
  - **库位绑定**：`SlotBindingSession.RemoveProduct`（逐件移除误扫产品，**任何状态
    含在制都允许**；清 `ResumePriorMinutes` 该 SN 键、重算 `CureBasis`
    〔剩续接=Resume / 剩其他=Fresh〕、移除最后一件事删整条记录；等待该库位时
    删空则回等库位码）与 `ClearSlot`（**在制库位禁止整盘清空** →
    `SlotUnbindResult.BlockedOccupied`——用 `slotOccupiedProvider`〔含 WaitingGate〕
    兜底，在制只能用 RemoveProduct 逐件纠正）；新增 `SlotUnbindResult` 枚举与
    `IsSlotOccupiedByMachine` 查询；均落盘 `Persist` + `Changed` + 解绑日志。
  - **待放回履历**：`SlotProductTraceStore.DismissTakeOut(sn)`——把该 SN 的中途取出
    历史行盖 `takeout_dismissed=1`（**不删历史行**，追溯报表仍能查到）并从内存台账
    移除；`LoadTakeOutIndex` 过滤 `COALESCE(t.takeout_dismissed,0)=0`，重启不再入账；
    `EnsureSchema` 老库缺列自动 `ALTER TABLE` 补列（缺省 0）；解除后该 SN 按全新件
    处理（可回原库位、不弹口径窗），以后重新上料再被中途取出会重新入账（新记录
    dismissed 缺省 0）。
  - **界面**：新增 `SlotBindingWindow`（`ChromeDialogWindow` 骨架，1200×800@125%DPI
    内 960×640）+ `SlotBindingViewModel`（程序①私有）——两个页签：
    ① 库位绑定（每库位卡：库位码/空闲或在制·禁止整盘清空/上料确认/件数/清空按钮
    〔在制置灰 Ability=CanClear〕/逐件 SN + 口径 + 移除）；② 待放回产品（DataGrid：
    SN/原库位/取出前已固化/取出时刻 + 解除按钮）。所有操作先 Confirm 二次确认；
    DismissTakeOut 的 DB 写走 `Task.Run` 后台线程后 `UiInvoke` 回 UI 刷新（铁律 2）；
    页签按钮用 RadioButton + Command 切显隐（Theme Fresh 键板，Visibility 缺省值
    全写在 Style Setter）；空态文案去重、底部操作结果提示 + 刷新/关闭。
  - **接线**：`IDialogService.ShowSlotBinding(session, trace)` + 生产
    `DialogService`（传 Confirm 与 LocalLogService 日志；FakeCureDialogService 桩同步）；
    `MainViewModel.OpenSlotBindingCommand` → `Gate(OperatorRole.Admin,"库位绑定管理")`
    → 开窗后兜底 `RefreshSlots/RefreshScanState`；`MainWindow.xaml` 设置 ▾ 下拉加
    【库位绑定】（`Geo.Edit` 图标，admin/dev 可见）；`SettingsToolTip` 列表补
    “库位绑定”。解绑只清运行期绑定/台账，不动状态机相位/计时/计划，不删追溯历史行。
- **测试**：全量 **708/708**（+18 例）：`SlotBindingTests` 修改原库位拦截用例（需
  originBusy=true）+ 新增原库位空闲放行/新一轮 WaitingGate 选 Fresh/RemoveProduct
  逐件/在制逐件允许/重算口径/空闲清空/在制禁清/空库位清空回等库位码；
  `SlotProductTraceStoreTests` +2（DismissTakeOut 出台账+重启不再入账+历史行保留+再取
  重新入账；老库缺列迁移）；`SlotCuringMachineTests` +1（IsSlotCuringRunActive 相位
  判据 WaitingGate/Curing/Done/Idle）；新增 `SlotBindingManageTests` 7 例（VM 装载、
  页签、移除确认/取消、在制禁清→空闲清、解除待放回异步、口径窗文案、主窗管理员+
  门禁与传参）。`dotnet build` 0 警告 0 错误。
- **GUI 冒烟**：临时目录拷贝程序 + Simulate=1 + Mock 启动（不碰用户运行目录），
  dev 登录 → 设置 ▾ → 库位绑定 打开「库位绑定管理」（XAML 解析/资源键/空态/待放回
  计数渲染正常，截图目检通过；两页签与按钮交互由 VM 单测锁定）。
- **文档**：固化程控 操作员/客户技术工艺/内部 3 份手册同步（放回三闸新口径 +
  设置 ▾ → 库位绑定两页签/解绑口径 + 内部实现/库表列/门禁/测试基线 708；
  操作员手册新增 §5.2「找管理员【库位绑定】解绑」、客户技术工艺手册新增
  「放回件与人工解绑（现场异常处理）」小节与排障项、内部手册补工序链⑩改写/
  ⑪新增/库位绑定管理窗/排障 FAQ 14）；整线网关内部手册交付自检测试基线同步
  708；`md_to_pdf.py` 重转全部 6 份 PDF（固化程控 3 份 1.50~2.78 MB、整线网关
  3 份 0.74~1.64 MB，均 >50KB），`check_docs.py --pdf` ALL PASS、
  `check_config.py` 退出码 0；README/AGENTS 同步。

## V0.0.124（2026-12-23，子模块升 V2.11.2：加固工具链通用化 + KxLiquidGlassBar 取消选中修复）

- **需求/背景**：用户要求把 kaleidoscope 子模块更新到最新版本并做对应接入，随后执行混淆加固、重新产出可部署的发布包。
- **子模块升级（`extern/kaleidoscope` V2.11.0 → V2.11.2，`c1bb602` → `f85102d`）**：
  - V2.11.1 加固工具链通用化：新增 `Tools/obfuscate-host.ps1`（用 Obfuscar 的宿主统一混淆入口：
    模板占位符替换 + 明文消失 / 契约名保留 / 禁止名断言）；`Tools/harden-release.ps1` 新增
    `-SkipNative`（复用已自行构建 / 签名的 native，防重编改哈希）与 `-AllowRenamedPublicApi`
    （全量改名宿主跳过 `LicenseGate` / `IsProductionAllowed` 正向断言）；`Tools/build-native.ps1`
    的 stamp 改为「源指纹 + 产物 SHA256」两行（修复 Debug/Release 共用 `-OutDir` 时的增量误跳过）；
    库内模板 `Tools/obfuscate.xml` 加 `UseUnicodeNames=true`（内部名改为不可读 Unicode，公开 API 保持 ASCII）。
  - V2.11.2 修复：`KxLiquidGlassBar.OnIsActiveChanged` 在 `IsActive` 变 true/false 都通知，
    全部取消选中时胶囊立即收起（宿主未使用该控件，无代码改动）；`Kaleidoscope.UI` 版本号
    2.11.0 → 2.11.2；同步库 README / CHANGELOG / agent-index。
- **宿主接入核对**：
  - `tools/build.ps1` 调用的子模块接口（`build-native.ps1 -Configuration … -Force`、
    `harden-release.ps1 -TargetDir/-Files/-KeyFile/-ForceNative`、`make-integrity.ps1 -Verify`）
    在 V2.11.2 全部向后兼容，无需改脚本；宿主用 ConfuserEx 混淆三 DLL + 库 Release 自动混淆
    `Kaleidoscope.dll`，`obfuscate-host.ps1`（Obfuscar 宿主入口）与本宿主无关、不接入。
  - 新模板 `UseUnicodeNames=true` 下库混淆指纹断言（`LicenseGate` / `IsProductionAllowed` 保留、
    `KxSecurityNative.dll` / `KxNative` 明文消失、无 `KX_DEV_LICENSE`）经本次 Release 构建全链复验通过。
  - `AGENTS.md` / `README.md` 子模块版本口径与工具说明同步到 V2.11.2。
- **验证（重打包复验）**：正式发布链 `tools\build.ps1 -Configuration Release -Pack` 9/9 步通过——
  Release 构建 0 警告 0 错误 + 全量测试 690/690 + 库混淆断言 + ConfuserEx 宿主混淆
  （anti tamper/constants/ctrl flow/anti ildasm 全开、4/4 明文消失）+ 混淆版启动冒烟 +
  `harden-release.ps1` 加固与 `integrity.dat` 复核 + 打包自检；
  - **混淆产物真实执行验证**：把发布包内混淆版 `CureStation.dll` / `CimGateway.dll` /
    `CureLine.Core.dll` 替换进测试运行目录后跑全量用例 **690/690 通过**（业务逻辑未被混淆破坏；
    测试目录置于仓库内使 8 条 RepoRoot 文件级契约用例正常寻址）。
  - **部署形态验证**：发布包原样（未激活、Simulate=0）两程序均停在"软件激活"窗；
    演示模式（Simulate=1）CureStation 首启停在"配置自愈"并自愈落盘 `config/pointtable.json`、
    二次启动进入"固化程控"主窗，CimGateway 直达"CIM通信网关"主窗（生成 logs）。
  - **完整性加固验证**：`make-integrity.ps1 -Verify` 对最终发布包 PASS（受保护清单含
    `CureStation.dll`/`CureLine.Core.dll`/`Kaleidoscope.dll`/`KxSecurityNative.dll`），
    篡改副本内 `CureLine.Core.dll` 1 字节后同一校验 FAIL；包内无 pdb / 私钥 / 授权状态 /
    运行态 config.ini。
  - **产物** `out\CureLine_V0.0.124_20261223\`（两程序各 34 文件 / 20.58 MB、20.38 MB，
    本次重打包实测哈希）：
    `Kaleidoscope.dll` `1BA5C19A2B1E8DFD…`（库混淆版，两程序一致）、
    `CureLine.Core.dll` `866702443BD1BE18…`（宿主混淆版，两程序一致）、
    CureStation：`CureStation.dll` `C00A8DB78F0224DB…`、`KxSecurityNative.dll`（guard）
    `41B4EC7C229534DB…`、`integrity.dat` `5F2123703C4365D5…`；
    CimGateway：`CimGateway.dll` `2F3120ADE7749958…`、`KxSecurityNative.dll`（guard）
    `5AD4BC7C7A58228A…`、`integrity.dat` `80EC3A69489A1EF3…`。

- **培训文档 6 份同步 V0.0.124（2026-12-23）**：按当前代码逐节重写/修订两程序
  操作员 / 客户技术工艺 / 内部三套手册，并重转 `docs/pdf/` 6 份 PDF：
  - **程序① 固化程控 3 份**：补扫码三段式 + 放回三闸 + 追溯秒口径 + 过账内置桩/配置窗
    + 光栅四项随策略 + 门禁/空闲登出 + 排障 13 条，内部手册同步 690 用例与程序②
    6 线体 / `mes_posting.json`；18 张 `cs-*` 白名单配图全覆盖。
  - **程序② 整线网关 3 份**：操作员手册与客户技术工艺手册整篇重写（无边框双主题主窗、
    顶栏 V0.0.39「设置 ▾」菜单与门禁、6 线体 3×2 卡片 + 固化架灰卡只读、单机视图
    8 列接口明细 + 触发流、三列日志窗、33 行调试窗与 6 接口字段/报文形状、登录
    admin/dev 两档与独立改密窗、非模态报警窗、FAQ）；客户向两份**不出现** dev 专属
    词（网关设置/网关配置/GatewayConfig/开发者面板）与专属图；内部手册重写覆盖部署
    与授权门禁（`KxSecurityNative.dll` / `integrity.dat` / CheckFeature 1~6 / 防回拨 /
    Simulate 旁路提醒）、网关配置窗（dev 专属、保存即热重建连接）、Modbus 三语义、
    六接口/参数记忆/回写口径、V0.0.115 整线过账映射窗（三层模型、校验、预置 6 线体、
    引擎组包与 7 取值来源、保存即重载）、排障与交付自检（690 用例）；7 张 `gw-*` 配图
    全部引用（含新增 `gw-posting.png`）。
  - **工具链**：`tools/DocShot/check_config.py` 的 `IMG_WHITE` 程序②段末尾追加
    `gw-posting.png`（共 25 张，前 18 张切片不变），内部手册 `REQUIRED_IMGS` 自动覆盖
    全部 7 张；`md_to_pdf.py` 重转 6 份 PDF（740KB~2.74MB）；`check_docs.py --pdf`
    输出 `ALL PASS`、`check_config.py` 退出码 0；README / AGENTS 同步文档导航与白名单
    口径。
  - **文档去版本化 + 客户手册补初始密码（2026-12-23）**：6 份手册全部删去文首
    “适用版本”行、文末“手册版本随 CHANGELOG 同步”行与正文 `V0.0.xx` 版本标注，
    版本演进列表整段删除并改写为现状陈述（技术口径/操作步骤/截图引用/分节标记不变）；
    两份《客户技术工艺手册》补登录账号 `admin` 初始密码 `123456` 及首次登录后
    改密提示（程序①登录窗【修改密码】、程序②「设置 ▾ → 修改密码」，新密码至少
    6 位且不能与旧密码相同）；`check_docs.py --pdf` 全 PASS。

## V0.0.123（2026-12-23，子模块升 V2.11.0：Release 加固链沉淀进库 + 业务点功能授权校验）

- **需求/背景**：此前防调试 / `integrity.dat` 校验链与 native 常量加固只在个别宿主各自实现，
  库侧没有统一入口；用户拍板把加固脚本与 ReleaseGuard 链沉淀到 kaleidoscope 库仓库，
  宿主只传目标目录 / 受保护文件清单 / 签名私钥即可一次加固，避免引用库的其他项目重复造轮子
  且效果参差不齐。
- **子模块升级（`extern/kaleidoscope` V2.10.12 → V2.11.0）**：
  - native 授权核三件套（`KxSecurityNative.def` / `include/kx_license_api.h` / `src/kx_security.cpp`）
    从宿主迁入库仓库 `native/KxSecurityNative/`；编译期 XOR 滚动密钥消除全部敏感明文常量
    （`KxSecurityNative.dll` / `KxNative` / 注册表根 / 产品名 / WMI 类名 / 路径 / 错误文案），
    状态机行为与设备码、激活码逐字节不变；合并 Aging 产品（`0x4154` / `AGING` / `AgingTestSystem`）。
  - 新增库通用工具：`Tools/build-native.ps1`（Debug|Release，`-ReleaseGuard` 出 guard 版到
    `bin\<Configuration>-guard`，`-OutDir` 指定落点，`-Force` 重编，plain 与 guard 产物分离）、
    `Tools/make-integrity.ps1`（生成 / `-Verify` 校验 `integrity.dat` 清单与 ECDSA P-256 签名）、
    `Tools/IntegritySigner/`（签发器，仅供工具链）、`Tools/harden-release.ps1`
    （必填 `-TargetDir` / `-Files` / `-KeyFile`，一步完成 ReleaseGuard native 覆写 + 明文扫描 +
    混淆指纹断言 + 自动补 `KxSecurityNative.dll` 进清单 + 生成并校验 `integrity.dat`）。
  - 库验收 `run-smoke.ps1` **173 PASS / 0 FAIL / 3 SKIP**；`harden-release.ps1` 端到端实测
    guard 生效（篡改受保护 DLL / 坏签名 / 缺清单均被 native 拦截）。
- **宿主侧变更**：
  - 删除宿主 `native/` 目录与 `scripts/build-native.ps1`；5 个 csproj（Core / CureStation /
    CimGateway / Tests / DocShot）改引用子模块
    `extern\kaleidoscope\native\KxSecurityNative\bin\$(Configuration)\KxSecurityNative.dll`
    并调用子模块 `Tools\build-native.ps1`；旧 native 路径全仓清零。
  - `LicenseHost.CheckFeature(int featureId)` 业务功能授权校验入口（演示模式 `Simulate=1`
    短路放行；真实态转发 `LicenseGate.CheckFeature` 走原生核令牌校验；**不引入任何测试 /
    可注入放行后门**）。业务落点：feature 1=启动采集（两程序启动门禁）、2=周期巡检（每小时巡检）、
    3=上报发送（`CuringMesPoster.CanPost` 与 `MesPostingEngine.Post`）、4=导出记录
    （`TraceReportViewModel.ExportCsv` 不弹保存框直接状态提示）、5=保存配置
    （`GatewayConfigViewModel` / `MesPostConfigViewModel` / `ScannerConfigViewModel` 的 Save）、
    6=诊断探针（`MesDebugViewModel.Upload`、`GatewayConfigViewModel` 测试连接 / 测试全部、
    `PointTableViewModel` 测试连接 / 测试全部）。
  - 程序②新增 3 条授权失败提示中文进 `LanguageService` 英文词典并纳入 `LanguageCoverageTests`。
  - `tools/build.ps1`：步骤 2 改子模块 native 构建脚本与路径；步骤 8 混淆版冒烟与步骤 9 打包
    均调用 `harden-release.ps1` 用 guard native 覆写 + 生成签名 `integrity.dat`（清单=
    两程序 DLL + `CureLine.Core.dll` + `Kaleidoscope.dll` + `KxSecurityNative.dll`），断言 guard
    native 与 plain 哈希不同、`integrity.dat` 存在且 `make-integrity.ps1 -Verify` PASS、清单含
    受保护文件名；保密自检新增禁入 `*.pdb`；普通构建仍用 plain native（无需 integrity.dat），
    只有 `-Pack` 链产出加固版。
- **测试**：`TestScope` 新增 `EnableSimulatedMode()`（临时目录写 `[setting] Simulate=1`，
  受影响业务点测试显式启用演示态，不默认开启以免改变模拟 UI 断言）；`LicenseTests` 增
  CheckFeature 演示短路 / 未激活拒绝 / 已激活全通过与业务点拦截用例（保存 / 导出 / 上传 /
  测试连接）；全量基线 **690/690**（Debug / Release 均全绿）。
- **验证**：`dotnet build` 0 警告 0 错误；Debug / Release `dotnet test` 690/690；
  `powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Configuration Release -Pack`
  9/9 步全链通过（guard native + `integrity.dat` 生成/校验 PASS、混淆版冒烟、打包自检
  禁入 pdb）；产物 `out\CureLine_V0.0.123_20261223\`（两程序各 34 文件 / 无 pdb）：
  `Kaleidoscope.dll` `558C50729CB9DF5A…`（库混淆版，两程序一致）、
  `CureLine.Core.dll` `C3BAE6B5F36FEA38…`、
  CureStation：`CureStation.dll` `50F7EC53F3362D18…`、`KxSecurityNative.dll`（guard）
  `2F4A9453CF7A48B1…`、`integrity.dat` `FEF1FC8AD8F9C2A8…`；
  CimGateway：`CimGateway.dll` `2CB679631B4D7831…`、`KxSecurityNative.dll`（guard）
  `62787261FFF572B3…`、`integrity.dat` `CC2639A40D620F29…`。

## V0.0.122（2026-12-23，子模块升 V2.10.12：库 Release 构建自带 Obfuscar 自动混淆适配）

- **需求/背景**：此前授权层混淆只在个别宿主（RFIDPostPro）的发布链里附带用 Obfuscar
  混淆 `Kaleidoscope.dll`，每个宿主各配一套且容易漏（CureLine 的 ConfuserEx 配置漏列
  `Kaleidoscope.dll`）。用户拍板把混淆直接做进 kaleidoscope 库仓库：库自己的 Release
  构建自动产出混淆版 `bin\Release\Kaleidoscope.dll`，宿主引用即得、无需另配。
- **子模块升级**：`extern/kaleidoscope` 由 V2.10.11 升到 **V2.10.12（be12b97）**（已推送到
  子模块仓库 `origin/main`）：
  - 新增 `Tools\obfuscate.xml`（Obfuscar 模板）+ `Tools\obfuscate-release.ps1`（构建时调用、
    缺工具自动下载 Obfuscar 2.2.50 到 `Tools\obfuscar\` 已 gitignore、stamp 幂等、校验通过才
    覆写 bin、失败不污染 bin）；`Kaleidoscope.csproj` 挂 `ObfuscateRelease` 目标
    （`AfterTargets="Build"` 仅 Release）并设 `CopyBuildOutputToOutputDirectory=false` +
    `RegisterReleaseObfuscatedOutput`（保证增量不重复混淆、Clean/Rebuild 正常清理）。
  - **混淆边界**：只处理 `Kaleidoscope.Security` 命名空间，其余 10 个命名空间全部
    `SkipNamespace`；`KeepPublicApi=true` + `HidePrivateApi=true` + `HideStrings=true` +
    `SkipEnums=true` + `ReuseNames=false`——保留 `LicenseGate`/`LicenseCodec`/`LicenseBridges`
    等 public API 名（宿主按名引用不受影响），隐藏并重命名内部/私有类型与成员（`KxNative`
    等），加密 `KxSecurityNative.dll`/注册表根/错误提示等字符串常量。Debug 构建不混淆
    （保留可读 IL/pdb 与 `#if DEBUG` 开发授权兜底）。`Kaleidoscope.UI`（WPF 独立版本线）
    `<Version>` 随版本升 2.10.12。
  - 库侧文档（README 快速开始 ①b +「Release 自动混淆」小节、CHANGELOG V2.10.12）同步；
    库验收 `run-smoke.ps1` **173 PASS / 0 FAIL / 3 SKIP**；Release Rebuild 混淆产物 425984
    字节、校验全过（`KxSecurityNative.dll`/`KxNative` 明文消失、`LicenseGate`/
    `IsProductionAllowed` 保留、无 `KX_DEV_LICENSE`）。
- **宿主侧同步（`tools/build.ps1`）**：
  - 新增 `Test-ObfuscatedSecurity` 判据：`LicenseGate`/`IsProductionAllowed` 公开名存在 +
    `KxSecurityNative.dll`/`KxNative`（ASCII 与 UTF-16LE 双偏移）消失 + 无 `KX_DEV_LICENSE`。
  - 步骤 6 Release 断言三处 `Kaleidoscope.dll`（子模块 `bin\Release`、两程序输出目录）
    均为库自动混淆版且不含兜底；Debug 仅打印 INFO（预期明文 + 含兜底，便于排障）。
  - 步骤 9 打包自检对包内 `Kaleidoscope.dll` 再做一次混淆版断言；`tools/confuse_release.crproj`
    仍只管宿主三个托管 DLL，不用重复列 `Kaleidoscope.dll`（两者互补）。
- **验证**：CureLine `dotnet build` 0 警告 0 错误；Debug/Release 全量 **688/688 全绿**；
  `tools/build.ps1 -Configuration Release -Pack` 全链通过；两程序输出与发布包内
  `Kaleidoscope.dll` 均为库混淆版（425984 字节，sha256 与子模块 `bin\Release` 产物一致），
  `KxSecurityNative.dll` 与本次 native 构建产物哈希一致（`7982DDDC...671A4`）；
  发布包 `out\CureLine_V0.0.122_20261223\`。

## V0.0.121（2026-12-23，子模块升 V2.10.10：授权核下沉原生 DLL `KxSecurityNative.dll` 适配）

- **需求/背景**：kaleidoscope 子模块 V2.10.10 把授权核（设备指纹 / ECDSA 验签 / 五态
  状态机 / 防回拨水位）从托管 IL 整体下沉到纯 native C++ DLL `KxSecurityNative.dll`
  （x64 /MT，`.def` 序号 NONAME 导出），防反编译绕过；托管 `LicenseGate` 改为 P/Invoke
  薄封装，算法与已签发激活码逐字节兼容。
- **子模块升级（破坏性）**：`extern/kaleidoscope` 由 V2.10.9 升到 **V2.10.10（3484e6b）**：
  - 新增 `Security/KxNative.cs`（exe 同目录加载 native DLL，按序号取 15 个导出函数，
    加载失败从严按未激活锁定）；`LicenseGate` 全部判定转发 native，保留原 public API
    并新增 `CheckFeature`。**新版 `Kaleidoscope.dll` 必须与 x64 `KxSecurityNative.dll`
    同目录部署**，缺失时授权不可用。
  - 删除 `Security/LicenseStateIni.cs`（状态文件读写已在 native 内实现，同 `[License]`
    ini 语义）；`LicenseBridges` 移除公开 mock 放行开关 `IsMockLicensedProvider` /
    `IsMockLicensed`（仅留 SQLite 水位桥签名，native 不消费）；`LicenseCodec` 主库
    只留产品常量/设备码前缀，完整托管编解码移到 `Security/LicenseCodec.Full.cs`
    （给测试与签发工具源码链接）。
- **native 构建与接入（新增 `native/KxSecurityNative/`、`scripts/build-native.ps1`）**：
  - native 源码三件（`KxSecurityNative.def` / `include/kx_license_api.h` /
    `src/kx_security.cpp`）按原样落仓；`scripts/build-native.ps1` 用 vswhere 定位 VS C++
    工具链编 x64 `/MT`，产物落 `native/KxSecurityNative/bin/{Debug|Release}/KxSecurityNative.dll`
    （源文件哈希 stamp 增量跳过，`-Force` 强制）；`-ReleaseGuard` 为可选档（定义
    `KX_RELEASE_GUARD` 启用反调试 + `integrity.dat` 校验，CureLine 无签名链，发布默认
    plain 不启用）。
  - 五个工程（`CureLine.Core` / `CureStation` / `CimGateway` / `CureLine.Tests` /
    `DocShot`）加 `<Content>` 按 `$(Configuration)` 拷贝 native DLL 到输出目录 +
    `BuildNativeSecurity` 目标（`BeforeTargets="Build"` 自动调构建脚本）；`LicenseIssuer`
    改为源码链接 `LicenseCodec.Full.cs`、不再引用 `Kaleidoscope.dll`（签发纯托管，不需
    native DLL）；两处链接工程压制上游文件的 CS86xx 可空警告（不改子模块源码）。
  - `tools/build.ps1`：步骤 2 先构建 native（`-Force`）并校验产物；步骤 6 新增两程序
    输出目录 `KxSecurityNative.dll` 存在性 + 与 native 产物哈希一致断言；步骤 9 打包
    自检同样断言；Release 仍断言全部 `Kaleidoscope.dll` 不含 `KX_DEV_LICENSE`。
- **宿主适配（`LicenseHost.cs`）**：`Setup()` 只注入两覆盖点（产品 ID `0x434C`、
  注册表根 `Software\CureLine\License`）；演示模式 `[setting] Simulate=1` 改由宿主
  自管——`IsSimulated` 现读 `config.ini`，`Refresh()` 演示态短路不调原生核，
  `IsProductionAllowed = IsSimulated || LicenseGate.IsProductionAllowed()`，文案走
  演示分支，`TryActivate` 演示态返回 null（不再注入 mock 委托与 SQLite 水位桥）。
  防回拨水位收敛为 `LicenseState.ini [License] WaterMark` + 注册表根 +
  `max(BuiltOnOverride=2026-11-04, exe 文件时间)` 下限，容差 1 小时；旧 SQLite
  `app_meta` 键 `LicenseWaterMark` 退役不再消费。
- **测试同步（`LicenseTests`）**：删 `LicenseStateIni` / `IsMockLicensedProvider` / SQLite
  水位桥三处旧适配；`WriteRecord` 改手工写无 BOM UTF-8 `[License]` ini（原生核只认
  UTF-8）；构造把 `AppPaths.BaseDir` 隔离到临时目录（防演示用例读写真实 config.ini）并在
  Dispose 还原；演示用例改名 `Gate_SimulateMode_Bypasses`（临时写 `Simulate=1` 断言放行
  与文案，关闭后恢复真实态断言 NotActivated）。全量 **688/688 全绿**（Debug/Release
  均实跑）；`tools/build.ps1` Debug 全链与 `-Configuration Release -Pack` 全链实跑通过，
  发布包两程序目录均带 `KxSecurityNative.dll`（与 native 产物哈希一致）且
  `Kaleidoscope.dll` 无 `KX_DEV_LICENSE`。

## V0.0.120（2026-12-22，主窗扫码提示醒目化：实底分色胶囊 + 扫码图标 + 呼吸动效）

- **需求（客户反馈）**：主窗统计行中间的「请扫库位码」提示不醒目——原为白/玻璃底
  小胶囊 + 8px 小圆点 + 11.5px 灰蓝字，与左侧五个统计胶囊同款，操作指令被当成
  普通统计数字；黄色待扫产品码、红色未绑告警也只换小圆点颜色。
- **视觉升级（`MainWindow.xaml` 扫码胶囊 + 双主题 6 键）**：
  - 四态实底分色（`ScanState` 单口径，`RefreshScanState` 唯一写点）：
    `Off` 灰弱（未启用/未配置/未连接，保持原白/玻璃底灰字，不抢眼）·
    `Wait` 蓝实底白字（已连接待扫库位码，2.2s 柔和呼吸）·
    `Product` 黄实底深字（已扫库位待产品码，2.2s 柔和呼吸，右侧仍出【取消】）·
    `Warn` 红实底白字（在架托盘未绑产品，1.0s 告警快呼吸）。
  - 图标由 8px 圆点换为 `Geo.Scanner` 扫码图标（扫描框+条码竖线，描边随前景色），
    文字 11.5→13px SemiBold、胶囊 Padding 11,4→14,6（尺寸略大一档）；
    前景色经 `Border.Tag` 传 Brush（图标/文字同源）。
  - 主题键（Light/Dark 同名异值）：`Brush.ScanPillWaitBg/Fg`、
    `Brush.ScanPillProductBg/Fg`、`Brush.ScanPillWarnBg/Fg`；深色主题蓝/红底压暗
    一档、黄底配深字保对比。呼吸动画走 `Opacity`（DataTrigger 单值互斥，无多动画
    叠加竞态；退出瞬时归 1，沿用报警脉动同款写法）。
- **VM 收敛**：`MainViewModel` 删 `ScanWaitingProduct`/`ScanWarning` 两布尔，
  新增 `ScanState`（"Off"/"Wait"/"Product"/"Warn"，与文案分支一一对应）；
  `ScanConnected` 保留（日志窗系统状态卡仍消费）。
- **文档/测试同步**：AGENTS.md 扫码绑定语义补扫码引导胶囊口径；客户技术工艺
  手册/操作员手册同步四态底色口径（灰/蓝/黄/红，并修正客户手册残留的
  "15 秒没扫码"旧口径）；`CureStationViewModelTests` 未启用用例补
  `ScanState=="Off"` 断言；全量 688/688 全绿。主窗 DocShot 镜头重拍核验
  浅/深主题观感。

## V0.0.119（2026-12-22，「自定义」策略缺省固化时长改 24 小时）

- **需求（用户拍板）**：「自定义」策略的缺省全局固化时长由 120 分钟改为 **24 小时
  （1440 分钟）**；预置模板（标准固化 120/快速固化 60/深度固化 240/分层固化/
  特殊仓位示例）保持原示例值不动。
- **缺省时长真源收口**：`CuringPolicy.DefaultGlobalMinutes = 1440` 一处定义，
  以下落点全部引用它（不再散写 120）：`CuringPolicy.GlobalMinutes` 属性缺省值、
  `CuringPolicyStore.BuildDefaultBook` 的「自定义」策略、
  `CuringPolicyViewModel` 自愈补回「自定义」与编辑区数字错兜底、
  `SlotCuringMachine.FallbackMinutes`（策略缺失兜底）。
- **已落盘配置不覆盖**：现场已有 `config/curingpolicy.json` 的显式值原样保留
  （自愈只补缺失项/缺「自定义」策略时按新缺省补回）；首次启动、删除配置或
  新部署生成的缺省库即为 24 小时。开发机旧运行产物（Release bin / DocShot seed
  的 `curingpolicy.json`）已清理，重启即按新缺省生成。
- **测试/文档同步**：`CureStationViewModelTests` 缺省口径断言与
  `SlotCuringMachineTests` 兜底日志断言更新；`CuringPolicyTests` 新增
  `DefaultBook_CustomIs24Hours_PresetsKeepExamples` 锁定新缺省与预置模板示例值；
  AGENTS.md / `docs/固化程控_内部手册.md` / `docs/重构设计_20261028.md` 同步。
  全量 **688/688 全绿**。

## V0.0.118（2026-12-22，发版构建链集成 ConfuserEx 混淆 + 冒烟验证）

- **发版包必须混淆（`tools/build.ps1 -Configuration Release -Pack` 全自动）**：
  - 新增 `tools/confuse_release.crproj`：与子模块 kaleidoscope 发版链同一套防护组合
    ——`anti tamper`（方法体加密 + 运行时完整性校验）+ `constants`（字符串/常量加密）+
    `ctrl flow`（控制流打乱）+ `anti ildasm`；**`renamer` 故意不启用**（WPF XAML 绑定、
    Newtonsoft.Json 序列化、配置窗/测试反射全按名，改名必断）。
  - 模块口径：.NET 8 的 exe 是原生 apphost（不含 IL），真正混淆的是同名托管 DLL：
    `CureStation.dll` / `CimGateway.dll` / `CureLine.Core.dll`；apphost exe 与第三方/子模块
    DLL 原样保留。
  - ConfuserEx 1.6.0 二进制不入库（`tools/ConfuserEx/` 已 gitignore，缺失时脚本按镜像自动
    下载 v1.6.0）；它是 net472 程序，脚本自动把本机 .NET 8 运行时程序集
    （`Microsoft.NETCore.App 8.x` + `Microsoft.WindowsDesktop.App 8.x`）铺进 stage 作依赖 probe。
  - build.ps1 步骤扩为 9 步：第 7 步混淆（`-Pack` 自动执行）→ 第 8 步混淆版启动冒烟
    （两个程序各起一次演示模式 `Simulate=1` 直达主窗，覆盖 WPF BAML + Core 配置/数据库/JSON
    装载，失败即中止不发未验证包）→ 第 9 步打包时宿主 DLL 替换为混淆产物并逐字节哈希断言
    （防误发未混淆版）；新增 `-NoAntiTamper` 降级档（anti tamper 与运行环境冲突时去掉完整性
    校验，保留其余三项）。
  - 验证：混淆后明文抽查（"软件授权"/"光栅报警"/"固化时间"等字面量在原版 3/1/7 处命中 →
    混淆版 0 命中）；两程序混淆版冒烟均到主窗（固化程控 / CIM通信网关）；全量 **687/687 全绿**。
  - 仓库纪律：`tools/ConfuserEx/` 不入库（工具/中间目录），配置与脚本入库。

## V0.0.117（2026-12-22，追溯库固化时长升级秒口径：中途取出也能看到取出前已固化多久）

- **需求/根因（用户现场反馈）**：现场从库位中途取出产品后，追溯报表"实际固化(分)"
  显示 0（在架未开计时为 -1），客户以为没有记录取出前固化时长。核现场库
  （`DataBase\CureLine.db3`）两条"中途取出"记录：A01 开计时 `23:29:36` → 离架
  `23:30:01`（实际 25 秒）、A02 `11:55:47` → `11:55:48`（实际 1 秒）——旧版
  `MarkLeft(sec/60)` 向下取整到分钟，不足 1 分钟一律记成 0；报警确认路径用
  `TotalMinutes - RemainMinutes` 向上取整分钟且非 Curing 相位会算成整段计划，
  两条路径口径也不一致。
- **秒为事实源（`Core/Data/SlotProductTraceStore`）**：
  - 表 `slot_product_trace` 增 `cured_seconds` 列（INTEGER，-1=未开计时）：
    `MarkLeft`/`MarkTakenOut` 入参改**秒**，写库 = 本轮秒 +
    `prior_cured_minutes×60`（累计口径）；`cured_minutes` 由同一式子整除换算
    （续接基准/汇总的分钟口径保留）；`MarkTakenOut` 返回值改累计秒，待放回台账
    `SlotTakeOutInfo.CuredMinutes` 按累计秒整除 60（向下取整=前段少算、本轮多
    固化，宁多勿少）；`LoadTakeOutIndex` 从 `cured_seconds` 换算。
  - `EnsureSchema` 老库自动升级：缺列 `ALTER TABLE ADD COLUMN` +
    `BackfillCuredSeconds` 回填（中途取出且有开计时/离架时刻 → 按两时刻差秒数
    + 前段分钟×60 还原，现场样本 A01=25 秒 / A02=1 秒；其余已结束行
    `cured_minutes×60`；未开计时 -1）；视图 `slot_trace_summary` 增
    `cured_seconds` 累计列（DROP+CREATE 重建）。
  - 新增 `SlotTraceDuration.Format` 展示文本（`—` / `25秒` / `18分` /
    `8小时` / `8小时30分`：**不足 1 分钟显示秒**、满 1 分钟按分钟向下取整
    显示、小时档零分省略）；`SlotTraceRow.CuredText` /
    `SlotTraceSummaryRow.CuredText` 计算属性。
- **状态机（`SlotCuringMachine`）**：新增 `GetCuredSeconds(rack, level)`
  （Curing=开计时至今 / Done=本轮锁定分钟×60 / Terminated=开计时→终止时刻 /
  WaitingGate 与空位=0），与 `OnTrayLeft` 的 TrayLeft 事件共用 `CuredSecondsOf`
  一处算式（口径不分叉）。
- **宿主（程序① `MainViewModel`）**：`TrayLeft` 直接传秒给 `MarkLeft`；报警确认
  改为 `GetCuredSeconds` 取取出前秒数写 `MarkTakenOut`，终止分支直接传
  `TerminateCuring` 返回的秒；确认日志改"取出前已固化 {格式化文本}"（原"当时
  已固化 X 分钟"）。
- **追溯报表窗**：明细列"实际固化(分)"→"实际固化"绑 `CuredText`、汇总列
  "累计固化(分)"→"累计固化"绑 `CuredText`（列宽 110）；导出 CSV 新增
  "实际固化(秒)"列（保留分钟列，短时取出在 Excel 里也能看到精确秒数）。
- **测试**：`SlotProductTraceStoreTests` 新增 5 例（25 秒中途取出、续接累计秒、
  `MarkTakenOut` 返回秒与台账分钟向下取整、旧 schema 老库回填 25 秒/1 秒、
  时长文本各档）、`SlotCuringMachineTests` 新增 2 例（`GetCuredSeconds` 相位
  口径、WaitingGate=0），既有调用改秒参数；全量 **687/687 全绿**。
- **验证**：对现场库副本执行迁移实测回填 A01=25 秒、A02=1 秒、B03 在架=-1；
  `tools\DocShot\run_docshot.ps1` 全量重拍 ALL PASS（`cs-trace-report.png` 目检：
  实际固化列显示"30分"/"2小时"，列宽正常无截断）。

## V0.0.116（2026-12-22，追溯报表时间筛选换 kaleidoscope `KxDateTimePicker` + SN 模糊查询四路同源）

- **子模块升级**：`extern/kaleidoscope` 由 `359a43b`（V1.6.1）fast-forward 到
  `1250059`（V2.10.9，前进 31 个提交），引入新版 WPF 日期时间选择控件
  `KxDateTimePicker`（日历 + 真实双针时钟卡片）；宿主引用路径不变
  （`Kaleidoscope.UI\WPF\bin\$(Configuration)\net8.0-windows\`）。
- **追溯报表窗（程序①）时间筛选重做**：
  - 起始/结束两个筛选框由「原生 DatePicker 裸模板 + 框内 30 分钟时刻下拉 +
    View 层整框点击转发」整体替换为 kaleidoscope `KxDateTimePicker`——点整个
    输入框弹出卡片，点日期/拖时针分针即时写回 `Value`，底栏"今天/现在"两键，
    点外部/Esc 收起；View 不再承担任何日期交互代码。
  - 样式 `TraceDateTimePicker` 把控件 11 个颜色依赖属性统一绑到本项目
    `Brush.Fresh.*` 双主题键板（换肤自动跟随）；宽高在控件标签上写本地值
    `Width=170 Height=32 MinHeight=32`（库构造预置 190/40 是本地值，Style
    Setter 盖不掉；不覆 MinHeight 会撑高筛选行 8px）。
  - VM 时间模型收敛为 `DateTime? FromDateTime`/`ToDateTime` 直接双向绑定
    `KxDateTimePicker.Value`；`FormatBoundary` 起始端补 `:00`、结束端补 `:59`
    （结束端包含所选整分钟最后 59 秒，同一分钟作起止不算写反）。
  - 起始晚于结束守门抽成 `IsRangeReversed(filter)`，查询 `QueryAsync` 与导出
    `ExportCsv` 共用（导出起止写反时同样只提示、不弹保存框）。
  - 旧 `FieldShell`/`BareDatePicker`/`FreshComboBare` 样式、View 层
    `OnDatePickerShellPreviewMouseDown/Up` 补丁、`App.xaml` 与
    `DocShot/Cure.App.Resources.xaml` 的 `Geo.Calendar` 图标几何全部删除。
- **SN 模糊查询补全 + 通配符转义（Core 共享）**：
  - `SlotProductTraceStore.BuildWhere`：SN 由前缀模糊升级为**任意片段模糊**
    （`LIKE '%关键字%'`），库位码维持前缀模糊；两者统一 `ESCAPE '\'`，
    用户输入先经 `EscapeLike`（先转 `\` 再转 `%`/`_`），`%`/`_`/`\` 按字面量
    匹配——输入 `SN_1` 不会把 `SN-1` 当通配符带出来。
  - `BuildSummaryWhere`：汇总视图补上 SN 与结束原因筛选——同一件产品要同时
    满足两项条件，故收进同一个 `EXISTS (SELECT 1 FROM slot_product_trace t
    WHERE t.rack=s.rack AND t.level=s.level AND t.location_code=s.location_code
    ...)` 筛库位（拆成两个独立 EXISTS 会各命中一件拼出假结果）；汇总行数字
    仍是该库位全量聚合。`QuerySummary`/`CountSummary` 的 FROM 别名统一为 `s`。
  - 明细/统计/导出（`BuildWhere`）与汇总（`BuildSummaryWhere`）四路同源，
    翻页条数与表格行一致。
- **测试**：`SlotProductTraceStoreTests` 新增 6 例（SN 前缀/中缀/后缀模糊、
  `%`/`_`/`\` 字面量、库位码字面量、汇总 SN 筛选/结束原因/同件 AND 组合）；
  `TraceReportViewModelTests` 改写并扩到 11 例（整分钟边界、SN 模糊+通配符、
  重置清空、导出时间守门、汇总页 SN 筛选）。
- **文档与截图**：README、三份固化程控手册、AGENTS 同步；`run_docshot.ps1`
  全量重拍 ALL PASS（`cs-trace-report.png` 目检：两日期框 170×32 与筛选行
  其它输入框对齐、行尾"重置"钮未被挤出）。
- **验证**：`tools\build.ps1`（Debug）：子模块 Kaleidoscope / Kaleidoscope.UI
  重建成功，主方案 0 警告 0 错误，全量测试 **680/680 全绿**。

## V0.0.115（2026-12-10，整线过账初版：配置驱动的通用组包引擎 + API0033 补全 21 字段 + 固化站板级 DMC）

- **背景**：客户 12/10 工艺表 K 列把整线 43 个上报数据项逐项定到 6 个接口，且
  真机地址/生技编号/厂别大多未定。用户拍板"直接做 MES 开发、不确定的全做成
  可配置、现场只改配置不改代码、做成通用（线体可动态添加）"。
- **新增通用组包引擎（程序② CimGateway）**：`Core/Mes/Posting/` 四件——
  `MesPostingProfile`（三层模型：Defaults / Tasks / Items + 校验器）、
  `MesPostingProfileStore`（`config\mes_posting.json` 读写；缺文件生成预置、
  坏文件备份 `.bad` 再自愈、校验问题只提示不阻断）、`MesPostingPreset`
  （本项目 6 条网线 12 个工站的 K 列上报项骨架 + 示例地址）、`MesPostingEngine`
  （后台轮询任务触发字 → 逐项取值 → 按接口自动组包 → POST → 观测事件）。
  取值来源 7 种（Fixed/Param/PlcInt/PlcReal/PlcString/Timer/Now），时机 4 种
  （OnSwitch/OnSwitchStop/Always/OnNg）；0027/0028 一参一条、0030/0031/0032
  按字段合包、0033 一次一条 NG 明细；同字段多值按 `CodeSeparator` 拼接
  （BC_NO=黑盖;FPCA-LH;FPCA-RH）。**不含任何项目专用常量**，换项目只改 JSON。
- **接线**：`StationGateway` 暴露 `Id`/`Client`（引擎与网关共用同一条机台连接，
  不另开 TCP）；`MainWindowViewModel.InitPosting` 随 `InitMulti`/`RestartConnections`
  重建，事件经 `UiInvoke` 封送进卡片统计；`Enabled=false` 出厂静默。
- **API0033 补 6 字段**（`SCR_MIN`/`EMP_NO`/`SHIFT`/`MEMO`/`OTHER_INFO`/`PLANT`，
  对齐客户 docx 21 字段表，`PLANT` 必填）——此前缺 `PLANT` 会被 MES 整批拒收。
- **参数记忆扩容**：`MesParamStore` 增扩展字典，0033 专有 17 字段与共用 16 字段
  同落 `config\mes_params.json`（现场填一次长期有效）；`AllFields` 16 条基线不变。
- **固化站板级 DMC（程序①）**：`[CuringMes] BcNoSource=Batch|Board`（缺省 Batch
  =老口径；Board=该库位扫码绑定的产品码按 `BoardCodeSeparator` 拼接，无绑定回退
  批次并记日志）+ `PostCureTime`（是否报 API0027 固化时长，§9-⑫）+ 过账配置窗
  两控件；`CuringMesPoster` 新增 `boardCodesProvider` 委托（宿主接
  `SlotBindingSession.GetProducts`）。
- **顺手修的 UI 既有 bug**：程序① `App.xaml` 的 `Expander` 自定义模板里 `ToggleButton`
  没绑 `Header`，导致所有折叠面板（策略窗/点表窗/扫码窗/过账窗）**只有箭头、
  标题文字丢失**；补 `Content="{TemplateBinding Header}"`，DocShot 重拍全窗截图核对。
- **数据结构按 xls K 列真源重建（12 个工站）**：`docs/Audi cover module 组装线 12-10.xls`
  「工艺要求」sheet K 列逐行核对（二手整理稿有 3 处出入，一律以 xls 为准）；
  6 条网线 = 4 条装配线体（Owner=CimGateway：A-OP10、B-OP10/20/30、C-OP20、
  ASM-OP10/30/40）+ 2 套固化架（Owner=CureStation：A 线 OP20/OP30、C 线
  OP30/OP40，只展示不执行）；引擎按 `PostingOwner` 过滤，K 列空的工站不建任务。
- **新增「过账映射」窗（程序②，设置 ▾，管理员+）**：线体（6 条）→ 工站 → 上报项
  三层联动；现场可直接改**PLC 地址/字符串长度/换算系数/小数位/PRA_CODE/字段/
  固定值**与触发字，保存即重载引擎（不重启、不重连）。固化架两条线灰色只读。
  入口 `MesPostingWindow` + `MesPostingViewModel`；`IDialogService.ShowMesPosting`。
- **主窗 6 卡（`PanelCount=6`，3 列×2 行）**：`[StationNames]` 预置 6 条线体名
  （7/8 备用、不占版面）；`StationUse=1,1,1,1,0,0,0,0`；固化架槽位保留给程序①。
  固化架标题 `SlotLocationCode.RackTitle`："A线固化架"/"C线固化架"（主窗分组/
  IO 测试下拉/追溯报表三处同源）。
- **配置样例**：根目录新增 `config.sample.mes_posting.json`（程序首次启动也会
  自动生成同名运行文件）；`config.sample.ini` 补三键说明 + `[MES]` 节指向本文件。
- **文档**：`docs/整线过账_配置手册_20261210.md`（现场改配置，通用）、
  `docs/整线过账_初版交付说明_20261210.md`（实测步骤 + 客户 12 项确认清单）。
- **验证**：主方案 0 警告 0 错误；`dotnet test` **670/670 全绿**。
- **已知边界**：程序②扫码（DMC 走 PLC 字符串区，未接读码器直出）、检测设备
  文件/DB 源、`StationIndex` 固定 0~7 物理槽（线体/工站数不设上限）——详见交付说明 §5。

## V0.0.113（2026-12-04，kaleidoscope 子模块升级 V1.6.1 + Kaleidoscope.UI 按平台重构适配）

- **背景**：子模块 kaleidoscope 指针由 9b80463 升到 359a43b（子模块 CHANGELOG
  当前版本 V1.6.1；期间含 V2.2~V2.6.4 主库演进与 UI 库版本线切换），
  其中 V1.6.0 把跨平台 UI 库按平台拆目录：WPF 工程由
  `Kaleidoscope.UI\Kaleidoscope.UI.csproj` 迁到
  `Kaleidoscope.UI\WPF\Kaleidoscope.UI.csproj`（WinForms 兄弟工程同迁
  `Kaleidoscope.UI\WinForms\`）。程序集名/命名空间/类型名/目标框架裁剪属性
  全部不变，宿主 API 与 XAML pack URI 零影响，只改引用方 csproj 路径。
- **引用路径落点一次改净**：
  - 3 个 csproj 的 `Kaleidoscope.UI` HintPath →
    `Kaleidoscope.UI\WPF\bin\$(Configuration)\net8.0-windows\Kaleidoscope.UI.dll`
    （`CureStation`/`CimGateway`/`DocShot`）；
  - `tools/build.ps1` 第 3 步 UI 工程路径与产物回显同改（发布唯一入口不再断链）；
  - `KaleidoscopeUiContractTests` 读取库字典目录 → `Kaleidoscope.UI\WPF\Themes`。
- **键契约同步（库 V1.6.x 新增能力）**：两程序 Light/Dark 四份主题字典补齐
  库 ShellStyles 新引用的 8 个语义键——主题切换按钮七件（`Brush.Shell.ThemeTrack`/
  `ThemeTrackBorder`/`ThemeTrackOn`/`ThemeKnob`/`ThemeKnobOn`/`ThemeMoonFg`/
  `ThemeSunFg`，值与库缺省键板同源）+ `Fn.ShellCardRadius`（18）；契约测试
  `expectedShell` 清单由 49 键扩到 62 键（新增 `KxChip`/`KxChipText`/
  `KxThemeSwitch`/`KxShiftTab`/`KxLangButton`/`KxCard`/`KxIconBox`/`KxTopBar`/
  `KxInfoBox`/`KxStatusDot`/`KxRingBg`/`KxRingValue`/`KxSlimScrollBar`）。
- **契约测试正则精度修正**：`DynRefsOf` 先剔除 XML 注释再抓 `DynamicResource`
  ——库把用法示例写在注释里（`Style="{DynamicResource KxChip}"`），原实现会把
  库自身样式键误判成"宿主键板缺键"。
- **验证**：`tools/build.ps1` Debug / Release 双配置各跑全链，主方案 0 警告
  0 错误、`dotnet test` **652/652 全绿**；Release 无开发授权兜底断言通过。

## V0.0.112（2026-11-19，kaleidoscope.UI V2.1.0 融合配套：两程序四主题补 Shell 族契约段 + 契约测试收编 ShellStyles + 子模块指针 V2.1.0 + 文档截图重拍）

- **背景**：子模块 kaleidoscope.UI 升 **V2.1.0**（弹窗基类融合：`ChromeDialogWindow`
  吸收 HJVision `SunnyDialog`/`ChromeDialog` 全部能力；`TitleBar`/`ShellStyles`/
  `FormField` 等控件自 HJVision-WPF 迁入去 Sunny 化；net472 多目标；新增
  `Kaleidoscope.UI.WinForms` V1.0.0 双栈骨架）。宿主侧本版本只做键契约配套，
  业务行为零改动。
- **两程序四主题补「Shell 族契约段」**：`CureStation`/`CimGateway` 的
  Light/Dark 四份主题字典各追加 Kx 族控件样式（库 `ShellStyles.xaml`：
  KxPrimaryButton 六档/勾选/输入件/表格件/菜单件/FormField 等）引用的语义键
  （`Brush.Shell.*` 全家 + `Fx.ShellPrimaryGlow`/`Fx.ShellMenuShadow` 影效 +
  `Fn.ShellRadius`/`Fn.ShellTitleFontWeight` 四件非刷键）。宿主当前不消费
  Kx 控件，本段为键契约测试兜底——值与库缺省键板同源自洽；键名勿改（库
  DynamicResource 引用点与本段同步）。
- **契约测试收编 ShellStyles**：`KaleidoscopeUiContractTests` 库样式清单在
  ChromeStyles/FreshStyles 基础上加入 `ShellStyles.xaml`——新增 `expectedShell`
  49 键清单锁死 + 键数全等断言同款；库引用键排除注释补 `Fx.ShellMenuShadow`
  影效键与 `Fn.ShellRadius` 等宿主供值键说明。
- **子模块指针 → V2.1.0（9b80463）**。
- **文档截图重拍**：DocShot 16 张（cs-* 10 张 + gw-* 6 张）随 V2.1.0 弹窗
  视觉微调重拍对齐。
- **验证**：`dotnet test` **652/652 全绿**（含新收编的 ShellStyles 键集用例）。

## V0.0.111（2026-11-18，发布口径修复：宿主 6 工程按配置引用子模块——Release 构建彻底剔除开发授权兜底 + tools/build.ps1 一键发版）

- **问题（V0.0.110 发布包二进制实测）**：宿主所有工程对子模块的 HintPath 都
  硬编码 `bin\Debug\Kaleidoscope.dll`，因此 `dotnet build -c Release` 也把
  **Debug 版子模块 DLL** 拷进 `bin\Release\net8.0-windows\`——发布包内该 DLL
  按 UTF-16LE 扫描实测 `KX_DEV_LICENSE=2`，即 `LicenseGate` 的「开发自动授权」
  兜底（整段在 `#if DEBUG` 内）随 Release 包出厂。"Debug exe 禁止外发"这条
  红线因此被绕过：Release exe 本身没问题，但它携带的通讯/授权 DLL 是 Debug 产物。
- **根因**：子模块 csproj 本身早已支持 Release 配置（`Release|AnyCPU` 只定义
  `TRACE`，`#if DEBUG` 段整段剔除，实测 Release DLL 该指纹=0），真正的锁死点
  只是宿主 HintPath 写死了配置，无需改子模块源码（跨仓库改动为零）。
- **修复（6 个 csproj 全落点）**：`CureLine.Core`/`CureStation`/`CimGateway`/
  `CureLine.Tests`/`tools/DocShot`/`tools/LicenseIssuer` 的 Kaleidoscope 引用
  一律改为 `bin\$(Configuration)\Kaleidoscope.dll`；`Kaleidoscope.UI` 同款
  `bin\$(Configuration)\net8.0-windows\Kaleidoscope.UI.dll`。效果：Debug 构建
  仍引 Debug 子模块（开发便利、兜底可用），Release 构建引 Release 子模块
  （兜底被编译器剔除）。
- **测试配套**：`LicenseTests` 里设置 `LicenseGate.EnvKeyDebugLicenseOff`
  的两处包进 `#if DEBUG`——该常量本身在子模块 `#if DEBUG` 段内，Release 下
  不存在；Release 子模块也无兜底可关，语义天然等价。
- **新增 `tools/build.ps1`（发布唯一入口）**：固定七步——探测 VS MSBuild →
  按配置构建子模块主库 → Kaleidoscope.UI → 主方案 `CureLine.slnx` → 全量测试
  → **发布红线断言**（UTF-16LE 扫 `KX_DEV_LICENSE`，Release 必须 0，Debug
  >0 属预期）→（`-Pack`）按白名单组装 `out/CureLine_V<版本>_<日期>/` 并二次
  断言包内 DLL + 保密自检（拒绝 hsl.dat/私钥/授权状态/运行态 config.ini）。
  打包强制 `-Configuration Release`；版本号缺省从本 CHANGELOG 最新标题解析。
  用法：`tools\build.ps1`（Debug 自测）/ `tools\build.ps1 -Configuration Release -Pack`
  （正式发版）。
- **实测**：
  - 修复前基线：`src\*\bin\Release\net8.0-windows\Kaleidoscope.dll` = **2**；
    V0.0.110 发布包两程序内该 DLL 同为 **2**。
  - 修复后：子模块 `bin\Release` DLL、`CureStation`/`CimGateway` 的
    `bin\Release\net8.0-windows\Kaleidoscope.dll` 全部 **0**；
    Debug 产物仍为 2（预期，开发兜底）。
  - `dotnet test` **Debug 652/652、Release 652/652** 双双全绿；
    `dotnet build` 两配置均 0 警告 0 错误（子模块 MSBuild 的 MSB3270/CS0168
    为子模块既有警告，不属主解决方案）。
- **代价与纪律（写入 AGENTS.md）**：Release 构建从此依赖子模块 `bin\Release`
  存在且新鲜（过期会比源码旧）。**发布一律走 `tools/build.ps1 -Configuration
  Release -Pack`，禁止手工拼包**；漏编子模块时 HintPath 直接找不到文件而编译
  失败——失败可见，不会静默沿用旧 Debug 产物。

## V0.0.110（2026-11-18，卡顿三查：整窗投影双层拆分 20 处 + 登录打字三组实测 + 全维度量化无异常 + 渲染模式应急开关 CURELINE_SOFT_RENDER）

- **背景（用户反馈 V0.0.109 后"还是卡"，并点名两个症状：登录弹窗输入密码明显
  卡顿、工艺策略页按住左键拖动框选库位块明显不跟手）**：本轮不再猜，改用 Win32
  `SendMessageTimeout(WM_NULL)` 量化 UI 线程响应（"卡"最直接的数值），配合
  CPU/内存/句柄/线程采样、真实 `SendInput` 打字与逐像素视觉回归，把开发机
  可测场景全跑一遍。
- **实测结论一：开发机 Debug 版（含 V0.0.108/109 修复）空闲态不存在可测卡顿**——
  ① 冷启动：主窗 1.2s 出现，1.5s 时 30 卡+统计条+顶栏已完整渲染（截图验证）；
  ② 空闲 40s：UI 响应 min=1/avg=1.9/max=10ms，CPU 0.1%，内存 186MB 稳定；
  ③ 演示模式 60s：avg=1.2ms/max=12ms，CPU 0.2%；
  ④ 最大化/还原×4+连续 resize 抖动 30 步：avg 0.6~1.2ms/max=2ms；
  ⑤ 8 分钟长跑：1ms、CPU 0.15%、句柄 1222~1237 波动（非线性泄漏）、内存 192→200MB；
  ⑥ CimGateway 8 机台 45s：1.2ms、0.2%、句柄零增长；
  ⑦ **真软件渲染（RenderMode.SoftwareOnly，等价 Tier 0 远程/无 GPU 环境）：
  1.1ms、CPU 0.23%**——静态界面在纯 CPU 投影路径上同样不构成瓶颈。
- **实测结论二：登录窗打字卡与投影无关（三组同口径，30 字符/50ms 间隔，
  `SendInput` 真键盘 + 线程级 CPU 采样）**：A 组整窗 `DropShadowEffect`
  =7.8ms/字符、B 组双层拆分=10.4、C 组完全无投影=10.9——**无投影与双层持平，
  整窗投影反而更低（A 组 idle 基线本身 3.6%，属测量噪音）**。可见打字开销来自
  WPF 输入/布局/文本管线本身，拆投影既不改善也不恶化；现场主观仍卡时优先查
  输入传输路径（远程桌面/向日葵视频编码）与输入法，而非界面渲染。
- **① 拖框选真因锁定 + 机制性修复：20 处整窗投影改双层拆分**——代码路径实测：
  `CuringPolicyWindow.OnCanvasMouseMove` 只改 `_boxNow` + `RubberBand` 四个属性
  （`UpdateRubberBand` 纯算术），UI 线程零重活；真正的浪费是**投影挂在整窗内容
  Border 上**——橡皮筋每变一次尺寸，整窗 1280×760 内容都在 Effect 子树内，WPF
  必须重建中间表面并重算高斯模糊（RTB 软件光栅化实测：策略窗 29.66ms/次、
  主窗 55.41ms、登录窗 6.17ms；同一内容无 Effect 仅 2.4~3.7ms；Blur 半径从
  24 降到 8 几乎无改善=51.55ms，证明代价在"整窗中间表面 + Effect 管线"而非
  模糊半径）。修复采用与 V0.0.108 主窗卡片投影相同的双层结构：**垫层只画
  背景/描边/投影 + `CacheMode="BitmapCache"` + `IsHitTestVisible="False"`，
  内容层零 Effect、同色同尺寸覆盖其上**——内容变化只重绘内容层，垫层直接复用
  缓存位图，高斯模糊不再参与交互帧。
  落地 20 处：CimGateway 7 窗（ChangePassword/GatewayConfig/Image/
  LicenseActivation/Login/MesAlarm/MesLog）+ CureStation 12 窗（AccountManager/
  CuringPolicy/IoTest/LicenseActivation/Login/Log/PointTable/ScanNotice/
  SlotReload/TraceReport/WorkOrder/GrillAlarmReset）+ CuringPolicy 窗内点选浮层
  `QuickEdit`（`x:Name` 移到外层 `Grid` 承载定位/显隐，code-behind 的
  `Margin/ActualWidth/Visibility` 用法零改动，浮层投影同样从整块模糊变缓存）。
  **能力边界（诚实登记）**：本机 GPU 路径（Tier 2）下三种结构用
  `CompositionTarget.Rendering`（UI 线程渲染节拍）与 `DwmFlush`（阻塞到 DWM
  合成完成）两种口径测出的帧成本中位数**全是 16.66ms（60fps 满帧）**，未能
  复现用户报告的"明显不跟手"——说明本机 Effect 光栅化成本已低于一个 vblank，
  双层拆分在此环境下是"消除确定浪费"而非"可测提速"；对软件渲染 / 低端 GPU /
  远程会话等 Effect 成本上到数十毫秒的环境，收益才是数量级的。现场若仍卡，
  用下面的软渲染开关做 A/B 对照即可定位是否 GPU 路径。
- **② 视觉回归：窗口内部像素零差异**——DocShot 重拍 26 张，Pillow 逐像素 diff：
  `cs-login` 差异 0.73%、`cs-workorder-admin` 0.35%、`cs-alarm-confirm` 0.05%、
  `cs-policy` 0.01%，**全部落在窗口外圈 20px 投影带，窗口内部（interior）
  零差异**；`cs-mespost`/`cs-scanner`/`gw-config`/`gw-debug`/`gw-log`/`gw-login`
  完全 IDENTICAL。登录窗左上角放大 5 倍并排目检不可辨（外圈仅抗锯齿级微差）。
  内容层保留 Background/BorderBrush/BorderThickness（与垫层同色重画），命中
  测试、圆角与视觉均与拆分前一致——界面质感（投影）零下降。
- **③ 渲染模式应急开关（新增排障口，缺省不干预）**：环境变量
  `CURELINE_SOFT_RENDER=1` → `App.OnStartup` 最前设
  `RenderOptions.ProcessRenderMode=SoftwareOnly`（必须在任何 Window 创建前，进程级
  一次性）。用途：现场显卡驱动异常（花屏/黑块/闪烁/投影发糊）或怀疑 GPU 问题时，
  一键切纯 CPU 渲染做对照，不改配置、不影响正常机器。为什么用环境变量而非 ini：
  渲染模式在建窗之前就要定，ini 读取顺序不保证；环境变量由启动脚本/快捷方式携带
  最直接。**注：`DisableHWAcceleration` 注册表法对 .NET 8 WPF 无效（实测 Tier 仍报
  2），必须走这条代码路径。**
- **④ 启动日志补 RenderMode**：Tier 行追加实际渲染模式（`RenderMode=Default/
  SoftwareOnly`）——.NET 4 起 `RenderCapability.Tier` 只区分"有/无硬件加速"，
  软渲染开关打开时仍可能报 2，以这行为准（现场排障先看这行）。
- **⑤ 排查副产物（未改代码，登记备查）**：① 开发机 `config/config.ini` 存在
  `[setting]`/`[MES]` 整份重复两遍（kernel32 只读第一份，属手工遗留脏数据，
  代码侧 `IniFile` 全走 `WritePrivateProfileString` 不会产生）；② `out/` 旧存量包
  只有 `CureLine_V0.0.105_20261112`（**不含 V0.0.108/109/110 修复**）——现场若用
  该包测"还是卡"属版本未更新，本轮已重出 `CureLine_V0.0.110_20261118`（Release，
  两程序各 32 文件/约 19.7MB，已剔除 pdb 与全部机密/运行态文件）；③ 开发机常驻
  GameViewer 远程控制 + 向日葵虚拟显示器驱动，远程观看时 WPF 高细节界面在视频
  编码下主观偏卡，与本机渲染无关；④ **部署包内的子模块 `Kaleidoscope.dll` 仍是
  Debug 构建**（`Reference` 策略指向其 `bin\Debug`，AGENTS.md 已验证锁定），因此
  包内仍含 `KX_DEV_LICENSE` 开发自动授权兜底——现场真机须走正常授权激活；若要
  彻底剔除需给子模块加 Release 多目标（跨仓库改动，待用户拍板）。

## V0.0.109（2026-11-18，卡顿根治二期 + UI 控件沉库 kaleidoscope.UI V2.0.0 首建——锁内 IO 出锁/WMI 预热接线/Slots 累积修复/投影位图缓存，显示效果零变化）

- **背景（用户反馈"V0.0.108 后打开还是卡顿，UI 显示效果不要改变"）**：二期排查
  锁定剩余根因=**状态机大锁内做真实 IO**——`SlotCuringMachine._sync` 是全机大锁，
  UI 500ms 拍要抢 31 次（GetStatus×30+GetAlarmSlots×1），而 Pump 补写浪潮（开窗/
  Attach 清账/断连恢复后几十盏灯 × RMW×300ms 超时）与 PersistState 落盘、`_log`
  落盘全在锁内逐盏打网络/写盘——UI 抢不到锁整段冻结，与"打开后卡一阵"完全吻合。
  另据 DocShot 启动日志新增的"渲染层级 Tier"行可现场定位软渲染环境（远程桌面/
  无 GPU 下投影模糊走 CPU）。**全部修复显示效果零变化**；UI 下沉调研同步完成并
  拍板直接开建子模块 `Kaleidoscope.UI`（跨仓库改动，用户批准）。
- **① 状态机锁瘦身·延迟 IO（deferLampWrites 高档，核心修复）**：构造加第 11 可选参
  `deferLampWrites`（缺省 false=同步直写老行为，既有 15 处测试构造零改动；生产
  MainViewModel 传 true）。true 时灯写 apply 换 `QueueLampWrite`——锁内只入队
  （pending 字典 latest-wins 覆盖同 key 异值防乱序）并立即返回 true 让库
  DedupEffectSink 记账，真写延迟到方法尾锁外 `DrainLampWrites()`（Interlocked 防重入）；
  写失败/异常 → `Invalidate(key)` 清账 → 下一拍 Pump 的 EnsureLamp 账本不匹配重新入队
  补写——与库"失败不记账下轮补写"完全同构，**库零改动**。挂点=Pump/OnPointChanged/
  Attach/AlignFromSnapshot/ManualResetGrillAlarm/TerminateCuring/ApplyPolicyHotChange/
  ApplyAlarmSwitch 各公开方法 lock 块结束后 `FlushDeferredIo()`。补写浪潮时长不变，
  只是 UI 抢锁不再被挡（类头"锁瘦身·延迟 IO"节 + 新增 5 例 defer 语义用例）。
- **② 持久化出锁**：`PersistState()` 拆两半——锁内 `RequestPersist()` 只置标志
  （int+Interlocked，bool 过不了泛型约束），方法尾锁外 `FlushPersist()` 短锁重建
  全量快照后写盘；latest-wins 幂等（flush 期间又有变化下一轮再写，最终状态一致），
  断电续算语义不变，写盘次数从"每变化点一次"收敛为"每入口尾一次"。
- **③ 状态机 log 回调后台投递**：MainViewModel 注入改 `Task.Run(() => LocalLogService.Write(m))`
  ——锁内只做 Task 投递（微秒级），落盘线程池执行（低频边沿日志无感）。
- **④ 启动期 WMI 预热接线（两程序同构同改）**：`LicenseHost.Setup()` 提前到启动
  重活之前 + `Task.Run(Warmup)`（演示态 IsSimulated 跳过——Refresh 短路不走指纹），
  DB/账号/配置装载与 WMI 指纹采集并行跑，`Refresh()` 前 `warmup.Wait(2000)` 收口
  ——冷启动 WMI 三查（几百 ms~秒级）被启动重活掩盖，此前 Refresh 首调同步阻塞
  UI 线程（`LicenseHost.Warmup()` 钩子库早已有但全项目零调用）。
- **⑤ BuildSlots 累积 bug 修复**：`Slots` 只 Add 不 Clear——点表窗保存后再次
  BuildSlots 时集合翻倍（60/90…），RefreshSlots 每拍循环量与 GetStatus 次数跟着
  翻倍（主窗绑 RackGroups 显示不翻倍故此前未察觉）。开头补 `Slots.Clear()`。
- **⑥ 卡垫层投影位图缓存**：卡模板垫层 Border 加 `CacheMode="BitmapCache"`——
  投影渲染结果缓存为位图，稳态（500ms 拍只动无 Effect 的内容层）零重算，Kind
  切换/悬停描边才失效重算一次；缓存的就是原渲染位图，**逐像素零变化**，软渲染
  环境（Tier 0）收益最大。启动日志补一行"渲染层级 Tier=x"排障口（两程序）。
- **⑦ UI 控件沉库 kaleidoscope.UI V2.0.0（子模块跨仓库首建，用户批准）**：
  新工程 `extern/kaleidoscope/Kaleidoscope.UI/`（SDK 风格 net8.0-windows + UseWPF
  独立版本线）——**ChromeDialogWindow 圆角弹窗基类**（26 窗手抄骨架的提炼：
  WindowChrome+透明分层+圆角 Border+投影+品牌标题条+✕，子类 XAML 根内容自动进
  骨架内容槽）+ **ChromeStyles.xaml**（Win 五键+Fx.WinShadow keyed 样式，供手抄窗）
  + **FreshStyles.xaml**（按钮/输入族 10 键 keyed，隐式样式绝不下沉）+ **缺省键板
  DefaultLight|Dark 36 语义键**（值取 CureStation 两主题一字未动）+ 通用转换器两件。
  **宿主接入**：两程序 App.xaml 合并库字典+本地已下沉键删除（CureStation 866→462 /
  CimGateway 766→344 行；FreshPwdInput Padding 3 vs 10 是程序私有像素契约——
  CureStation 本地覆盖键保留，隐式族 ComboBoxItem 等按"全局劫持"结论保留宿主）；
  **灰度迁移 3 窗**（MesPostConfigWindow/ScannerConfigWindow/MesDebugWindow 可缩放
  变体），其余 23 窗第二波（MesAlarmWindow 定制两行标题条非基类目标形态，保留
  手抄外壳走库样式键）；**键契约测试** `KaleidoscopeUiContractTests` 3 例（库引用
  语义键 ⊆ 两程序键板——首跑即逮到程序②键板缺 Fresh.Success 四键并补齐；缺省
  键板 Light/Dark 全等；库样式键清单锁）。CimGateway 键板补 Success 四键。
  **DocShot harness 适配**：csproj 加库引用（ProjectReference 不传编译期引用）+
  两处资源装填手动合并库字典（摘段生成时 MergedDictionaries 节整段移除）+ Dark
  帧槽识别改精确认宿主键板（库字典 Source 也含 /Themes/，宽匹配会把库样式槽当
  键板换掉重演半坏视觉）。首轮目检抓到基类 ✕ 停靠缺省 Left 跑到标题条左端
  （已修 SetDock Right 归位右上）。调研结论沉淀在 Kaleidoscope.UI/README.md
  （候选清单/技术障碍/三波路线图/net472 多目标评估）。
- **测试**：635 基线 → **652/652 全绿**（+5 defer 灯写语义、+3 键契约；近版本
  增量随实测收敛）。GUI 冒烟：程序①真机/演示两模式 + 程序②各起 10s 存活正常，
  渲染层级 Tier=2 落日志；DocShot 全镜头重拍 ALL PASS + check_config/check_docs
  ALL PASS，灰度窗与手抄窗逐张目检无回归。
- **子模块升级记录**：kaleidoscope V1.10.0 →（V2.0.0 UI 工程新增，主库 net472
  零改动，smoke 173 基线不受影响）。

## V0.0.108（2026-11-17，性能修复：主界面卡顿与高内存——卡投影双层拆分/堵总线报错泄漏/工单带 IO 下放/Mock 快照零分配）

- **背景（用户反馈"启动后很卡、内存占用率高"）**：排查两程序全部刷新链路
  （500ms 拍/总线轮询/日志缓存/事件退订/总线热重建），事件生命周期与集合
  封顶均规范，**无经典内存泄漏**；卡顿与高内存归因四项，逐项修复。
  首轮曾"删投影换描边"，用户拍板"高级感必须保留"后改双层拆分方案（见①）。
- **① 卡投影"垫层/内容"双层拆分（主因修复，高级感像素级保留）**：原卡模板把
  `DropShadowEffect`（Fx.CardShadow，Alarm 卡 Fx.CardShadowAlarm）挂在**整张卡**
  上——WPF Effect 是 CPU 软件高斯模糊，Effect 元素内容一变就整卡重算模糊：
  30 张卡 × 500ms 拍（计时中数字每秒变 2 次）= 每秒 60+ 次全卡模糊，启动即卡、
  内存被模糊纹理顶高，报警卡 + 永久循环脉冲动画下逐帧重算雪崩。
  **修复=把"会动的"和"静态的"拆开**：卡模板改为双层 Grid——垫层 Border 只承载
  底色/描边/Effect（静态，WPF 渲染缓存复用，模糊只在 Kind 状态切换时重算一次）；
  兄弟内容层 Grid 装全部动态内容（文本/胶囊/进度条/动画，零 Effect），文本怎么跳
  都只重绘内容层、不碰模糊。视觉与改前**像素级一致**（同一模糊同参数）；悬停
  描边提亮改挂根容器 `x:Name=SlotCardRoot` 的 `IsMouseOver`（ElementName 联动
  垫层，内容层盖住垫层故鼠标事件先到内容层）。曾评估"删投影换描边"（已否决——
  用户拍板高级感必须保留）、"预烘焙 PNG 九宫格贴图"（已否决——烘焙后柔边颗粒
  感与原高斯不像素级等价）。
- **② 堵 `ModbusPointTableBus._lastErrors` 无限增长（真泄漏）**：`RaiseError`
  的去重窗口只 `Add` 不删——设备反复断连重连时错误文本（含 IP/端口/异常描述）
  无限累计。改为固定容量窗口（`MaxErrorDedupWindow=10`，超限挤最旧），去重
  语义不变。
- **③ 工单带磁盘 IO 下放后台（UI 线程禁 IO 纪律）**：`RefreshWorkOrder`
  原随 500ms 拍在 UI 线程每拍 `File.Exists + GetLastWriteTimeUtc`（每秒 2 次
  磁盘 IO）。改为 2 秒节流 + 戳检查/读盘全在后台线程（`LoadWorkOrderBandAsync`），
  结果 `UiInvoke` 回 UI 应用、戳没变零属性通知；工单窗保存走
  `LoadWorkOrderBandAsync` 绕过节流（保存即见不变）。
- **④ Mock 演示总线快照重建零字符串分配**：`MockPointTableBus._manualLamps`
  键由 `string`（`key.ToString()`）改 `IoPointKey`（record struct 值语义）——
  原每拍 `RebuildSnapshot` 对几百个点逐个 `ToString()`，4 拍/秒的 Gen0 GC
  压力白喂；演示模式（Simulate=1）长时间挂机的内存锯齿显著收窄。
- **验证**：`dotnet build` 0 警告 0 错误；`dotnet test` 644/644 全绿；
  GUI 冒烟（CureStation.exe 冷启动）进程存活、config 自愈落盘正常、
  主窗 30 卡渲染目检正常——**柔光圈投影完整回归**（与改前像素级一致），
  悬停描边提亮反馈正常，统计条/库位编码/计划时长完好。

## V0.0.107（2026-11-16，README 文档同步——架构图补状态机与 kaleidoscope 三身份，代码零改动）

- **README 架构图/要点过期修正（用户目检发现"架构图还是旧的，上面没有状态机"）**：
  V0.0.106 状态机三期已把供给侧原语收口 kaleidoscope 库（`Kaleidoscope.Flowing`），
  README 未跟进。本次同步四处：① 架构 mermaid 图——固化工艺节点标出
  **仓位状态机 `SlotCuringMachine`**，kaleidoscope 节点由"通讯子模块 + HSL"
  扩为**三身份**（Modbus/HSL 通讯 + Flowing 状态机原语 + Security 授权），
  补 Curing→kaleidoscope 依赖箭头；② 架构要点补"仓位状态机"一条（流程 +
  换库纪律）；③ 目录树 kaleidoscope 描述同步三身份；④ 数字取实测——
  测试徽章 543→**644**、目录树 552→**644**（`dotnet test` 实跑 644/644 全绿，
  24s）。
- 代码零改动；图片资产盘点（img_inventory）RESULT: OK，无死引用。
- **"两个程序"章节精简 + 图片重排（用户反馈：文字太多要言简意赅、程序①没图）**：
  删独立"界面速览"章节，图片全部下放进程序卡片——程序① = 主窗双帧打头 +
  9 条一句话要点 + 10 张功能图墙（策略/点表/IO 测试/过账/扫码枪/追溯报表/
  工单/用户管理/登录/日志），程序② = 主窗 + 3 条要点 + 4 张功能图墙
  （配置/调试/日志/登录）；版本号括注整段删净（版本演进归 CHANGELOG），
  文字约 130 行压至约 45 行，README 引图 9→17 张，图片盘点与卫生核验双 OK。

## V0.0.106（2026-11-15，状态机三期：Kaleidoscope.Flowing 供给侧原语回接——政策源/灯写执行器换库 + 灯写账本清口补缺 + 子模块升级 V1.10.0）

- **背景**：本项目三条一线沉淀（IoBus V0.0.64 轮询契约 / EnsureLamp 期望值簿 /
  7 个 Func provider 增殖）在状态机二期已提炼沉库（`Kaleidoscope.Flowing` 四原语，
  库 V1.10.0）；本期把库原语接回宿主，消手写实现、补已知缺口。子模块
  `extern/kaleidoscope` 由 V1.8.9（dce5eaf）升级 V1.10.0（6475bba），MSBuild
  重编 `bin\Debug\Kaleidoscope.dll`（升级零漂移：升级后先行 641 例全绿验证再动宿主）。
- **政策源 PolicySource&lt;T&gt;（SlotCuringMachine）**：复位模式/光栅极性/
  报警总开关/固化策略四个"每拍现取勿缓存"的 provider 收口成库类型——纪律由
  类型承载（Current 每次现调 provider 绝不缓存；provider 缺位回原缺省口径
  Auto/BlockedOff/恒开启/null；异常照旧透传）。**构造签名零改动**（参数仍按
  原 Func 形态注入，内部包装）。带参查询（loadPending/resumeBaseline，
  Func&lt;r,l,…&gt;）与函数桩（clock/durationText，缺省=活时钟/缺省格式化）
  形态不对口，留宿主勿硬套（类头注记①）。
- **灯写执行器 DedupEffectSink&lt;IoPointKey,bool&gt;（SlotCuringMachine）**：
  手写账本 `_writtenLamps` 换库（同值跳过稳态零网络写/失败不记账下轮 Pump
  补写，三态语义零改动）；apply 走 `WriteLampThroughBus`（异常记"写灯异常"
  边沿日志返 false——保住原排障口径）；库失败日志口传 Debug 流，正式日志
  保持静默（断连期逐拍刷屏违反铁律 4）。锁序红线：`_sync` → 库内部锁单向
  嵌套绝不反向。
- **【新行为，缺口补上】灯写账本清口 InvalidateLampBook**：换总线
  （`Attach`）与断连恢复/重启对齐（`AlignFromSnapshot`）时清账——耦合器
  断电重启后灯实际全灭而账本仍记"已写"，原实现无清账口，会挂"账上亮着
  实际灭着"的陈旧窗口；清账后下轮 Pump 对已记账灯全量补写一轮（几十盏
  量级），稳态去重随后恢复零网络写。新测试 3 例锁死（Attach/对齐清账强制
  重写+写落新总线），反向验证：删 Attach 清账行→测试抓红→恢复复绿。
- **IoBus 契约对位（骨架不换）**：轮询契约"先整拍换快照再发边沿"（V0.0.64
  血泪）即库 `PollingSignalSource` 的提炼来源——总线骨架（Task 停机
  Wait(2000)/停机静默阀/5s 重连节流/错误 10s 去重/块状分帧/写点 RMW）是
  现场实证防线且强于库基类停机口（Join 500ms 限时），Mock 是多入口重建
  模型，均不换骨架；IoBus 类头加对位注记，**纪律：今后新信号源一律继承
  库基类，勿再手写轮询契约**。
- **测试**：641 → 644（+3 清账用例），全绿；构建 0 警告 0 错误；模拟态
  exe 冒烟过（进程存活 + pointtable.json 落盘）。

## V0.0.105（2026-11-11，追溯报表日期框"点文字区无反应"再修——打开时机从 MouseDown 改 MouseUp）

- **用户实测反馈**：V0.0.101~103 之后，起始/结束日期框点"选择日期"文字区
  仍然没反应，只有点右端日历图标才能弹日历；希望整框点击效果统一
- **真根因（临时日志实证，非模板件名）**：DatePicker 的日历弹层是
  `StaysOpen=False`。在 `MouseDown` 里置 `IsDropDownOpen=true` 后，**本次点击
  的 MouseUp 会被弹层判定为"框外抬起"并立即关闭**——日志实测
  `Popup.Opened → 214ms 后 Popup.Closed`，肉眼看就是"点了没反应"。图标钮能
  弹出是因为它在 `Button.Click`（MouseUp 之后）才打开，本次点击已结束，日历
  留得住。V0.0.101 的"根转发 MouseDown"方向错了，V0.0.102 的 PART_Popup
  修复只解决了"弹层能不能弹"，没解决"弹完立刻被收"
- **修复**：① 打开时机改到**抬起**——`PreviewMouseLeftButtonDown` 只登记
  "本次点击落在哪个日期框"（要求命中在框内且日历未打开），
  `PreviewMouseLeftButtonUp` 复核同一框且鼠标仍在框内才
  `IsDropDownOpen=true`（按下后拖出框外松开=取消，不开）；② **整框统一手感**：
  日历图标钮 `IsHitTestVisible=False`（纯装饰，点击穿透到模板根），文字/空白/
  图标任意位置走同一条路径；`DatePicker` 设 `Cursor=Hand`，整框手型；③ 日历
  打开时再点框内=弹层按 StaysOpen=False 正常关闭（toggle 效果）
- **验证**：真实程序+真实鼠标实测——点"选择日期"文字弹日历、点图标弹/收
  一致、选日期回填 `yyyy-MM-dd`、点另一框先收原日历、重置清空；641/641 全绿
- （同批删临时 Temp 点击日志探针）

## V0.0.104（2026-11-11，主窗顶栏【追溯】按钮加图标）

- **用户反馈**：顶栏【追溯】没有 icon，与左边【登录】【工单】【日志】（各有
  Geo.* 图标）不齐整
- **做法**：App.xaml 图标几何库新增 `Geo.Trace`（时钟回溯箭头造型，语义"回查
  历史记录"）——galaxy 本地库无对应矢量样例（只有 base64 位图时钟，转不了
  XAML Path），按 `Geo.Scanner` 自绘先例处理，线性风格对齐现有 Geo.*（stroke
  线性、24×24 视窗、圆头线帽，Stroke 走按钮前景键随主题/悬停联动）；
  `MainWindow.xaml` 追溯按钮挂 `Tag="{StaticResource Geo.Trace}"`（GhostButton
  模板图标位自动显示，纯文字钮向后兼容口径不变）
- **验证**：`dotnet build` 0 警告 0 错误；641/641 全绿

## V0.0.103（2026-11-11，追溯报表日期框加宽——日期串不再截断）

- **用户目检反馈**：起始框选中日期后 `2026-12-31` 被裁成 `2026-12-`——日期整框
  150px 装不下完整日期串
- **根因**：框内日期段文本可用宽只有约 57px（150 − 壳边框 2 − 时刻下拉 62 −
  分隔线 1 − 日历图标 20 − 左内边距 8），而 `yyyy-MM-dd`（10 字符，12 号字）需
  62~67px；HJVision 同口径的 150px 是 WinForms CustomFormat 的量——WPF 版还要
  在框内装日历图标钮与时刻下拉，量纲更紧
- **修复**：起始/结束两框 150→170px（文本可用 77px，余量 10~15px）；配套窗
  `MinWidth` 1200→1240 与默认宽对齐——整行合计约 1170px，再窄行尾"重置"钮会被
  裁出可视区；注释同步（FieldShell 时间筛选块 + 筛选行布局约束）
- **验证**：DocShot 全量重拍 ALL PASS（`cs-trace-report.png` 目检：整行无溢出、
  无裁剪、无重叠）；641/641 全绿

## V0.0.102（2026-11-11，追溯报表日期框"点了没反应"真根因——DatePicker 模板件名）

- **用户实测反馈**：V0.0.101 之后日期框红框区域（含日历图标）点击仍没有任何
  反应；上一轮探针证明 `IsDropDownOpen` 已被设 true，但日历没弹
- **真根因（离屏探针反射实证）**：DatePicker 的模板件契约是**弹出层 Popup 必须命名
  `PART_Popup`**（OnApplyTemplate 找到它后把自己的 Calendar 塞进 `Child`）；`PART_Calendar`
  这个名字属于模板里显式摆放的 Calendar 件。V0.0.100~101 模板把空 Popup 命名成了
  `PART_Calendar` → DatePicker 找不到 `PART_Popup`，内部 `_popUp` 恒 null →
  `IsDropDownOpen=true` 无处弹出（图标钮 toggle 与根转发两条路都一样哑）
- **修复**：模板 Popup 改名 `PART_Popup`（内容仍留空——探针 v4 实证 DatePicker
  无条件覆盖 Popup 内容，摆底板/摆 Calendar 件都会被顶掉，弹层视觉=Calendar
  缺省样式，符合"弹层保持系统缺省"既有口径）；同批删掉 V0.0.101 残留的
  code-behind 调试探针（写 Temp 日志）
- **验证**：反射探针对比默认模板/自绘模板 `_popUp` 字段与 `IsOpen` 实测（探针
  已删）；641/641 全绿

## V0.0.101（2026-11-11，追溯报表日期整框"点哪儿都弹日历"）

- **用户实测反馈**：起始/结束日期框点主体无反应，只有右端 13px 日历图标能开
  日历——整框可点才符合直觉
- **根因**：原生 DatePicker 只认 `PART_Button` 图标钮的点击；V0.0.100 模板里
  `PART_TextBox` 藏了（Hidden 不参与命中测试）、覆盖格式化 TextBlock 无背景
  （穿透）、模板根 `PART_Root` Grid 也无背景（穿透）——点框主体的命中一路
  穿到外层 FieldShell 壳上，DatePicker 收不到任何鼠标事件
- **修复**：模板根铺 `Background=Transparent` 接住整框命中 + 挂
  `MouseLeftButtonDown` 转发 `IsDropDownOpen=true`（`OnDatePickerShellMouseDown`，
  View 层 code-behind）；覆盖 TextBlock 加 `IsHitTestVisible=False` 显式装饰层
  语义。点图标钮时 ButtonBase 自己吃掉 MouseDown（Handled=true 冒泡到不了根），
  与图标钮的开/关 toggle 天然不打架；纯点选无手输口径不变
- **验证**：DocShot 临时探针从模板根发 MouseDown 断言两 DatePicker
  `IsDropDownOpen=True`（探针已删）；641/641 全绿

## V0.0.100（2026-11-11，三笔提交回顾修 bug + 追溯报表筛选体验重做）

- **需求**（用户拍板两件事）：① 回顾检查最近三笔提交（V0.0.97~99）找 bug 并修复
  优化；② 追溯报表窗"起始/结束"改成**日期时间点选**（不再手敲文本框），"库位"
  改成**点表预置下拉**（不让用户手输）。
- **追溯报表筛选体验重做（最终口径）**：起始/结束=**日期+时刻整框**（原生
  `DatePicker` 裸模板定格式 `yyyy-MM-dd`，框内右侧时刻下拉 30 分钟步进 +
  **23:59 收尾**——缺省"结束=23:59"，选 23:30 会丢掉最后半小时记录；藏
  `PART_TextBox` + 覆盖格式化 TextBlock，纯点选无手输）；库位=**格子分组
  面板**——格子和主界面仓位排布**一一对应**（每架一组、组内 10×3 行优先
  先层后站），按当前点表实时生成（`BuildLocationGroups` → 新模型
  `TraceLocationGroup`，多架才显示组标题条；首项"全部"=不限），点格子即选
  中收面板。`ShowTraceReport` 接口参数改 `locationGroups`
  （生产实现/Fake/DocShot 桩三处同改）；`BuildLocationOptions` 旧链已删
- **追溯报表三处修 bug**：① **开窗恒空表**——`Present` 注释宣称"构造时已自带
  首查"但实际没人调，生产开窗统计卡恒 0；首查收口在 `Present`（VM 构造保持
  零副作用，测试可直驱）；② **汇总页签翻页无效**——汇总数据恒取前 500 行且
  页码按明细条数算，切页签后翻页"没反应"；改为按当前页签各自取数/计数
  （明细=件数、汇总=库位数），切页签即按当前筛选重查；③ **页码越界挂空表**——
  筛选收窄后原页超界时只改页码不重查，"第 3/1 页挂着空表格"；越界即按收敛后
  页码重查一次。另加"起始晚于结束"守门（状态栏提示，不硬查空表）
- **过账漏发出站（V0.0.98 引入）**：`CuringMesPoster.OnTrayLeft` 的出站判定没
  处理 `SlotPhase.Terminated`（报警终止后取件恒落到 `_` 不发）——进站已报
  （Arrive 口径）却永不报出站，MES 台账"有进无出"；补上与"计时中取件"同口径
  （`PostAbortOut` 控制），补 2 例测试
- **追溯行永挂"仍在架"（V0.0.98 引入）**：托盘到位后没开计时就离架
  （`WaitingGate` 相位）的托盘离开，追溯行此前不落任何结束原因——产品已随
  托盘走了，行却永远算"仍在架"变幽灵数据；补 `WaitingGate → 中途取出` 收口
  （备注"未开计时托盘离架"，本轮固化 0 分钟，续接件的累计前段时长保留）
- **汇总视图时间口径修正（对齐文档承诺）**：`slot_trace_summary` 视图增
  `last_bound_at` 列（`MAX(bound_at)`），报表"时间范围"筛汇总按**最近一次绑定**
  落在范围内判定——此前按 `first_bound_at` 筛，老库位晚些再绑产品时筛"今天"
  反而看不到，与明细口径对不上；`EnsureSchema` 改 DROP+CREATE 重建视图（派生
  数据零风险，老库重启即升级），补 1 例回归测试
- **放回取消不再误弹拦截窗（V0.0.99 引入）**：放回口径确认窗点【取消】此前
  归类为 `CureBasisConflict`——操作员主动放弃却弹"扫码被拦截：固化口径必须
  统一"窗还带错误指引；新增 `ScanOutcomeKind.ReloadCancelled`，宿主改 3 秒
  轻浮层确认（"已取消放入 X"）
- **DocShot 镜头补齐**：`cs-log.png`（程序①日志窗）镜头此前缺失、docs 里
  挂的是旧版 UI 遗留文件——恢复镜头（主窗 12s 演示后 `Present(BuildSystemSnapshot)`
  装配，与生产 `DialogService.ShowLog` 同链），全量重拍；追溯报表新筛选行
  同步入册（cs-trace-report）
- **测试**：新增报表库位分组点选/单架隐藏组标题/主窗分组换算与主窗网格同源
  3 例、报表时间筛选/守门 1 例、Terminated 出站 2 例、汇总最近绑定
  1 例，改写取消用例 1 例——全量 **641/641 全绿**

## V0.0.99（2026-11-10，放回再加工续接固化 + 扫码防呆 + 光栅默认常闭 + 报警确认才入库）

- **需求**（用户现场拍板，五件事）：① 追溯报表窗的关闭按钮移到窗口**右上角**
  （现场目检发现 ✕ 飘在标题栏中间）；② 中途取出产品再放回时的完整业务链——弹出
  报警提示补录扫码、记录"取出的 SN + 对应库位"、**禁止放回原库位**、放到新库位
  时弹窗确认固化时长口径、**禁止混装**、**禁止往在制库位加新产品**；③ 没有扫码
  绑定的库位，托盘在架时光栅被挡**不报警**；④ 去掉扫码等待超时（上料结束只认
  "二次扫库位码"），并加"上一个绑定流程未结束"防呆弹窗；⑤ **现场光栅实测是常闭**
  → 工艺策略中所有策略的光栅信号默认改为常闭（UI 与配置文件同步）。
- **光栅极性缺省翻转为常闭**（用户现场实测拍板）：`GrillSignalPolarity.BlockedOff`
  成为全项目缺省——`CuringPolicy.GrillPolarity` 属性缺省、状态机 provider 缺省
  （`null`=恒常闭）、演示 Mock 总线归一缺省、策略窗光栅条【常开｜常闭】分段按钮
  缺省选中**常闭**、`config/curingpolicy.json` 缺字段的旧策略按常闭读入。极性仍是
  **策略字段**（随策略保存/激活），需要常开时在策略窗切【常开】即可
- **续接固化（累计达标口径，用户拍板）**：中途取出的产品再加工完放回时，弹窗让
  操作员确认本盘固化时长口径——【接着之前固化继续】（之前已固化 8h + 计划 24h →
  本盘再固化 16h 即放行，累计正好达计划）/【完全重新开始】（前段作废）。库位口径
  由**第一个**产品定档，后来者口径不同直接拦截（**禁混装**）；库位本轮时长取各
  续接件前段时长的**最小值**（宁多勿少：库里每件产品的累计固化都 ≥ 计划时长）
- **状态机接续接基线**（`SlotCuringMachine` 新增 `resumeBaselineProvider`）：托盘
  到位那一刻现读该库位的续接基线 → 本盘时长 = 计划 − 基线（下限 1 分钟）；开计时
  日志带"续接：前段已固化 X，本次累计 Y"
- **追溯库落累计口径**：`slot_product_trace` 增 `prior_cured_minutes` 列（老库自动
  `ALTER TABLE` 补列，幂等），盖章时"实际固化(分)"= 本轮 + 前段 = **累计**；新增
  **待放回台账**（`SlotProductTraceStore.TryGetTakeOut`/内存索引 + 启动时后台装载）——
  放回判定与续接基准都从这里取（UI 线程零 DB IO）
- **放回三道闸**（`SlotBindingSession`）：① **禁放回原库位**（放回原库位会让同库位
  产品的固化起点/时长对不上）；② **禁往在制库位加新产品**（托盘在架且已进入固化
  流程的库位，新 `SlotCuringMachine.IsSlotOccupied` 判定）；③ **禁混装**（口径与
  库位已定档的不一致即拦截）
- **扫码防呆 + 去超时**：删除 `[Scanner] SessionTimeoutSeconds`（配置键/配置窗/
  样例 ini/文档/测试全部落点清零）——上料结束只认"二次扫同一个库位码"；未结束就
  扫新库位码 → 拦截并弹窗提示"A01 绑定未结束，请再扫一次 A01 结束绑定"（新弹窗
  `ScanNoticeWindow`，纯告知一个"知道了"按钮）
- **报警确认才入库**（用户现场实测纠正）：报警补扫阶段**只登记不写库**——操作员
  只扫了码没点【继续计时】/【终止计时】确认按钮，追溯库里**不留任何痕迹**；
  确认那一刻一次性落库（先逐件"中途取出"、再整库位结束原因，顺序收口在一处）
- **上料抑制扩到"完全没扫码"**：`IsLoadUnconfirmed`（无"已确认上料"记录即抑制）—
  托盘刚放上、手还没离开就挡光栅时（连库位码都还没扫）不再误报
- **追溯报表窗关闭按钮移到右上角**：标题条由 `DockPanel` 改 `Grid` 两列（标题 `*`
  + 关闭钮 `Auto`）——`DockPanel` 的 `LastChildFill` 会把最后一个子元素（✕）拉伸，
  关闭钮因此飘到标题栏中间
- **测试**：新增会话三道闸/防呆/口径确认用例 8 例、追溯库 prior 累计与待放回台账
  5 例、状态机常闭缺省与续接基线 3 例、报警确认才入库改写 3 例；原超时用例删除
  ——全量 **635/635 全绿**

## V0.0.98（2026-11-10，扫码上料三段式 + 报警现场确认 + 固化追溯库 + 追溯报表窗）

- **需求**（用户现场拍板，四件事）：① 上料时不该报光栅报警——"没有放置托盘不报警、
  放置托盘后等扫码期间不报警、两次扫同一个库位码才算上料结束，之后光栅被挡才
  正常报警"；② 一个库位不止一个产品，操作员扫完所有产品码后**再扫一次库位码**
  确认上料结束；③ 建本地数据库把**库位码 ↔ 产品 SN** 绑定记下来（客户要求可追溯），
  中途报警取出产品的要能追溯"固化不足"；④ 主窗卡片不再显示 SN（显示不下）改为
  显示已绑件数，并做一个本地数据的表格预览界面（参考 HJVision 视觉数据报表）
- **扫码会话改三段式**（`SlotBindingSession`）：扫库位码=**开始该库位上料**（清上
  一轮产品绑定）→ 逐个扫产品码（**追加**进该库位产品清单，一个库位可放多个）
  → **再扫一次同一个库位码=上料结束**（`LoadConfirmed=true`）；扫另一个库位码=
  切换待绑目标（旧目标保持"上料未确认"）。同库位重复扫同一 SN 不重复入库；
  旧版单值 `productCode` 落盘件读时**一次性迁进**产品清单（迁移后盘上即新格式）
- **上料抑制光栅报警**（`SlotCuringMachine` 新增 `loadPendingProvider`，与既有
  极性/复位模式/总开关同款 provider 惯例，每拍现取）：该库位正在上料（已扫库位
  码、货还没上完——手和产品会挡住光栅，报了是误报）→ 该库位报警链**整条静默**
  （不亮红灯/不记报警日志/不进确认窗）；上料确认后下一拍按快照**补报**（不漏报）
- **报警现场确认三步**（`GrillAlarmResetCoordinator` + 报警窗重做）：步骤一
  报警库位清单，每行二选一——【误报·解除】（现场没人取产品，纯误触）或
  【有产品取出】；步骤二**补扫取出的产品 SN**（每扫一件立即落一条"中途取出"
  追溯记录，带当时已固化分钟数）；步骤三**计时处置**——【继续计时】（库位上没
  取出的产品继续固化）/【终止计时】（整个库位产品全部停表，实际已固化时长入库）。
  补扫期间扫码走**独立通道**，不进普通绑定通道（防误绑）
- **报警终止计时**（`SlotCuringMachine.TerminateCuring`）：新增 `SlotPhase.
  Terminated` 相位（黄灯灭、不放绿灯、不再等到点），终止时刻随
  `CuringSlotRecord.TerminatedAt` 落盘（断电恢复仍是终止态），托盘离开按
  **实际已固化时长**记账
- **固化追溯库**（新 `Core/Data/SlotProductTraceStore.cs`）：SQLite
  `slot_product_trace` 表（一件产品一行：绑定/上料确认/开计时/计划时长/离架/
  实际固化分钟/结束原因〔正常放行·中途取出·报警终止·误报解除·人工终止〕/报警
  标志/备注）+ `slot_trace_summary` 视图（一个库位一行汇总）。写入点=扫码绑定/
  上料确认/开计时/离架/报警产生/中途取出/报警终止，全部后台线程（UI 线程禁 DB
  IO），写操作加锁串行（SQLite 写锁是文件级的）
- **主窗卡片改显件数**（V0.0.84~V0.0.86 的 SN 显示整块退役）：卡片库位码下方
  改显示"已绑 N 件"（托盘在架却没绑=红字"未绑定"）；随 SN 显示取消而存在的
  动态行数区/摘要/小屏降档机制（`SnZoneHeight`/`SnZoneCompensation`/
  `SnMaxRows`/`SnMaxRowsForCardHeight`/`SnDisplayText`/`SnZoneOf`/`UpdateSnCardHeight`
  与主窗卡高实测钩子）**整体删除**（项目未上线，无兼容包袱）
- **新增追溯报表窗**（`TraceReportWindow` + `TraceReportViewModel`，主窗顶栏
  【追溯】入口，**登录即可见**——操作员/质检都要能查）：筛选行（时间/库位码/SN/
  结束原因）+ 5 张统计卡（总数/正常放行/异常终止/仍在架/涉及库位）+ 两个视图页签
  （产品明细 / 库位汇总）+ 分页 + **导出 CSV**（当前筛选下的全部记录，UTF-8 带
  BOM）。布局参考 HJVision「视觉数据报表」，配色走本项目主题键板
- **测试**：新增 `SlotProductTraceStoreTests`（8 例）+ `TraceReportViewModelTests`
  （5 例）+ 状态机 6 例（上料抑制/终止计时/报警边沿）+ 报警确认 7 例 + 扫码会话
  6 例；原 11 例 SN 显示用例与 1 例卡高下发用例随功能退役删除（净增 24）——
  全量 **620/620 全绿**

## V0.0.97（2026-11-10，程序①：光栅四项统一跟随工艺策略）

- **缘由**：用户拍板"不要出现某一个不跟随策略、全局的情况，统一跟随策略"——
  工艺策略窗光栅条原来只有门控随策略，信号类型/报警总开关/报警解除三项是
  全局 ini 立即生效，混用口径容易让人以为换了策略就整套换了。
- **模型（`CuringPolicy`）**：新增 `GrillAlarmEnabled`（缺省 true）/
  `GrillPolarity`（缺省 `BlockedOn`）/ `GrillResetMode`（缺省 `Manual`）
  三字段，与既有 `GrillGate` 一起构成光栅四项；旧 JSON 缺字段靠属性初始化器
  保留安全缺省（没有迁移动作、不会落成 false）。
- **策略窗**：光栅条三组控件改为**草稿编辑**（`_editGrillResetMode` /
  `_editGrillSignalInverted` / `_editGrillAlarmEnabled`），setter 只刷新派生
  文案，不写盘不广播；随【保存】/【激活】/【套用】整组写入策略库，重开或
  换选策略时整套回显。XAML ToolTip 统一"随策略保存，激活后生效"。
- **运行期**：`MainViewModel` 的状态机三个 provider、报警复位编排器
  `GrillAlarmResetCoordinator` 的 provider、演示
  `MockPointTableBus.GrillPolarityProvider` 全部改读 `GetActivePolicy()`
  对应字段；策略激活后 `LoadPolicyBook` 立即后台 `ApplyAlarmSwitch` 收敛
  报警（红灯当场灭/复位窗清单即清）并重建报警清单，Pump 每拍兜底。
- **删除（铁律 9，无兼容包袱）**：三个全局中枢
  `GrillAlarmResetModeHub` / `GrillSignalPolarityHub` / `GrillAlarmEnabledHub`
  与两个 ini 解析器 `GrillAlarmResetModeParser` / `GrillSignalPolarityParser`
  整文件删除；`config.sample.ini` 与工作区运行 ini 的
  `[setting] GrillAlarmResetMode` / `GrillSignalPolarity` / `GrillAlarmEnabled`
  三键删除。**现场手改这三个 ini 键自此不再有任何效果**，光栅口径只认激活
  策略。
- **测试**：`CuringPolicyTests` 加三字段 JSON 往返断言 + 旧 JSON 缺字段安全
  缺省 1 例；`CureStationViewModelTests` 把原全局键用例改写为"改草稿→保存
  →重开回显"语义，`MainVm_AlarmPresenter_*` 改用激活策略铺数据；删旧的
  全局键解析/回显 21 例，全量 596/596 全绿。

## V0.0.96（2026-11-10，程序①：扫码枪现场 IP 换段）

- **缘由**：现场网络规划落地，扫码枪侧 DTU 从 169.254 临时段迁至正式网段
  `192.168.1.220`。
- **真源收口（`ScannerOptions.FieldTcpIp`）**：公共常量一处改全链路生效——
  代码缺省、ini 缺键/空值自愈回填（`EnsureDefaultsPersisted`）、配置窗首次
  开箱回显共用此常量；`config.sample.ini` 同步换值。测试断言全走
  `FieldTcpIp` 引用（非字面量），随常量零改动跟随。
- **运行配置同步**：开发机自测 `config\config.ini`（bin 目录）与
  DocShot 种子_ini 中的显式旧值一并换新（显式已写键不走自愈，漏改会口径
  分叉）；CHANGELOG 历史条目按版本记录规则保留旧值原文。**过期运行产物
  （开发机/DocShot 历史日志中的旧 IP 记录）一并清理**——本版起沉淀
  AGENTS.md 铁律 10"现场口径变更＝全落点一次改净"（改前全局搜旧值定位
  含忽略目录的全量落点，改后复搜归零，含运行产物清理），不再等用户提醒。

## V0.0.95（2026-11-10，程序①：未登录=设置整钮禁用+悬停提示；工单链路走查结论登记）

- **缘由**：用户走查界面反馈"没有登录的情况下，设置按钮不可点击，点击提示
  没有登录"，拍板采纳**置灰+悬停提示**方案（禁用态点击无响应是 WPF 禁用
  控件物理特性，反馈改悬停）。
- **门禁收口（`IsSettingsEnabled`）**：未登录同样返回 false（原口径未登录
  可点开下拉、点项时才被 Gate 拦"请先登录"）——下拉里全是管理功能（策略/
  过账/IO测试/点表/用户管理等），无权限的角色展开逐项拦不如直接置灰。
  **operator 登录后整钮禁用口径不变**；admin/dev 登录可用不变。Gate 打点
  拦截链保留（工单/日志等仍在用，未登录点这些入口依旧提示"请先登录"）。
- **悬停提示（`SettingsToolTip` 新增派生属性）**：未登录="未登录——设置
  收拢的是管理功能，请先登录"；operator="操作员无管理权限（除工单外），
  设置不可用"；admin+/dev=下拉功能清单。XAML 设置钮绑
  `ToolTipService.ShowOnDisabled="True"`（禁用态 ToolTip 也显示），
  登录/空闲登出处与 IsSettingsEnabled 同拍失效刷新。
- **测试**：`MainVm_Gate_BlocksWithoutLogin` 补未登录断言（禁用+ToolTip
  文案）；`MainVm_Login_AndRoleGate` 补 operator ToolTip 文案锁定；
  `MainVm_IdleLogout_AutoSignsOut` 断言翻转（operator 空闲登出后未登录=
  设置禁用，原"恢复可用"口径作废）。
- **工单链路走查结论（回答"工单页面跟项目什么关系"，行为零改动）**：
  工单窗是**单线过账的报文参数源+结果回写目标**——`CuringMesPoster` 构造
  注入 `() => WorkOrderStore.Load()`，进站 API0030(I)/出站 API0027+
  API0030(O)/物料上传 API0032 的 RC_NO/BC_NO/PT_NO/EMP_NO 全部取自工单；
  出站被 MES 接受→已生产数量+1 落盘；主窗底部工单带联动。用户"感觉不到
  关系"的根因=三道静默守卫未打通：[CuringMes] 开关/URL 未配、工单途程
  单号 RC_NO 为空、物料上传使能关——任一未通过只记本地日志，界面零表现
  （W68 终版 URL 到位后配好过账即见联动，代码零改动）。

## V0.0.94（2026-11-10，两程序：激活窗参照 HJVision SoftActivation 设计稿重做——状态胶囊 + 悬浮胶囊标题卡 + 窄卡化）

- **缘由**：用户反馈激活窗"太丑"，点名参考 HJVision 的
  `SoftActivation` 窗（V4.4.327 一比一复刻设计稿的自绘激活卡：409 窄卡 +
  渐变标题条盾牌 + 状态胶囊 + 悬浮胶囊标题三卡 + foot 渐变主按钮）。
- **视觉重做（两程序同构，语义零变化）**：
  - 窗形 620→424 窄卡（SizeToContent=Height 不变），无边框圆角+WinShadow
    骨架沿用；标题条走既有 `WinTitleBar` 品牌渐变（全程序一条品牌线，不照抄
    参考稿的独立渐变），左侧加 18×18 半透明白圆角块+白盾 Path（参考稿
    `.dlg-title .ic` 六点盾形直转 Geometry，半透明白是品牌条叠加色非主题键）。
  - **状态胶囊**（参考稿 `.stline`）：呼吸点 7px+档位短词，四档随
    `StatusKind` 变色——绿=永久使用（AlertOk*）/琥珀=剩余 N 天（Warn*，程序②
    字典本次补齐三键）/红=过期·指纹不符（AlertErr*）/蓝=未激活·演示（HintBg
    +Accent）；全文 StatusText 移到标签与胶囊的 ToolTip。
  - **两张悬浮胶囊标题卡**（参考稿 `.gbox`）：设备码/激活码各一张
    CardBg 圆角卡，胶囊标题（Accent 字 11 号 SemiBold）跨卡顶线、WinBg 底
    遮框线；卡内 hint 弱色一行（era 30 天档口径），复制钮收进设备码卡
    hint 行右端；foot 条=CardBg 分隔线亮底，左侧"适用：×××"弱字 +
    右侧既有 FreshPrimaryButton 主按钮（foot 的"关闭"钮删除——标题条 ✕
    与 Esc 已覆盖，参考稿同款只留主钮）。
  - 色板纪律：参考稿深色专属色值全部换项目语义键，Light/Dark 自动跟随
    （DocShot 式独立 harness 四帧目检：两程序 × Light/Dark 胶囊骑线/
    对齐/间距逐项核对）。
- **VM（Core 共用）新增只读派生**：`StatusKind`（四档枚举）与
  `StatusShort`（胶囊短词"永久使用/剩余 N 天/…"），随 StatusText setter
  联动；解析口径 `ResolveStatusKind`/`ResolveStatusShort` 纯函数对齐
  `LicenseHost.StateText` 六档文案（试用档正则提取"剩余 N 天"，取不到回
  "试用中"），`LicenseTests` 补 1 例锁六档映射（总量 616）。
- **语义零变化清单**：VM 属性集合/命令/关窗链/剪贴板逻辑/文案断言全不动；
  程序② `Themes/Light|Dark.xaml` 各补 `Brush.Fresh.WarnBg/WarnBorder/
  WarnFg` 三键（值=程序①字典，CimGatewayThemeTests 键集合全等自动校验）。

## V0.0.93（2026-11-10，固化程控：登录窗"修改密码"回归 + 空闲自动退出 + 四窗简化 + 界面标准沉淀为全局 skill）

- **缘由（用户逐窗拍板）**：① 登录页在"登录"按钮左侧（原"记住密码"位置）加
  "修改密码"按钮，记住密码移到其上方；② 工单信息窗太复杂——能合并的配置项
  就合并，尽可能简化；③ 扫码枪配置窗文字太多——要简单好上手，兼顾美观；
  ④ 过账配置窗/用户管理窗同思路简化；⑤ 把以上界面优化思路**沉淀成全局
  skill**，以后做界面默认按标准执行。
- **登录窗"修改密码"（V0.0.93 加回，推翻 V0.0.49"改密面板已删勿加回"）**：
  - 布局：登录/改密同窗面板互斥切换（`IsChangeMode` + 两 StackPanel
    Visibility 缺省值写 Style Setter 纪律），横幅标题随模式切换，不弹新窗；
    底部按钮区终版经三轮目检定稿（见下文"登录窗返工"段）——记住密码
    单独一行、输入框列正下方（参考 HJVision mFormLogin 行3 口径）。
  - 语义=改**自己的密码**：旧密码验证（`Verify` 拿本人角色作 actor）→ 两次
    一致 → `PasswordHasher.ValidateNewPassword(new, old)`（≥6 位/不得与旧
    相同，UI 与 Store 同一口径）→ `SetPassword`。防锁死红线不受影响（dev
    密码只有 dev 本人可改——先验旧密=本人到场）；每步失败留改密面板红字，
    旧密错清旧密框、规则/一致性错清两个新框。
  - **记忆同步**：勾了"记住密码"的账号改密后记忆密文同步换新（否则下次
    回填旧密码必登录失败）；成功切回登录面板并把新密码填进登录框+绿条
    提示（提示条升级双态配色：`TipIsError` 切 AlertErr*/AlertOk* 语义键）。
  - View 层：四密码框各自 Wire（登录/旧/新/确认，转交+回写"值不同才走"
    防互踢）；键盘链按模式分发（登录=回车跳框/登录、Esc 关窗；改密=旧→新
    →确认→提交、Esc=返回登录不关窗）。
- **工单信息窗简化（字段、门禁、落盘口径零变化，只降学习成本）**：
  - 右列"制程代码"卡并入主列 → 单列两卡："生产信息"（原工单信息/基础信息/
    批次物料上报三组合并：途程/预设/已生产+计数清零并到已生产同行 + 员工
    工号 + 物料条码）与"制程与上传"（PT×2 + 上传使能与按钮同行）；窗
    900×640 → 640 宽定高自适应（SizeToContent=Height + MaxHeight=780 兜底
    滚动）。
  - 字段标签去 `(RC_NO)` 等括号代号（代号与权限说明进 ToolTip，MES 报文
    对照悬停看）；"物料上传使能（勾选后可点下方上传按钮）"→"上传使能"；
    过时的"LEVEL.3（工程师）"文案删除（V0.0.49 三级角色后即失准，权限
    说明统一看顶部门禁条）。
  - 双工位：R/L 两套子标题改"R 工位"/"L 工位"，单工位子标题随
    `ShowPanelHeaders` 隐藏（卡片标题已是"生产信息"，不再重复挂"工单信息"）。
- **扫码枪配置窗简化（配置项与保存校验口径零变化，只降文字密度）**：
  - 右列整卡（接线步骤 4 条 + 生效口径 5 条 + 配置文件 2 行）撤下——关键
    口径浓缩成顶部一行"保存即生效，不需要重启程序"，细节全进各字段 ToolTip
    （含 TCP 现状说明与"勿把 DTU『远端主机』当枪侧 IP"的 V0.0.79 排障提示）。
  - 窗 860×720 → 560 宽定高自适应；连接方式改双 Radio（TCP 钮双向绑
    `EditUseTcp`，串口钮 **OneWay + 新增 `InverseBoolConverter` 取反只显示**
    ——两只都双向取反会互踢：WPF 同组自动取消的另一只 ConvertBack 先写回
    错值，回写链必须唯一）；串口低频参数（波特率四件+调试日志）收折叠
    Expander（点表窗"设备高级参数"同款隐式样式）；字段标签去键名括号
    （PortName 等原文进 ToolTip）；`ScannerConfigViewModel.IniPath` 属性
    随右列删除（改干净改彻底）。
- **测试**：+6（登录改密：成功链+记忆同步+新密回填登录框 / 旧密错留面板 /
  两次不一致 / 短密码与同旧规则 / 空用户名 / 返回登录清场）；工单双工位
  3 例断言随子标题文案与 `ShowPanelHeaders` 更新；空闲自动退出 +7（监视器
  4：恰满触发+防连发 / 活动重置基线 / 0=禁用 / 上限现取生效；VM 接线 3：
  超时自动退回未登录 / 活动保持会话 / 未登录空转）。合计 **615/615 全绿**
  （608 基线 +7）。DocShot 三镜头（cs-login / cs-workorder-operator+admin /
  cs-scanner）重拍目检通过，check_config/check_docs 全 PASS。
- **过账配置窗简化（配置项与保存口径零变化，只降文字密度）**：
  - 右列"口径说明"六条整段撤下——浓缩成顶部一行"保存即生效"提示条（出站
    +1/失败不重传等细节进提示条与字段 ToolTip）；字段标签去 `(MAC_NO)` 等
    键名括号与 API 号（进 ToolTip）；下拉选项文案去英文前缀（"Seconds（秒，
    老项目口径）"→"秒"、"Arrive（托盘到位）"→"托盘到位"，语境进下拉
    ToolTip）；静态参数五个（留空=用 MES 参数记忆）收折叠 Expander；窗
    880×800 → 720 宽定高自适应。
  - **"固化时间单位"+"进站上传时机"收进折叠面板"上报口径（W68 终版校准用，
    一般默认）"**（用户拍板：与策略窗缺省"时"并排出现让人误以为口径不一致
    ——实际两者不同轴：这里配 API0027 **报文契约**（老项目=秒，W68 终版联调
    才动），策略窗配的是**本地显示单位**；折叠后日常不可见，ToolTip 讲清
    区别防误改，校准能力保留代码零改动）。
- **用户管理窗简化（授权规则零变化）**：标签/按钮文案短化（"初始密码
  （≥6 位）"→"初始密码"、"重置密码（免验原密码）"→"重置密码"、
  "－ 删除选中账号"→"删除账号"、"确认新密码"去空格 hack）；重置与
  删除两钮并一行等宽；组标题精简（"系统账号"→"账号"、"重置选中账号
  密码"→"重置密码"）；窗 760×620 → 640×560 定高。
- **登录窗返工（用户目检拍回两处）**：① 输入框不对齐——用户名行与密码行
  是两个独立 Grid，Auto 标签列各按字数算宽必错位 → 四个输入 Grid 标签列
  统一固定宽 60（"确认新密码"改"确认密码"四字入格）；② "记住密码"位置
  三轮定稿——用户先嫌别扭、否决"一行三件"重排（"还是单独一行"），最终
  参考 HJVision 老项目 `mFormLogin` 行3 口径：**保持单独一行，水平位置=
  输入框列正下方**（同款 60 标签列占位，勾选框左缘与上方输入框一条线——
  不顶格贴左也不右悬，标签列宽调整自动跟随）；窗宽回 420。扫码枪窗连接
  方式 Radio 文案去括号注记（"TCP 网络（现场现行）"→"TCP 网络"，口径留
  在 ToolTip）。
- **登录空闲自动退出（V0.0.93 新功能，用户拍板"登录也要加过一定时间自动
  退出"——防离岗后账号被他人顺手使用）**：
  - Core 新增 `Security/IdleLogoutMonitor`（纯逻辑可测）：活动打点 +
    超时判定；分钟数经 provider 每拍现取（先例 resetModeProvider 模式），
    <=0=不启用；恰满上限触发，触发后基线重置防连发；时钟可注入（测试
    假时钟推进）。
  - 接线三件：MainWindow ctor 挂 `InputManager.PreProcessInput`（**进程级**
    ——主窗/全部弹窗/菜单的鼠标键盘都算活动，纯内存打点零成本）；主窗
    `_refreshTimer` 500ms 拍顺带 `Tick()`；`LogoutDue` → 静默登出（不弹框
    ——超时即人已离岗；日志一行 + 顶栏回"未登录" + 门禁三件通知对称收回，
    之后操作被 Gate 拦"请先登录"）。
  - 基线契约：登录成功即 `NotifyActivity()`——开程序晾了很久才登录的
    场景若沿用开程序基线，登录后下一拍就"超时"被登出。
  - 配置：config.ini `[setting] AutoLogoutMinutes`（缺省 15，0/负/非法=
    不启用；ctor 读一次缓存，改 ini 重启生效，同 ScanIntervalMs 口径），
    config.sample.ini 已同步（铁律 8）。
- **标准沉淀（用户拍板：以后做界面默认执行，不再逐次提醒）**：本批方法论
  沉淀为全局 skill **`ui-simplify`**（`C:\Users\Administrator\.config\opencode\
  skills\ui-simplify\SKILL.md`，跨项目通用）——信息三层模型（决策字段上
  界面/语境进 ToolTip/全局口径一行提示条）+ 十条手法 + WPF 坑位清单 +
  截图目检五件事；AGENTS 新增「界面简化标准」节指向该 skill。
  > 注（2026-11-16）：该 skill 已整体并入 **`ui-mockup-studio`**
  > （`skills\ui-mockup-studio\references\simplify-playbook.md`），`ui-simplify`
  > 目录已删除；上句保留为当时的历史记录。
- **文档**：AGENTS 权限门禁语义⑦重写为"改密双通道"、⑨记忆链路恢复、
  扫码枪配置窗⑨段落与关键文件导航表同步；README 改密两通道口径。

## V0.0.92（2026-11-10，两程序：模态弹窗"切后台再切回"护栏加固——判据去主窗锚定 + Activated 双保险）

- **bug（用户实测复现）**：主界面开着模态弹窗（如工单信息窗）→ Win+D 显示
  桌面 → 任务视图点主窗缩略图切回 → 回到主界面点哪都没反应——真弹窗被
  最小化在后面看不到，操作全被模态拦截。V0.0.88 的护栏在这条路径上失灵。
- **根因**：`ModalForegroundGuard` 用 `Application.MainWindow` 判"谁是主窗"——
  该属性随激活漂移（模态弹窗打开后指向弹窗），跨应用切回主窗的瞬间还没簿记
  回来，弹窗被误标成"主窗"后它 enabled、"主窗被禁"判据永假 → 护栏不动作。
- **改法（全在 `ModalForegroundGuard.cs` 一处，两程序接线零变化）**：
  1. **判据去主窗锚定**：`PickRestoreIndex` 从"主窗被禁"放宽为"存在可见且
     被禁的窗口"⇔ 有 ShowDialog 在跑（WPF ShowDialog 禁本线程全部其它窗口，
     主窗必在其中；项目无窗口级 IsEnabled 手动赋值，非模态窗零误伤），目标
     =可见 enabled 的最后一个。`WinSnapshot` 删 `IsMain` 字段（判据纯看
     可见/禁用两态，判据永不写主窗身份）；
  2. **主窗判定改用 Install 锚定的 `_mainWin` 引用**（App 主窗 Show() 后
     Install 时锁定，不随激活漂移）——RestoreTopModal 的"主窗是否可见"总闸
     不再依赖漂移属性；
  3. **Activated 双保险（新增第二条信号）**：进程内窗口切换不发
     WM_ACTIVATEAPP（应用前台没变）——Alt+Tab/任务视图选中被模态禁用的
     主窗同样幽灵拦截，主窗重新获得激活时也走一遍找回（无模态时判据早退
     零开销；弹窗正常关闭触发的主窗重激活在判据处自然短路）。
- **测试**：+1 用例（判据不锚定主窗：被禁窗不在首位也触发），护栏判据
  8 例，合计 602 全绿（601 基线 +1）。
- **已知边界**：MessageBox 是 Win32 原生对话框（不进 Application.Windows、
  不禁 WPF IsEnabled），判据覆盖不到——靠 OS owner 关系兜底，现场若反馈
  再升级自绘确认窗（AGENTS 已知坑节已登记全语义）。

## V0.0.91（2026-11-09，固化程控：工艺策略窗光栅条触摸屏放大——纯 UI，逻辑零改动）

- **缘由**：客户实机反馈——现场是触摸屏，光栅条上的开关/分段按钮太小
  （视觉高约 22px/字号 11）手指难点准，要求"稍微做大点，方便触摸点击"。
- **改法（全在 `CuringPolicyWindow.xaml`，VM/状态机/测试零改动）**：
  1. `GrillSwitch`（门控 + 光栅报警两个滑块开关）：视觉高 22→34px——
     字号 11→13、Padding 10,4→12,6、滑轨 30×14→40×20（圆角 7→10）、
     滑钮 10→16，圆角 4→5 与放大后的比例对齐；
  2. `GrillSegment`（常开/常闭、人工/自动四枚分段钮）：升级为**一体式
     分段控件**——外框浅底圆角胶囊（CanvasBg 底 + Border 框 + Padding 3）
     内嵌两枚无边框小板，选中枚蓝底反白、悬停浅灰底；字号 11→13、
     触摸目标高≈35px。原来四枚各自独立小胶囊边框冗余，外框缺省态
     "两个灰框悬空"，一体后视觉语言与开关统一也更精致；
  3. 按钮放大多占的宽度由**三条竖分隔 Margin 16→8** 补回，整条带总宽
     基本不变（1280 缺省窗宽仍有裕量）；
  4. 窗口 `MinWidth` 1080→1180——原最小宽下这条带放不下放大后的控件
     会裁掉右侧"报警解除"，提高保底防缩窗截断。
- **验证**：构建 0 警告 0 错误；全量测试 601/601（纯 XAML 改动不新加
  用例，基线不变）；客户目检通过。

## V0.0.90（2026-11-09，固化程控：光栅报警总开关——策略窗一键"关=整链静默"，缺省开启）

- **功能**：工艺策略窗光栅带新增**"光栅报警"总开关**（用户拍板"关闭则
  不报警，默认开启"）：开=计时中光栅被挡即报警（既有行为零变化）；
  关=整条报警链静默——被挡边沿吞掉（零写灯零日志）、已挂着的报警当场
  解除（红灯灭/黄灯复亮/机台蜂鸣停/塔灯回正常色/"报警复位"窗清单即清），
  日志记"报警总开关已关闭（L=挡 R=挡），报警解除"（红灯是开关压灭的
  不是让空的，读数保留说明人手可能还在架区）。**门控闸不受影响**——开了
  "光栅门控"的策略照常"托盘到位要光栅让空才开计时"（工艺防呆与报警
  是两回事，勿顺带关掉）。
- **收口**：真源=程序① `GrillAlarmEnabledHub`（新中枢，仿
  GrillSignalPolarityHub；ini `[setting] GrillAlarmEnabled` 缺省 1；显式
  "0"=关，缺键/空值/非法值自愈回开——宁可多报不漏报）+ 状态机构造第 8
  可选参 `grillAlarmEnabledProvider` 每拍现取（null=恒开启，Core 独立/
  测试缺省零改动）。双保险收敛：Hub.Changed 广播→主窗 Task.Run 立即
  调 `ApplyAlarmSwitch`（红灯当场灭，不等心跳）+ Pump 每拍兜底（漏广播
  也最迟 1 秒）；重开开关的补报兜底=关闭期间被挡漏掉的下一拍按快照补上
  （不等下次光栅边沿——StartCuring 起点复核/续算恢复复核同口径跳过静默）。
  `SetGrillAlarm` 解除来源加第三口径 `offNote`（manual 优先）。
- **UI**：光栅带列重排 7→9 列（标志物｜门控｜**报警总开关**｜信号类型｜
  报警解除），开关用 `GrillSwitch` 滑块样式（与门控开关同款=一眼"这是
  个总闸"），文字"已开启/已关闭"随切换换、ToolTip 双口径。
  `config.sample.ini` 同步键 + 注释（门控不受影响一行写明）。
- **测试**：+11 用例（状态机 4=静默零网络写/关即解除/兜底解除/重开补报；
  VM 3 方法=换向落盘广播 + 开窗回显 + ini 解析 Theory5 数据：显式"0"=关、
  其余/缺省/非法=开），合计 601 全绿（590 基线 +11）。

## V0.0.89（2026-11-09，固化程控：默认时长单位"时"收尾——清显式 Minutes 旧记忆 + 小时口径缺省形态对齐）

- **bug**：V0.0.84 拍板"缺省单位=时"后界面仍显示"分"。根因不在代码链路
  （`DurationUnit.ReadIni` 缺省 Hours、测试已锁），而是运行目录
  `config.ini` 存有显式 `PolicyTimeUnit=Minutes`（V0.0.84 之前切过单位落盘的
  旧记忆）——按"显式 Minutes 读盘为准"一直压着新缺省。收尾两处：
  程序① bin 调试目录与 DocShot 截图种子（培训文档截图口径随缺省走"时"）。
- **缺省形态对齐小时口径**（改干净改彻底，运行时首拍即自愈、本笔保
  "预览≈运行"）：`MainViewModel` 两字段初值 `_remainUnit1`"分"→"小时"、
  `_totalDisplay`"0 分"→"0分"；XAML 设计时 `FallbackValue` 六处——主窗
  卡片大数字 47/分→2/小时、副文"120 分"→"2小时"；策略窗全局时长框
  120→2、单位下拉 SelectedIndex 1→0、画布格 120→2、浮层摘要"45 分"→
  "2小时"、输入后缀"分"→"时"、两处 ToolTip"（分钟）"→"（小时）"。
- **测试**：零新增（V0.0.84 已锁缺键/空值/非法/Seconds 自愈回 Hours——
  本笔纯清理显式旧值与缺省形态），590 全绿维持。

## V0.0.88（2026-11-09，两程序：模态弹窗"切后台再切回自动找回"护栏——修幽灵模态拦截）

- **bug**：主界面开着模态弹窗（ShowDialog）时把软件切到后台再切回，前台落到
  被模态禁用的主窗上——主窗"看得见点不动"像死机，真正的弹窗压在后面，
  用户操作全被拦截（需 Alt+Tab 自找）。HJVision V4.4.384 已修同款，本次移植。
- **机制（WPF 版）**：`ModalForegroundGuard`（Core 共享）在主窗 HwndSource 挂
  WndProc 收 `WM_ACTIVATEAPP(wParam=TRUE)`（应用整体回前台的系统广播）→
  延迟一拍把"还活着的最上层模态弹窗" Restore+Activate 回前台。选窗判据
  纯函数 `PickRestoreIndex`：WPF ShowDialog 会禁用本应用**全部**其它窗口，
  故主窗被禁 ⇔ 有模态在跑（无模态整体不动作，日志/报警/报警复位窗等
  非模态窗零误伤）；非主窗可见 enabled 的最后一个（集合序=打开序）=最上层
  模态弹窗，多层弹窗自动取真正接客层。
- **接线**：两程序 `App.xaml.cs` 主窗 `Show()` 后各一行 `Install(win)`；
  新增弹窗零接线（ShowDialog 自动受保护，MessageBox 原生窗口天然无此问题）。
- **基建**：`CureLine.Core` 开启 `UseWPF`（护栏用 Window/HwndSource）；
  WindowsDesktop SDK 会把 System.IO / System.Net.Http 从隐式 using 集移除，
  在 csproj 集中 `<Using>` 补回，源文件零改动。
- **测试**：+7 用例（无模态不动作/非模态零误伤/单层模态/多层取最上层/
  隐藏窗跳过/无候选防炸/主窗隐藏），合计 590 全绿。

## V0.0.87（2026-11-09，固化程控：登录窗"记住密码"删括号注释 + 同行排版）

- **登录窗勾选文案精简**（程序① `LoginWindow.xaml`）：`记住密码（按账号各记
  各的）`→`记住密码`——括号里的机制说明（每账号各记各的 DPAPI 密文）对操作
  员无操作价值，语义注释收进 XAML 注释与 `RunModeSettings` 头注释。
- **同行排版**：删括号后勾选整行变短、与右下独占一行的登录钮显松散——
  「记住密码」（左，垂直居中）与「登 录」按钮（右）合并同一 Grid 行，
  窗体更紧凑；密码遗失找管理员重置的注释随行保留。

## V0.0.86（2026-11-09，固化程控：主窗卡片 ToolTip 增加完整 SN——摘要看不全，悬停看全码）

- **卡片 ToolTip 加完整产品 SN**（`MainWindow.xaml` SnCardCap 的 ToolTip，
  `ProductCode` 属性=未截断原值；卡上 `BindingText` 仍是按行数档摘要的显示口径）：
  库位码行下方新增"产品 SN：…"一行，超长码在卡上被摘要成"头 6+…+尾 10"后，
  悬停 12 秒（既有 ShowDuration）即可核对全码，不用去翻绑定簿。
- **未绑定整行隐藏**：`ProductCode=""` 时 DataTrigger 收 Collapsed——卡片
  红字"未绑定"已足够，ToolTip 不出"产品 SN："空行（Visibility 缺省值写进
  Style Setter，遵守触发器死区纪律）。
- **口径变更**：推翻 V0.0.82"ToolTip 不给全码"的用户否决（当时场景是整串
  缩小方案的一部分，现已换行数区方案，ToolTip 补全码语义成立）——注释同步。

## V0.0.85（2026-11-09，固化程控：主窗卡片 SN 小屏自适应——卡矮时降行数档，重叠风险下优先固化时间）

用户拍板补充 V0.0.84 的行数区：SN 过长时"尽量换行显示完整"，但小屏/卡片太矮、
SN 换行会与下方固化时间文本重叠时，**优先保证不重叠**——SN 减少显示行，
中间的文本用 … 代替：

- **卡高实测链（View → VM 单向一次）**：`MainWindow` code-behind 在
  Loaded/ContentRendered 两幂等入口下钻视觉树，找到第一张 SlotCard 卡根
  Border（30 卡 UniformGrid 均分同高，量一张代表全部），订阅其 SizeChanged
  把实测高喂给 `MainViewModel.UpdateSnCardHeight`——窗口 resize/主题缩放即
  档位热降/热升的唯一入口；找到实测点才接管（fail-safe：结构异常时档恒 4、
  行为与 V0.0.84 一致）。
- **档位换算唯一口 `SnMaxRowsForCardHeight`**（RackSlotViewModel 纯函数，
  卡高 → 1~4 档）：卡内除 SN 外必需区按模板定标 ≈129px（库位码 23 + mid
  大数字视图最小 70 + foot 18 + 内边距 18）+ 10 渲染误差缓冲 = 139——剩余
  纵向空间除行高 16（扣 SN 上距 4）即档位：卡高 ≥207 → 4 档（正常窗口全
  覆盖，行为与 V0.0.84 完全一致）/ ≥191 → 3 / ≥175 → 2 / 更低 → 1。常数
  宁紧勿松（取大=早降档，不重叠是底线）。
- **阈值与区高随档联动**：摘要起征点 = 档×13（4→52 同 V0.0.84、3→39、
  2→26 同 V0.0.83、1→13）；被截才摘要保头尾——档 2~4 "头 6+…+尾 10"
  （17 字符两行区装下）、1 档（极矮卡底线）缩"头 4+…+尾 6"（11 字符单行
  装下）。区高分档：档 2 起 1~2 行仍保 32（锚点零移动语义只在正常窗有效），
  1 档塌到单行 16、mid 补偿同拍 20——同窗 30 卡全体同塌、观感一致；
  缺省档 4 时既有全部口径零变化。
- **下发通路**：`RackSlotViewModel.SnMaxRows`（缺省 4，钳制 1~4）setter
  变化即调 `RecomputeSnPresentation`（四属性同拍重算，降/升档不等下一拍
  Refresh——窗口拖动中立刻反映）；`UpdateSnCardHeight` 档位变化才遍历
  Slots 下发（值不同才走，防 SizeChanged 高频重复）。
- **测试 +6（583/583 全绿）**：3/2/1 档阈值边界（39/40、26/27、13/20 与
  摘要形态）、0/9 档钳制、卡高→档位 8 档界全断言、
  `MainVm_UpdateSnCardHeight_DispatchesRowsToAllSlots` 全 30 卡下发/复原/GUI
  烟测路径。
- **验证**：`dotnet build` 0 警 0 错；GUI 烟测起 exe 存活正常。
- **二轮收口（同版本，用户实测回归"缩小窗口时 SN 与固化时间重叠、Mock 刷新后才恢复"）**：
  ① **根因一（XAML 溢出绘制）**：mid 的垂直 StackPanel 量 child 传 ∞ 高约束，
  内部 Viewbox(MaxHeight=36/16) 的 DownOnly 缩放失效——Row1 扣掉 SN 补偿装
  不下大数字全套 70px 时，Row1 Grid 不裁 child，大数字/进度条**溢出绘制**进
  SN 区（下溢进 foot）；Mock 快速流转把 Kind 切到状态词视图（Desired≈30）
  时溢出消失，观感"新数据来才恢复"——**生产低频数据下重叠会持续存在**。
  修复=mid 内容整包 `Viewbox(DownOnly MaxHeight=70)`（Viewbox 收单 child，
  两互斥视图 StackPanel 先装一格 Grid）：够高时 70 原样（正常窗零变化），
  不够时 mid 整体等比缩，任何窗高**永不溢出**；
  ② **根因二（档界低估）**：`SnMaxRowsForCardHeight` 漏计 mid 的 Margin-bottom
  补偿——SN 区高度在 Row0 占一份、mid 补偿（=SN 区同值）在 Row1 **再占一份**，
  档界被系统性低估 30~62px，缩小窗口必穿过"判了高档却装不下"的溢出带。修复
  =公式改 Chrome+双份 SN 占高（`r=floor((h−143)/32)`，缓冲收 10→6），档界
  >271→4 / >239→3 / >207→2 / >175→1（1080p 最大化卡高 ≈277 仍 4 档，正常窗
  行为与 V0.0.84 不变；另首轮实现分母笔误写成 2×(4+16)=40（应为 2×16=32，
  整体多降半档），测试当轮即拦即改；
  ③ **测试同步**：卡高分档用例升 11 断言双边（175/207/239/271），VM 分发用例
  档位样值 190→210（新档界下 190→1 档）；583/583 全绿；
  ④ **GUI 扫窗验证**：卡高 ≈125（1 档极矮）与 ≈183 两级下，计时中大数字
  卡 mid 完整等比缩显示、与 SN 区零重叠——修复后不再依赖数据刷新重排。

## V0.0.84（2026-11-09，固化程控：主窗卡片 SN 动态行数区（长码递增三行/四行）+ 时长显示缺省单位改"时"）

用户两拍板一次收口：

- **SN 动态行数区**：V0.0.83 恒定两行（>26 摘要掐中段的极端）放不下更长的
  现场码——用户拍板「两行显示不完就三行，三行不行就四行」。SN 区按显示
  文本长度分档：**1~2 行恒高 32**（V0.0.83 定标原样保留，短码与摘要码锚点
  零移动）、**3 行 48、4 行 64**（保守 13 字符/行估算，分档唯一口
  `RackSlotViewModel.SnZoneOf`）；`Border.Height` 直绑新属性
  `SnZoneHeight`，mid 补偿从 Style+DataTrigger（恒 36）改为直绑新属性
  `SnZoneCompensation`（=Margin-top 4+区高 → 36/52/68，无绑定 Collapsed
  时=0）——V0.0.81 双补偿语义保留，区高变化同步增减、mid 不漂。
- **摘要阈值 26→52**：52=四行容量保守口径（≈104px 文本/7.5px×4 行）——
  ≤52 原样换行完整可见；>52 才摘要「头 6+…+尾 10」（17 字符 ≈1.3 行，
  两行区必装下，头尾双可见如故）。未绑定/空码/ClipToBounds 保险与流程
  语义零变化。
- **时长显示缺省单位改"时"**：`DurationUnit.ReadIni` 缺键/空值/非法值/
  存量 "Seconds"（档已删）一律自愈回 **Hours**（2026-11-09 用户拍板——
  开箱即小时口径）；现场显式写 Minutes 读盘为准不受缺省影响。
  `config.sample.ini` 样例同步 `PolicyTimeUnit=Hours`；显示/输入口径
  语义不变（存储、状态机计时、断电续算、过账恒为分钟）。
- **测试铺底口径迁移**：策略窗 VM 构造 `LoadTimeUnit()` 以盘上 ini 为准
  （内存静态铺底无效），缺省翻 Hours 后 14 个按分钟字面编写的既有用例
  统一改为「构造前写盘 `PolicyTimeUnit=Minutes`」铺底；新增
  `DurationUnit_ReadIniDefault_MissingAndInvalidFallsBackToHours` 锁缺省
  链（缺键/非法/Seconds 回 Hours、显式 Minutes 不受影响）；SN 用例随动态
  行数改 8 例（26 两行区/27~39 三行区 52/40~52 四行区 68/53 摘要回两行）。
- **验证**：`dotnet build` 0 警 0 错，`dotnet test` **577/577 全绿**。

## V0.0.83（2026-11-09，固化程控：主窗卡片 SN 改两行换行区域——长短消化在区内，其他布局零牵动）

V0.0.82 的"等比缩小"路线观感掉档（长码整串缩小视觉弱化），用户拍板改**换行
显示**：SN 可能很长也可能很短——长的在区域内自动换行、短的占一行；且无论
长短，**卡片其他元素的摆放不允许被 SN 长度牵动**。一轮收口：

- **固定两行区域**：SN 区从 Viewbox 换成固定 `Height=32` 的 Border（≈11 号
  字 ×2 行 + 兜底余量）——短码一行垂直居中、长码 `TextWrapping=Wrap` 自动
  换行消化在区域内；同卡 1 行↔2 行区域高度恒定，mid 大数字/状态词与 foot
  位置零变化。
- **布局锚点统一**：SN 区总占位 = Margin-top 4 + 32 = 36，mid 补偿 Margin
  恒定 36（V0.0.81 双补偿机制按新占位改值）——"有 SN 卡"与"无 SN 卡"
  （整区 Collapsed）的 mid 居中锚点完全一致，相邻卡不减不添同高。
- **VM 摘要阈值 22→26**：26=两行容量保守口径（最窄正常窗口 ≈1280 下 10 列
  卡 ≈128px、去内边距文本 ≈104px、11 号 ≈7.5px/字符 → 两行 ≈27.7）——码 ≤26
  两行内完整可见；>26 才摘要「头 6+…+尾 10」（17 字符 ≈1.2 行，两行必装下，
  头尾双可见）。`ClipToBounds` 只是防字体回退把第三行画出界外的保险，正常
  口径永不触发。
- **改干净改彻底**：`Viewbox` 缩放包装与 `SnMaxWidthConverter`（缩放下限
  约束转换器）随换行口径一并退役删除，无壳残留。
- **验证**：`dotnet build` 0 警 0 错，`dotnet test` **574/574 全绿**（SN
  边界用例随阈值改 26：≤26 原样 / >26 摘要头尾）。

## V0.0.82（2026-11-09，固化程控：主窗卡片 SN 超长显示收口——字号下限 + 头尾摘要，去掉 tooltip 方案）

现场反馈长 SN 码在卡片上"显示不全"（V0.0.80 的省略号截断+悬停 tooltip 不直观，
用户明确否决）。一次返工后 V2 定稿（第一版"整串无下限等比缩全显"被现场实测
否决：字号缩到 4~5 号像小蚂蚁）：

- **等比缩放但有下限**：SN 行外包 `Viewbox`（Uniform+DownOnly），里层
  TextBlock 挂 `MaxWidth=宿主 ActualWidth×1.35`（`SnMaxWidthConverter`）——
  码短=11 号 SemiBold 主题蓝原样；码长整串等比缩小但**缩放因子下限 ≈0.74
  （视觉 ≈8 号）**，码再长也不会缩成小字；装不下的尾段由省略号兜底。
- **VM 摘要保头尾**：`BindingText` 对超 22 字符的码编成**「头 6 位 + … +
  尾 10 位」**（17 字符，带宽 ≈卡宽×1.26 落在下限容量内不再触发省略）——
  头部型号/批次前缀与尾部对账流水**双可见**，中段剩余价值最低省阅；22 字符
  以内原样，"未绑定"红字触发器与业务语义零变化。
- **布局零牵连**：行盒高恒 15+3=18 逻辑 px（缩放只发生在盒内），V0.0.81 的
  mid 补偿 Margin=18 恒准，mid 水平线锁定与大数字区空间不受 SN 长度影响；
  可见性触发器挂 Viewbox、色/字重挂里层 TextBlock（防 Height=15 的盒子在
  里层 TextBlock Collapsed 时仍占位——无绑定卡平白多出 18px 空隙的坑）。
- **改干净改彻底**：`RackSlotViewModel.BindingTip` 属性及 Refresh 赋值删除
  （tooltip 看全已废止，属性不留空壳）。
- **验证**：`dotnet build` 0 警 0 错，`dotnet test` **574/574 全绿**（+4 ：
  SN 文案四态——未绑定/空码收起/22 阈原样/超长摘要头尾）；DocShot 实拍
  目检三帧——正常帧 `SN-2026-000123` 11 号原样零回归、临时超长帧
  `AAAA-2…1234567890` 头尾完整可见 ≈8 号清晰、归位帧与正片逐像素一致。

## V0.0.81（2026-11-07，固化程控：扫码枪出厂缺省收口（Enabled 缺省=启用 + [Scanner] 缺键自愈落盘））

现场二次踩同一坑：部署目录重建/新构建覆盖后配置回到出厂，`[Scanner] Enabled`
回到 0、启动日志"扫码枪：未启用"——上一版（V0.0.79）已把 Mode/TcpIp 缺省
翻成现场口径，**唯独 Enabled 还缺省 0**；配置窗"启用建议只预填不落盘"的
旧过渡设计又造成"界面上勾着启用、ini 里没有"的错觉，用户点一次保存才回正。
本轮把这两处错位一次收口：**出厂缺省=现场口径包含启用**，且缺省值字面落盘。

### 配置模型（`ScannerOptions`）

- **`Enabled` 缺省翻转 false→true**：`Load()` 对 `[Scanner] Enabled` 的
  ini 缺省 "0"→"1"——部署目录重建/新构建覆盖部署后**开箱即连**（与
  Mode=Tcp/TcpIp 预置/8899 的现场口径完整对齐）；想不连=配置窗取消【启用】
  勾选保存，或 ini 显式写 Enabled=0（唯一关闭口）。
- **新增 `EnsureDefaultsPersisted()`：[Scanner] 缺键自愈落盘**——启动装配
  （`InitScanner`）调用一次，把 ini 里"根本没写"的键按出厂缺省值字面回填
  （哨兵探测缺键，**幂等：已写的键一律不碰**——现场手工改过的 TcpIp、
  显式 Enabled=0、手工留空的串口键原样保留）。此后现场打开 config.ini
  直接看到完整扫码枪段（Enabled=1/Mode=Tcp/TcpIp=169.254.173.207/
  TcpPort=8899/TriggerCommand=），不再有"内存里有缺省、文件里空白"的两本账，
  备份/核对/重部署都有字面锚点。

### 配置窗（`ScannerConfigViewModel`）

- **删除"启用建议只预填不落盘"分支**（V0.0.79 的过渡设计）：出厂数据源
  本身=启用后回显与文件零错位，"界面勾着、ini 没生效"的错觉坑随之消失；
  保存仍是唯一落盘口（`Save()` 全量写节），显式关闭后原样回显不打扰。

### UI 附带修正（V0.0.80 卡片 SN 行的位置回归）

- 库位码下 SN 行把 mid 区（状态词/大数字）整体推下了约 9 逻辑 px——
  卡片 mid Grid 挂**动态补偿 Margin**（`HasBindingText` 时 Margin-bottom
  = SN 行占高 18px）：显示 SN 的卡与相邻无 SN 卡的 mid 文本回到**完全
  同一水平线**（几何补偿：居中锚点抵消 top 行高增量），foot 贴底不变，
  无绑定卡与 V0.0.79 之前像素级一致（用户实测"不要动位置"拍板）。

### 测试（569 → 570，旧锁更新 + 新锁）

- **`TestScope` 统一预写 `[Scanner] Enabled=0`**（测试护栏）：出厂缺省
  翻转后凡构造 `MainViewModel` 的用例不会真起 TCP 连接线程（测试域统一
  无枪边界，一处改全域生效）；要测"启用"的用例显式写 1 或直接 new 对象。
- 旧锁更新：`ScannerOptions_Defaults_AreFieldTcpPreset`、
  `ScannerOptions_Defaults_SelfHeal`、`ScannerConfigVm_FirstOpen_EchoesTcpPreset`
  改锁"缺省=启用"（首开用例删 TestScope 预写行再锁真·无 ini 场景）；
  SkipReasonText 注释口径同步（显式关闭=跳过，出厂不再此态）。
- 新锁：`EnsureDefaultsPersisted_WritesMissingKeys_KeepsExplicitValues`
  （缺键全节字面回填 + 显式值三键保留）。
- `dotnet build` 0 警 0 错，`dotnet test` **570/570 全绿**。

## V0.0.80（2026-11-07，固化程控：主窗卡片产品码（SN）上移显示——从卡片底部迁到库位码正下方）

用户反馈：产品 SN 码写在卡片最底部（foot 第二行）太不醒目，扫码登记后
现场对货找码费眼。经确认的视觉调整——纯 XAML 布局迁移，绑定属性与
业务语义（`BindingText`/`BindingTip`/`HasBindingText`/`BindingMissing`）零变化。

### 卡片模板（`MainWindow.xaml` 仓位卡 DataTemplate）

- **位置迁移**：产品码行从 foot 第二行（卡片死底）迁到 **top 区库位码
  正下方**（Caption 二行化：Row0=库位码+状态胶囊、Row1=产品码独占整行）；
  foot 回归单行（状态彩点+层名 | 托盘），原第二行整行删除。
- **字号/字重**：10 号灰 → **11 号 SemiBold**（"稍微增大"口径；
  库位码 17 号 ExtraBold 不动，层级仍分明）。
- **颜色**：默认（已绑产品）走 **`Brush.Accent`**——项目主题蓝，双主题
  同名键（浅 #1E90FF / 深 #4FC3F7），醒目而克制（不与状态彩字
  橙/紫/绿/红冲突）；**未绑定红字 `Brush.StateRed` 报警触发器原样保留**
  （红字优先于蓝字，只提示不拦截流程语义不变）。
- 布局细节：无绑定且无报警整行 Collapsed（Auto 行自动塌缩不占高，空位卡
  零影响）；码过长照旧省略号截断、悬停全文（ToolTip=BindingTip 保留）；
  缺省色/可见性/字重全进 Style Setter（XAML 触发器死区坑⑥ 纪律）。

### 文档同步

- 三份固化手册：操作员手册卡片结构表改五行口径（新增"产品码"行、
  "底部两行"改"底部一行"）+ 扫码规则两条位置描述；内部手册扫码语义⑥
  "卡片 foot 红字"改"卡片库位码下方红字"；客户手册扫码状态表与说明
  两处"卡片底部"改"库位编号正下方（蓝色加粗）"。
- `MainViewModel` 产品码属性组 XML 注释同步（foot→库位码下方）。

### 验证

- `dotnet build` 0 警 0 错，`dotnet test` **569/569 全绿**（纯视觉迁移
  无逻辑变更，无新用例——绑定语义原有用例全部照旧通过）。
- GUI 冒烟：程序① 起 exe 进程存活后正常关闭（卡片模板无运行时崩溃）。

## V0.0.79（2026-11-07，固化程控：扫码枪配置缺省值=现场 TCP 预置（配置窗开箱即现场口径））

现场实测 V0.0.78 时连环报"扫码枪连接超时"——根因是把 DTU 遗留死配置里指向
旧上位机的"远端主机地址"（169.254.254.96）当枪侧 IP 填进了 `TcpIp`（现场
`config\config.ini` 已修正为 169.254.173.207）。为杜绝这类手抄错，按用户
拍板把缺省值本身做成现场预置：**无 `[Scanner]` 配置的机器开箱即现场 TCP 口径，
配置窗打开回显就是对的**，不再依赖现场手抄 IP/端口。

### 配置模型（`ScannerOptions`）

- **缺省值翻转**：`Mode` 缺省 `Serial`→**`Tcp`**（规范化同步改：显式
  "Serial" 走串口，其余/非法值一律回 Tcp——缺省口径=现场现行）；
  `TcpIp` 缺省空→**现场预置值 `FieldTcpIp="169.254.173.207"`（公共常量
  真源，样例/配置窗/程序缺省三处共用）**；`TcpPort` 缺省 8899、
  `TriggerCommand` 缺省空（=不发，红线不变）不变。
- **`TcpIp` 无"持久未配置"态**：kernel32 对空值键返回 0 字符，
  `IniFile.ReadStr` 视为缺键自愈回预置——手工清空 TcpIp 落盘后下次启动
  仍回到现场值；想不连 TCP=切 Serial 方式或关 Enabled（测试锁语义
  `ScannerOptions_TcpIpEmpty_SelfHealsToPreset`）。
- `Enabled` 代码缺省仍 0——无枪开发机/自动化测试零连接尝试；现场按样例
  `Enabled=1` 开箱即连。

### 配置窗（`ScannerConfigViewModel`）

- 首次打开回显即完整现场 TCP 形态（勾 TCP + 预置 IP/8899 + 指令空）；仅
  "出厂缺省形态（未启用 + 串口桶全空 + TcpIp 仍=FieldTcpIp）"把【启用】
  勾上作建议，**只预填不落盘**。**V0.0.77 的"串口方式预填 USB 关键字"
  已随 TCP 缺省化撤销**（现场已换 TCP 接入；串口桶全空、代填反而误导）——
  用户改过 TcpIp/定位/确认过 Enabled=0 的机器原样回显不打扰。
- XAML 提示对齐：TCP 勾选框标"缺省勾选=现场现行"，TcpIp 提示补"缺省已
  预置现场值、勿把 DTU 死配置里的『远端主机』地址当枪侧 IP"。

### 测试（567 → 568，改旧锁 + 补新锁）

- 改旧锁：`InvalidMode_FallsBackToSerial`→`ExplicitSerialOnly`（仅显式
  Serial 走串口）；`InvalidMode_RunsAsSerial`→`RunsAsTcp`（非法 Mode 整链
  落缺省 Tcp+预置 IP）；`TCMode` 无目标用例显式 `TcpIp=""`（缺省已带预置
  IP）；方式切换用例改锁"出厂缺省 TCP"；`SlotBindingTests` 三例显式补
  `Mode="Serial"` 保原串口意图 + 缺键自愈用例改锁新缺省形态。
- 新锁：出厂缺省=现场预置（内存缺省与 ini 缺键自愈同款）+ TcpIp 空值
  自愈回预置。
- `dotnet build` 0 警 0 错，`dotnet test` **568/568 全绿**。

- 文档：`config.sample.ini`（程序内置缺省=样例同值 + TcpIp 清空不持久
  说明 + 样例去 DTU 凭据字样）、README、根 AGENTS（P3.3 待办 + 扫码语义
  ⑦⑨ + 导航表）、三份固化手册（客户手册键表/配置段改"出厂缺省已勾 TCP +
  预填现场值"口径）。现场部署目录 `D:\HuaJi\CureLine\config\config.ini`
  的 `TcpIp` 已手工修正为 169.254.173.207（程序配置窗保存或重启即生效）。

### 复盘补丁（同日复核，现场实锤）

- **现场复核**：用户拿通讯调试助手（TCP Client→169.254.173.207:8899）收码
  正常，但软件"胶囊=未启用 + 日志无提示"——根因是部署配置 `[Scanner]
  Enabled=0`（新构建覆盖部署时配置一并回到出厂缺省，程序设计上未启用不启
  线程、此前连一行日志都不记）。直起部署目录 exe 实测：`Enabled=1` 后 1 秒
  内连上 DTU，收码/绑定/重扫/超时全链路日志齐整。
- **静默启动修复**：启动装配（InitScanner）与保存热换的"不启动"分支补
  沿记一行跳过原因（`ScannerOptions.SkipReasonText` 唯一文案源——未启用/
  TCP 无目标/串口无目标三串，服务 `Start()` 拦截改用同源文案，删散写）；
  此后 Enabled=0 启动日志就有"扫码枪：未启用……跳过启动"可自助定位。
- 文档：AGENTS 扫码语义⑦、客户手册排障"未启用"行、内部手册扫码口径段
  同步补边沿日志说明。
- 新锁：`ScannerOptions_SkipReasonText_ByConfigState`（五位数状态全查）+
  VM 层启动日志断言（`MainVm_ScannerConfig_OnlyDevAndHotApplies` 扩展）。
  `dotnet build` 0 警 0 错，`dotnet test` **569/569 全绿**。

## V0.0.78（2026-11-07，固化程控：扫码枪通讯切换 TCP（DTU 透传）+ 配置窗双模式）

现场 DTU（Eport E10 型，串口转以太网）socket 已由遗留死 TCP-CLIENT
（169.254.254.96:8888）原位改配 **TCP-SERVER、本地端口 8899、Rout=uart、
maxAccept=3** 并落 NVRAM（SET+RELOAD 生效）；端到端实测上位机连入毫秒级收
4 条完整条码（条码文本+CR 结尾，零丢失）。原 UDP-CLIENT 推送可靠性差且
**断电后不会恢复（未落 NVRAM）**，弃用不再依赖。上位机同步把扫码枪接入从
"仅虚拟串口"扩成 Serial/Tcp 双模式，TCP 为现场现役口径。

### 配置模型（`ScannerOptions`，[Scanner] 节）

- 新增 4 键：`Mode`（Tcp/Serial，非法值安全侧回 Serial）、`TcpIp`（缺省空）、
  `TcpPort`（缺省 8899=现场 DTU 现值，越界回 8899）、`TriggerCommand`
  （**缺省空串=连上不发**；一发即中"自动连续读码枪不能收到指令"的现场红线）。
  Load/Save 同步四键；`Save` 落规范化值（`NormMode`/`NormTcpPort`）坏值当场治愈。
- `HasPortTarget` 改为**模式感知**：Tcp 方式看 `TcpIp` 非空、Serial 方式看
  `PortName`/`DeviceKeyword`；未配当前方式目标时不启动收码（与 Enabled=0 同级提示）。

### 服务选型（`ScannerBarcodeService`，子模块零改动直引）

- `Start()` 按 `NormMode` 分支：Tcp → `ScanConfig{Enabled, Mode="Tcp",
  IpAddress, Port, TriggerCommand=NormTriggerCommand}` + **复用 kaleidoscope
  `ScannerTcpService`**（BeginConnect 2s 强制超时/断线 3s 节流重连/TCP
  KeepAlive/连接失败日志 30s 节流/按行切分 CR-LF-CRLF，复用子模块 152 例回归
  零改动引用）；Serial → 原 `ScannerService` 串口链路原样保留。
- **触发指令红线**：TCP 模式的 `TriggerCommand` 必须显式取
  `ScannerOptions.NormTriggerCommand`——子模块 `ScanConfig` 缺省 "LON" 是
  基恩士 SR 口径，若漏覆盖会把 LON 经 DTU 写进枪串口（现场踩坑预防，注释与测试双锁）。未配目标/未启用文案与失败日志均按方式分文案。

### 配置窗（`ScannerConfigWindow` + VM）

- 左列加「连接方式」勾选框（`EditUseTcp` ↔ `Mode`），TCP/串口两参数区块
  按 `ShowSerialSection`/`ShowTcpSection` 互斥显隐（Visibility 缺省值写进
  Style Setter + DataTrigger 切换，守 XAML 触发器死区纪律；过时"这是虚拟
  串口不是 TCP"文案删除）。TCP 区块=目标 IP/端口/触发指令（含"留空=不发"
  红行提示）；`DebugLog` 收进串口区块（TCP 方式无 WMI 心跳机制）。
- 保存改**按方式分桶校验**：Tcp 方式校验 IP 非空/端口 1~65535/触发指令
  可空但不许嵌换行；Serial 方式沿用原五件套校验；会话超时两方式共用；
  非当前方式桶不拦错、原样落盘（切回方式保留上次配置）。串口定位预填
  （USB 关键字）加 `!EditUseTcp` 条件——TCP 机器不被灌无效串口参数；
  右列接线指引随方式换份（TCP 四步含 DTU 配置台）。保存热重建链不变。

### 主窗文案与状态

- 扫码胶囊"未配置"分支、"未连接"排查指引、"已连接"连接名按方式分文案
  （Tcp=检查网线与 DTU / Serial=检查转接线与 COM 口；连接名可为 "IP:端口"）；
  日志"配置已保存"去"串口"专名，装配/退出链注释同步中性化——装配合同
  （事件/生命周期锁/热重建）零变化。

- 测试：552→567（新增 `ScannerTcpTests` 15 例：TCP 四键往返/Mode 非法回
  Serial/端口越界回 8899/HasPortTarget 模式感知/TCP 建链配置断言含
  TriggerCommand 缺省空串/触发指令透传/无 TcpIp 不启动/非法 Mode 整链走
  串口/VM TCP 回显与往返/空 IP 拦/坏端口拦/嵌换行拦/TCP 方式不预填串口/
  方式切换显隐）；`SlotBindingTests` 假工厂既有用例（Mode 缺省 Serial）
  全兼容。`dotnet build` 0 警 0 错，`dotnet test` 567/567 全绿。
- 文档：`config.sample.ini` [Scanner] 节重写为 TCP 现役口径（预置
  `Enabled=1`+`Mode=Tcp`+`TcpIp=169.254.173.207`+`TcpPort=8899`，串口组键
  留作替代路径）；README/AGENTS 扫码语义①⑦⑨与 P3.3 待办同步双模式；
  kaleidoscope 子模块零改动（`ScanConfig` 能力本就覆盖 DTU 透传，缺省
  "LON" 暗坑收敛在宿主接线层）。
- 现场备注：DTU 改配前双页 socket 配置备份（`backup_socket_page1/2.json`、
  `E10_backup.xml`）在探针工程目录，可按需回滚；UDP socket 现值仅在
  运行时，断电即失——现场以 TCP 8899 为准。

## V0.0.77（2026-11-07，固化程控：扫码枪配置窗（dev 专属）+ 保存即热重启串口）

现场要求：扫码枪参数不再手翻 ini——程序①「设置 ▾」里给一个配置弹窗，
**只有 dev 账号登录后可见可进**（与点表配置同级；admin/operator/未登录
设置下拉里直接没有这一项）；保存即生效，不重启程序。同时按现场实况
（SH-5000-GHD 网口输出 + 网口转 USB 转接线→虚拟串口）预置好缺省值。

### 配置窗（`ScannerConfigWindow` + `ScannerConfigViewModel`）

- 入口：主窗「设置 ▾」→「扫码枪配置」，VM 门禁 `ShowScannerConfigItem`
  （`_currentRole == OperatorRole.Dev`）+ 命令入口 `Gate(Dev)` 双保险；
  菜单图标 `Geo.Scanner` 自绘（galaxy 无条码样例）。
- 左列：启用开关、固定 COM 口（`PortName`）/ 设备名关键字（`DeviceKeyword`
  二选一，前者优先）、【检测串口】枚举本机 COM 号（`SerialPort.GetPortNames`，
  唯一口自动回填，无口给转接线/驱动检查提示）、串口参数（波特率可手输）、
  `SessionTimeoutSeconds`、`DebugLog`；右列：现场接线四步、生效口径、
  配置文件实际路径。
- 保存校验与 `ScannerOptions.Norm*` 同口径：COM 号 `^COM\d+$`、波特率
  2400~921600、数据位 5~8、停止位 1/1.5/2、校验位五枚举、超时 5~600；
  **勾启用但两种串口定位都空**当场拦下并一次列全原因，不落盘。
- **现场预置**：`config.sample.ini` 的 `[Scanner]` 预置 `Enabled=1` +
  `DeviceKeyword=USB`（转接线虚拟串口设备名一般含 USB）；配置窗打开时
  "两种定位都空"（=从未配过枪，ini 自愈缺省形态）预填启用 + USB，**只预填
  不落盘**，点保存才确认——没接枪的调试机不会被静默启动串口。已配过定位
  （固定 COM 或关键字）的机器原样回显、不打扰；`ScannerOptions.Load` 缺省
  仍是 `Enabled=false` / 空关键字（无枪开发机/测试零串口尝试）。
- 停止位显示值 `1/1.5/2` ↔ ini 存储 `1/15/2`（沿用子模块约定）。

### 保存即热重启串口（不重启程序）

- 主窗 `ApplyScannerOptions()`：读盘 → 绑定簿 `Snapshot()` 带进新
  `SlotBindingSession`（在架绑定不丢；等待产品码阶段重置）→ UI 线程退订
  旧服务 → 后台 `lock(_scannerLifecycleGate)` 内"旧 `Dispose` → 新 `Start`"
  串行执行（串口独占 + 子模块 Dispose 最坏等心跳 3 秒，UI 零阻塞——铁律 2），
  完成后 `UiInvoke` 刷扫码胶囊/卡片。退出释放同锁，不抢串口。
- 主窗统一提示"扫码枪配置已保存并生效。"（与点表/策略窗同款）。

- 测试：543→552（`ScannerConfigTests` 8 例：回显映射/现场预置/保存往返/
  启用无定位拦下/坏值一次列全/已配置尊重现值/定位空给建议/检测串口；
  `MainVm_ScannerConfig_OnlyDevAndHotApplies` 锁三级门禁与热更新）。
  `dotnet build` 0 警 0 错，`dotnet test` 552/552 全绿。
- 文档：三份固化手册（操作员/客户技术工艺/内部）把"手改 ini"改为
  "设置→扫码枪配置（dev）优先、ini 兜底"；内部手册新增 `cs-scanner.png`
  配置窗截图（dev 专属图，客户向文档禁引用，`check_config.py` 已登记）；
  README/AGENTS/重构设计同步配置窗门禁与热重启语义。

## V0.0.76（2026-11-07，固化程控：扫码枪绑定库位/产品 + 策略窗时间单位切换修复）

现场要求：托盘入库前先扫库位码、再扫产品二维码，把产品与库位绑定；固化完
取件后绑定作废，下次入库必须重扫。用户口径：**未绑定只报警提示，不拦截
固化流程**；界面简洁易学，能合并的操作合并。顺带修用户实测的工艺策略窗
"时间单位选分却一直是时"的 bug。

### 扫码绑定库位/产品（P3.3）

- **扫码枪接入**：现场 SH-5000-GHD 为网口输出，经"网口转 USB 转接线"接入
  工控机——系统里是**虚拟串口**，上位机按串口读码（不是 TCP）。复用
  kaleidoscope 子模块 `Kaleidoscope.Services.ScannerService`（WMI 按设备名
  自动找口 + 3 秒心跳断连检测 + 静默重连），宿主封装
  `Core/Comms/ScannerBarcodeService`：日志桥接进主窗操作日志、Dispose 退订
  先于关串口、UI 线程零阻塞（Start/Dispose 均后台任务）。net8 补
  `System.IO.Ports` 8.0.0 包引用。
- **配置**：新增 ini `[Scanner]` 节（`ScannerOptions`）——`Enabled` 启用开关、
  `PortName` 固定 COM 口 / `DeviceKeyword` 设备名关键字自动找口（二选一，
  都空=不启动）、波特率/数据位/停止位/校验位、`SessionTimeoutSeconds`
  扫码超时（缺省 15 秒）、`DebugLog` 排障开关；`config.sample.ini` 同步。
  串口参数是低频配置，改 ini 后重启生效（与点表/策略不同）。
- **两段式扫码会话**（`Core/Curing/SlotBindingSession`）：等库位码（A01~J12）
  → 等产品码 → 绑定落盘 `config/slotbindings.json`（`SlotBindingStore`，
  重启不丢）→ 回等库位码。**扫库位码即清除该库位旧绑定并落盘**（客户口径：
  先清旧产品信息）；等产品码时扫到另一个库位码=切换待绑目标（扫错自救），
  同库位重扫=刷新超时计时；超时自动回"请扫库位码"；【取消】随时结束待绑；
  扫错码 3 秒浮层提示（保留原阶段）。
- **取件作废**：状态机 `TrayLeft` 边沿清除该库位绑定（落盘在 UiInvoke 内做，
  状态机锁内不做 IO），下次入库必须重新扫码。
- **未绑定报警（不拦截流程）**：`RefreshSlots` 每拍比对"托盘在架 + 无绑定"，
  统计条新增**扫码状态胶囊**（灰=未启用/未连接 · 绿=已连接待扫码 · 黄=已扫
  库位待产品码 · 红=有在架托盘未绑产品，带【取消】按钮）+ 卡片 foot 红字
  "未绑定"；日志只记边沿（新出现的未绑定写一行，绑上/托盘离开自动解除）。
- **卡片 foot 两行**（窄卡里产品码/未绑定不会被省略号挤成"…"）：第一行=
  状态彩点+层名（左）/ 托盘在·无（右），第二行=产品码整行（悬停全文，
  未绑定=红字完整可见）；顺手修托盘文本 Foreground 本地值压死 DataTrigger
  的问题（缺省色进 Style Setter）。
- **状态快照**：主窗状态卡新增"扫码枪"（启用/连接名）与"库位绑定"
  （已绑条数 + 当前待扫提示）两行。

### 策略窗时间单位切换修复

- 根因：`CuringPolicyWindow.OnWindowPreviewMouseDown` 对**任意**点击都执行
  `Keyboard.ClearFocus()`——ComboBox 下拉项在 Popup 独立视觉树里、隧道事件仍
  经过本窗口，清焦点让 ComboBox 立即收起下拉（`IsDropDownOpen` 变 false），
  下拉项收不到 MouseUp，选择落空（看起来"选分却一直是时"）。
- 修复：点击源沿视觉树爬不到本窗口（=点在 Popup/右键菜单里）时**豁免**
  清焦点，交给弹出层自己管焦点。时间单位/下拉框选择立即生效。

- 测试：524→543（新增 `SlotBindingTests` 19 例：绑定簿存取/自愈/脏记录、
  会话状态机全分支、扫码配置缺省与规范化、假 IScanner 事件转发）；
  `dotnet build` 0 警 0 错，`dotnet test` 543/543 全绿。

## V0.0.75（2026-11-07，固化程控：日志窗开窗即显示已有日志 + 策略窗 ToolTip 精简）

用户实测：程序启动后过一会点【日志】打开悬浮窗，左栏一片空白（标题条
"0 条"还和状态快照时间粘成"15:22:500 条"）。根因是 `LogWindowViewModel`
只订阅 `Written` 后续事件，**开窗前的日志（启动/连接/轮询）全部不进列表**
——不是"本来就没日志"，是漏显示。

- **`LocalLogService`**：新增进程内最近日志环形缓存（`Write` 同批维护，
  封顶 300 条，与程序② `MesLogger` 单机口径一致）+ `GetRecentLines()`
  快照 + `ClearRecentForTests()`（测试隔离）；落盘失败不影响缓存
  （日志窗仍能看到本进程日志）。
- **`LogWindowViewModel`**：构造时先取缓存快照预填（最新在上、封顶 200 条）
  再订阅——开窗立刻看到启动以来全部操作日志；跨重启的历史看状态卡给出的
  日志目录文件（缓存随退出清空，与程序②同口径）。
- **`LogWindow.xaml`**：标题条条数文本加左间距，避免时间与"0 条"粘成
  "15:22:500 条"的误读。
- **策略窗 ToolTip 精简**（用户拍板"不写之前版本样式，言简意赅"）：光栅带
  标志物/门控开关/信号类型（标题+常开常闭）/报警解除（标题+人工自动）
  全部收成一句话，删除"（V0.0.71 及以前行为）/缺省口径"等版本历史话术；
  参数条策略名/时间单位/断电续算/套用目标同步收紧。判定语义、ini 键与
  缺省值零改动。
- 测试：521→524（新增 `GetRecentLines_ReturnsWritten_NewestLast` /
  `GetRecentLines_Capped` / `LogWindowVm.Ctor_PrefillsRecentHistory_NewestOnTop`）；
  `dotnet build` 0 警 0 错，`dotnet test` 524/524 全绿。

## V0.0.74（2026-11-07，固化程控：策略窗光栅配置下移成"光栅控制带"+常开/常闭直选）

用户目检拍板：光栅门控/信号取反两个勾选框挤在参数条里，既和工艺时长混在
一起，又不直观（"取反"要现场换算一次）。要求把光栅配置移到库位画布下方、
做光栅标志物，一眼看出常开还是常闭、并能直接选是否开启门控。按"简洁易学、
能合并的合并"落地：

- **程序① 布局**：`CuringPolicyWindow.xaml` 参数条只留纯工艺项（策略名/
  全局时长/时间单位/断电续算）；原"报警复位"按钮也一并收进光栅配置（同属
  光栅报警规程）。新增画布下方**光栅控制带**（横跨右列）：
  ① 左端**光栅标志物**——两根立柱 + 三道光束的矢量图形，门控开=满亮度
  蓝光束、关=整体 35% 透明度，不读文字也能看出光栅用没用；
  ② **光栅门控**开关（ToggleButton 轨道滑块 + "已启用/已关闭"字样，按钮
  自身即状态显示；标注"随策略保存"，副文随开/关切换"两侧让空才计时" /
  "托盘到位即计时"）；
  ③ **信号类型**【常开｜常闭】分段按钮（选中档蓝底反白，两项同时可见）：
  常开＝被挡=ON 缺省；常闭＝被挡=OFF（现场常闭安全光栅）——替代原"光栅
  信号取反"勾选框，"取反"不再需要现场心算；
  ④ **报警解除**【人工｜自动】分段按钮：替代原单按钮点击切换（原来不点
  不知道当前档）。
- **VM**：`EditGrillGate` 增派生文案 `GrillGateSwitchText`/`GrillGateDetailText`
  （赋值即刷新）；新增 `IsGrillNormallyOpen`/`IsGrillNormallyClosed` 与
  `IsGrillManualReset`/`IsGrillAutoReset` 四枚双向属性（只写 true 分支，
  统一走私有写点）；`GrillSignalInverted` 收为只读查询门面、删除
  `GrillResetModeText` 与 `ToggleGrillResetModeCommand`（UI 不再有单按钮
  切换，改干净）。极性/复位真源仍是两个 Hub，落盘与广播语义零改动。
- **配置**：`[setting] GrillSignalPolarity` / `GrillAlarmResetMode` 键名与
  缺省值不变（现场 ini 无需迁移）。
- **测试**：520→521（新增 `PolicyVm_GrillGateText_FollowsSwitch` 锁开关文案；
  复位用例改走分段属性；极性用例补常开/常闭映射断言）；`dotnet build`
  0 警 0 错，`dotnet test` 521/521 全绿；DocShot 策略窗镜头设为门控开态
  （标志物点亮+开关"已启用"+副文门控口径，一屏展示三层信息）并重拍
  `cs-policy.png` 目检；客户技术工艺手册第 3/4 节同步新布局。

## V0.0.73（2026-11-07，固化程控：策略窗参数条去冗余单位文案）

用户目检反馈：参数条上"全局时长 [24] 时 单位：[时 ▾]"三处重复表达同一个
单位，页面显啰嗦。按"用户本来就能看懂"精简——**下拉框自身显示"时/分"即
足够**，删掉时长框后的单位后缀与"单位："标签。

- **程序①**：`CuringPolicyWindow.xaml` 参数条删除全局时长框后的
  `TimeUnitSuffix` 后缀文本与"　单位："标签，下拉保留（左侧留 18px 间距
  与时长框隔开）；浮层快速编辑框的"应用"后缀保留（那里是"输入框+单位+按钮"
  紧凑语境，删了反而看不出输入口径）。VM 语义零改动（`TimeUnitSuffix` 仍供
  浮层与卡片提示使用）。
- 测试：520/520 不变（纯 XAML 文案精简，无逻辑改动）；`dotnet build` 0 警 0 错。

## V0.0.72（2026-11-07，固化程控：光栅信号极性可配——现场"被挡=OFF"不改代码）

用户现场实测：安全光栅"未被挡=ON、被挡=OFF"（常闭输出），与代码原有
"被挡=ON"假设相反——门控/报警/复位会整体判反。用户要求做成勾选框配置：
**缺省保持现行"遮挡=ON"**（既有部署行为不漂移），现场勾"光栅信号取反"
即按实测口径运行；以后换项目/换光栅品牌只改配置不动代码。

- **Core**：新增 `GrillSignalPolarity{BlockedOn（缺省）/ BlockedOff}` +
  解析器（只认 "BlockedOff"，其余回 BlockedOn——缺省方向勿翻）。
  `SlotCuringMachine` 新增第 7 可选构造参 `Func<GrillSignalPolarity>?
  grillPolarityProvider`（null=恒 BlockedOn，升级零影响）；新增唯一解释口
  `IsBlocked(raw, polarity)`（null=不让），门控 `GrillClear`、计时中报警
  边沿、自动/人工复位、重启对齐复核、`GrillSideText` 日志全部改经它——
  移除"直判 ON=挡"的散写；provider 每拍现取，勾选热切下一拍生效。
- **程序①**：新增 `GrillSignalPolarityHub`（ini `[setting]
  GrillSignalPolarity` 缺省 BlockedOn、缺键/非法值自愈回 BlockedOn）；
  策略窗参数条加「光栅信号取反」勾选框（勾=BlockedOff），setter 走
  Hub.Change 落盘+广播，开窗回读盘上值；参数条 `StackPanel` 改
  `WrapPanel`（新增一项后 1280 宽一行放不下，自动换行防挤出右边界）。
  主窗状态机注入 `grillPolarityProvider`；演示 `MockPointTableBus` 加
  `GrillPolarityProvider`（程序①传 Hub 读点），勾取反后演示剧本电平同步
  反相，避免"演示里永远不报警/一直报警"。
- **config.sample.ini**：新增 `[setting] GrillSignalPolarity=BlockedOn`
  说明段（两档语义 + 现场怎么改）。
- 测试：520/520（基线 506 + 14）——解析器 Theory 7 组、BlockedOff 门控/
  报警自动复位/重启对齐/极性热切 4 例、现场极性全剧本 1 例（报警→拒绝
  复位→复位→到点→取件）、策略窗勾选落盘广播与开窗回显 2 例。
- 验证：`dotnet build` 0 警 0 错；`dotnet test` 520/520；DocShot 重拍
  `cs-policy.png`（勾选框入镜目检）。

## V0.0.71（2026-11-07，固化程控：光栅报警复位缺省改为"人工复位"）

用户拍板：复位模式仍是**全局操作规程**（策略窗一个开关，不随单条策略保存），
只把**缺省值由自动翻转为人工**——现场不动按钮就按"光栅让空不解除、操作员
逐库位确认"运行；需要旧行为时点一下切回自动（落盘记忆，重启不回弹）。

- **Core**：`GrillAlarmResetModeParser.Parse` 判定方向翻转——只认 "Auto"
  为自动，其余（"Manual"/null/空/拼错/他语言）一律回 Manual（缺省档），
  注释写明"勿按 V0.0.69 旧注释回改"；枚举注释 Auto 去"缺省"、Manual 标缺省。
  `SlotCuringMachine` 的 `resetModeProvider=null` 仍恒 Auto——那是 Core 独立
  使用/测试的 API 缺省，程序①现场缺省由宿主 Hub 决定（注释已写明，防误读
  成"程序缺省还是自动"）。
- **程序①**：`GrillAlarmResetModeHub.ReadIni` 缺省 `Manual`（缺键/非法值
  自愈回人工）；策略窗按钮 ToolTip 把"缺省"标注移到人工档、自动档去
  "现行为"字样；XAML FallbackValue 同步"人工复位"。
- **config.sample.ini**：`[setting] GrillAlarmResetMode=Manual` 说明段重写
  （Manual=缺省；键名勿改）。
- 测试：506/506（基线 499 + 解析器 Theory 7 组：null/空/Manual 大小写/
  Auto 大小写/垃圾值兜底人工；策略窗缺省回显与 ini 恢复用例同步改）。
- 验证：`dotnet build` 0 警 0 错；`dotnet test` 506/506。

## V0.0.70（2026-11-07，程序① UI 修复：策略窗"报警复位"按钮白卡上隐身）

用户实测反馈（V0.0.69 交付当天目检发现）：策略窗参数条"报警复位"切换按钮
**看不见也点不到**（"根本用不了"）。DocShot `cs-policy.png` 镜头复现实锤。

- **根因**：`GhostButton` 的 Light 三键（`Brush.GhostBg/Border/Fg` =
  半透明白底/半透明白框/纯白字）是**主窗深色品牌顶栏专用**——放策略窗
  白色卡片参数条上 = 白底白字白框**完美隐身**（按钮渲染/占位/命令热区全在，
  纯视觉不可辨；config.ini 现值 Auto 佐证用户始终没点中过）。
- **修复**：按钮样式换 `FreshButton`（浅底深字+悬停/按压态，与左列
  "添加策略"同款同键板，双主题同名键）；MinWidth=96 与命令/ToolTip 链零
  改动。补充纪律：**浅底窗体禁用 GhostButton**——它是深底专用幽灵键。
- **DocShot**：`SilentCureDialogs` 补 V0.0.69 给 `IDialogService` 新开的
  `ShowGrillAlarmReset`/`CloseGrillAlarmReset` 两桩（tests 侧 Fake 补了、
  harness 桩漏了——上次提交未跑 harness 编译，本次重拍镜头时暴露）。
- 验证：`dotnet build` 0 警 0 错；`dotnet test` 499/499（纯样式修正，
  基线不动）；DocShot 全 PASS，`cs-policy.png` 重拍目检按钮可见。

## V0.0.69（2026-11-07，固化程控：光栅报警新增"人工复位"模式 + 报警复位弹窗热更清单）

现场口径升级：自动复位（光栅让空即解除）之外，客户要求可切"人工复位"——
报警后**必须由操作员逐库位确认**才解除（红灯与蜂鸣保持到在人确认），防"手
拿开灯就灭、没人核实过现场"。确认口径：**固化计时全程不受影响**（延续
V0.0.63"计时不变，报警复位"）。

- **Core**：新增 `GrillAlarmResetMode{Auto, Manual}` + 解析器（非法值一律回
  Auto，宁可自动复位也不堆积报警）。`SlotCuringMachine` 构造新增第 5 可选参
  `Func<GrillAlarmResetMode>? resetModeProvider`（缺省 null=恒 Auto，升级零
  影响）：边沿 OFF 分派与 Pump 快照兜底复位双双 **Auto 门槛**——人工档让空
  不复位（边沿日志改说"人工复位模式待确认，红灯保持"，两侧读数带出；Pump
  兜底同样不复位）；**每拍现取 provider 热切**（策略窗按钮后下一拍生效，勿
  缓存）。新增 `ManualResetGrillAlarm(rack, level)`（唯一解除口：红灭黄复亮
  +蜂停+塔灯回绿，计时不动，幂等 false 安全）与 `GetAlarmSlots()`（报警清单
  快照，层→架升序，弹窗编排取数同源）。`SetGrillAlarm` 加 `manual` 参数——人工
  复位日志"人工复位确认（L=x R=x）"，现场对账一眼分清自动/人工。到点放行
  （绿灯接替）与取件离开路径人工档保留——报警只管"人能不能靠近"。
- **程序①**：`GrillAlarmResetModeHub`（仿 DurationUnit 中枢）——ini
  `[setting] GrillAlarmResetMode`（缺省 Auto、非法自愈、切换即落盘+广播）。
  新窗 `GrillAlarmResetWindow`（无边框自绘同族、右下角非模态单例）：标题条
  计数 + 库位行卡（Caption=客户库位编码"**A03 · 架1-层3**"，与主窗卡片标题
  同源）+ 逐行【解除报警】/【全部解除】+ 空态提示。编排收口
  `GrillAlarmResetCoordinator`（纯 VM 可测）：**清单差分热更（用户拍板：报警
  期间新库位加入窗开着就见、解除即删行，不重开窗）** + 弹窗决策小账本
  （首帧必弹/全解除收窗/用户 ✕ 后旧报警不连环重弹、出新库位才再弹）。复位
  请求经事件 → MainViewModel `Task.Run` 后台调状态机（写灯=网络 IO，铁律 2）
  → 完成即回刷清单不等 500ms 拍。策略窗参数条（断电续算旁）加"报警复位"
  切换钮（全局操作规程不入单条策略），开窗读 ini 回显。`RefreshSlots` 每拍
  喂 `GetAlarmSlots()`；主窗 Dispose 对称退订四事件+中枢广播并收窗。
- **config.sample.ini**：`[setting] GrillAlarmResetMode=Auto` 说明段（键名勿改）。
- 测试：499/499（基线 482 + 本次 17：状态机人工档 4 + 模拟剧本人工模式全
  流程 1 + Coordinator 剧本 8 + 策略窗/主窗接线 4——人工档"双保险不复位/热切
  即生效/幂等/计时不动/全剧本"全锁进回归）。

## V0.0.68（2026-11-06，固化程控："复位不了"排障增强——复位被拒原因落日志）

客户现场测四色塔灯/蜂鸣报警后反馈"复位也复位不了"。代码层复核：V0.0.64
根治后的复位链（边沿即时 × Pump 每秒快照兜底双保险）在模拟剧本黑盒锁定
全绿，状态机本身没有能锁死复位的漏洞；真机"不复位"只剩两类根因——
① 客户手拿开时本仓位**仍有另一侧光栅读 ON**（真挡着/接线绑位问题），复位
判定按客户口径"双侧全让空"被拒；② 现场跑的 exe 早于 V0.0.64（边沿复位
死链时代）。②靠版本核对，①的致命点是**此前程序对"拒绝复位"完全静默**——
现场只能看到"复位不了"，不知道是哪侧信号没让回空。

- **复位被拒可见化**（`SlotCuringMachine.OnPointChanged` 光栅 OFF 边沿
  分支 + 新增 `GrillSideText` 辅助）：报警态中该仓位光栅让空但判定被拒
  时，记边沿日志"架X层Y 光栅让空但另一侧仍挡（L=空 R=挡），复位暂缓、
  红灯保持"——两侧读数（挡/空/未绑"—"）直接进日志，现场一眼定位是哪
  侧信号问题。只在报警态该仓位的边沿发生（稀疏不刷屏）；**Pump 每秒
  兜底路径不带此日志**（每秒拍会刷屏，兜底仍在原逻辑静默复位）。
- **验收剧本加断言**（`GrillAlarmSimulationTests` 正剧本 t3"左让空右仍
  挡"）：锁 "复位暂缓" + "L=空 R=挡" 出现在日志。
- 定位建议（给现场）：拿 log 目录当日文件 grep"光栅"——只有"光栅被挡…
  报警"无复位行也无拒绝行 → 光栅让空边沿根本没到程序（查接线/版本）；
  有"复位暂缓…L=x R=x" → 信号侧问题，文本直接给答案；有"报警复位"行
  但灯不灭 → 写 DO 失败（塔灯位/掉线），IO 测试窗复测红灯钮。
- 测试：482/482（V0.0.67 基线 482 全量，剧本 t3 补"复位暂缓"断言，全绿）。

## V0.0.67（2026-11-06，固化程控：塔灯黄绿互换"待料=黄" + 卡牌报警显示修复）

用户两条现场反馈：① 没有来料在固化的情况下应显示**黄灯**（待料），
② 光栅报警主界面**卡牌上没显示出来**。

- **塔灯黄绿语义互换**（`RefreshMachineBeacon` 一处，聚合优先级 红 > 绿 > 黄）：
  - 原 V0.0.65 口径"忙碌=黄/空闲=绿"与用户现场语义相反——**有来料固化/等门控
    → 绿常亮（设备运转中）；全机无固化任务 → 黄常亮（待料待机，含全空/Done
    放行待取/取完——Done 不在"固化"内，同属待料）**；报警红+蜂鸣长鸣不变。
  - `IoPointRole.BeaconYellow/BeaconGreen` 枚举注释同步换语义。
- **卡牌报警显示修复（根因：快照缺报警标志）**：计时中光栅报警按客户口径
  "计时不变"，`SlotPhase` 仍是 `Curing`——`RackSlotViewModel.Refresh` 的
  `machineStatus is { Phase: Curing }` 精确分支恒先于红灯 DO 反推分支，
  卡牌报警**永远显示不出**（红灯 DO 反推只在状态机未涉足的仓位生效）。
  修复三件：① `SlotStatus` 加第 4 参 `AlarmGrill`（缺省 false，DocShot 演示
  帧等 3 参构造零改动）；② `GetStatus` 透传 `rt.AlarmGrill`；③ Refresh
  报警标志优先于 Curing 分支 `ApplyKind("Alarm", …)`（红卡+脉冲+胶囊"占用"，
  剩余分钟照传保完整，复位下一拍自愈回计时视图）+ `SlotStateText`"占用"；
  ④ `RefreshUnitText` 单位切换重拼同判标志，防报警态闪回"计时中"字面。
  卡内报警视觉（红底/红边/红光圈/胶囊/脉冲/副文"红灯 · 请检查"）V0.0.46
  起就有，XAML 本轮零改动——缺的只是把标志送进卡的数据线。
- 测试：482/482（V0.0.66 基线 481 + 本轮 1 例 `Kind_CuringAlarmGrill_
  ShowsAlarmCarryingMinutes`；塔灯三例断言黄绿对调更名
  `…RedPriorityThenGreenThenYellow`/`…_YellowOnFirstPump`，报警剧本 t4/t5
  与反剧本断言同口径——放行拍绿灯去重零写的断言按"稳态零网络写"契约改
  DoesNotContain）。

## V0.0.66（2026-11-06，固化程控：塔灯接入"一步到位"——单台模板带塔灯 + 旧点表 Load 自愈）

用户拍板（项目未上线，无兼容包袱）：把 V0.0.65 塔灯能力的两处"手工补行"
口径升级为全自动——**旧点表升级即用**，无须"批量生成"重刷或手工补五行。

- **旧点表 Load 自愈迁移**（推翻 V0.0.65"旧表不迁移"拍板）：
  `IoPointTableStore.EnsureBeaconFive(config)`——真源位号收口新增私有
  `AppendBeaconFive`（模板生成与自愈共用一套位号/口径），Load 成功即补光式
  自愈：全表**无任何机台级角色**时按自动档补宿主五件套（≥2 台挂第 2 台/
  单台挂唯一台，与 `BuildMachineTemplate` 图纸硬契约同源）；**补光式**语义
  两道闸：① 已有塔灯（成套或手工半套）→ 幂等不动；② 宿主块 1 DO 位 11~15
  被其它角色占用 → 放弃不补（防补出同位语义键撞车被校验拦保存、弄坏现场
  手工接线表）。**只补内存不落盘**（INI 自愈同款"读时回填"语义），点表窗
  保存时自然落盘；自愈动作进 `reasons` 供调用方记日志（"旧点表无机台总监
  塔灯，已自动补塔灯五件套"）。主窗 StartBus/点表窗打开/IO 测试窗三条
  路径全部经 Load——一处在源头，处处生效。
- **点表配置窗单台【生成缺省模板】带塔灯**：`GenerateTemplate` 显式传
  `withBeacon:true`（此前只有批量生成走自动档）——单台模板也一步到位带
  五件套（185 点），弹框文案同步"含机台总监塔灯 5 路（块 1 DO 位 11~15）"；
  **批量生成弹框文案正名**（V0.0.65 漏网）：原"每台共 18 点"与塔灯宿主台
  23 点不符，改为按台分述"第 2 台另带机台总监塔灯 5 路（23 点），其余台各
  18 点"（单台部署显示"塔灯五件套落在该台上"）。
- **页面无新增改动**（点表窗/IO 测试窗 V0.0.65 已同步：角色下拉走枚举动态
  生成、仓位列"机台"、专条 `BeaconRowVisible` 按点表驱动）——本轮补的是
  **数据侧能力**：旧表自愈后，点表窗立刻可见塔灯五行、IO 测试窗"机台总监"
  专条自动出现，无需任何手工操作。
- 测试：481/481（V0.0.65 基线 476 + 本轮 5 例：旧表两台挂第 2 台/单台挂
  唯一台/成套幂等与手工半套尊重现状/位被占放弃/端到端落盘旧表 Load 自愈
  带 reasons 断言与二次 Load 幂等）；`SaveThenLoad_RoundTrips` 断言转正为
  自愈验收路径（180→185），`PointTableVm_GenerateTemplate_*` 更名
  `Fills185BindingsWithBeacon` + 五件套位号断言，`SaveValid_WritesConfigFile`
  同步 185。

## V0.0.65（2026-11-05，固化程控：四色塔灯+蜂鸣——机台总监灯全机聚合）

现场新装"四色塔灯（红/黄/绿/蓝）+蜂鸣器"一套。用户拍板的现场口径：**全机
一台总监灯**（非每架一套，图纸画在第 2 台耦合器 DO 段位 11~15）；颜色
**红黄绿全跟随状态机**（蓝不写，现场自接）；蜂鸣=**报警长鸣，复位/放行/
取件即停**；已部署旧点表不做加载自愈迁移——现场升级重刷模板或手工补行
（程序侧旧表零影响）。

- **IoPointRole 五角色 + 机台级建模**：`BeaconRed/BeaconYellow/BeaconGreen/
  BeaconBlue/Buzzer`；`IoPointRoleInfo.IsMachineLevel()` 收敛"机台级"判定
  （文案"四色灯-红"等）；校验器强制机台级 Rack/Level 恒 0（"一套灯管全机，
  不挂架/层"，错挂仓位保存前拦）——跨设备同绑两套塔灯由既有全场语义查重
  闸拦下（"四色灯-红 重复绑定多个物理点"）。
- **缺省模板带塔灯**：`BuildDefaultTemplate` 加 `withBeacon` 参数——塔灯五件
  套落本设备第 1 块 DO 位 11~15（=图纸 Y103B~F，与三层仓位灯同块同帧，
  **扫描计划零分帧变化**，IoBusTests 锁定 20 帧/周期不变）；`BuildMachineTemplate`
  加 `beaconDeviceIndex` 参数（**-2=自动档缺省**：≥2 台按图纸硬契约挂第 2 台、
  单台部署挂唯一台；-1=不生成；显式序号越界当场抛）。批量生成/演示自愈走
  自动档——现场升级点一次"批量生成"即补上塔灯绑定并保存；`BuildDefaultTemplate`
  既有 10 处调用缺省不生成，行为零变化。
- **状态机全机聚合**：`SlotCuringMachine.RefreshMachineBeacon()`（仅 `_sync`
  锁内）扫 `_slots` 求聚合，优先级 **红 > 黄 > 绿**——任一仓位 AlarmGrill →
  红 + 蜂鸣长鸣；否则任一仓位 Curing/WaitingGate（等门控也算忙碌）→ 黄；
  否则绿常亮（设备就绪/放行/取完后）。**蓝灯不写**。挂点五处=每个可改变
  聚合态的转移收尾（StartCuring 尾 / 等门控分支 / OnTrayLeft 尾 /
  SetGrillAlarm 尾 / Pump 尾每拍兜住到点放行与自愈补写）；`EnsureLamp` 逐路
  去重——稳态零网络写；未绑定塔灯时 WritePoint 静默 false **零网络成本**
  （真机/Mock/测试桩三总线同口径）。报警边沿与复位边沿的塔灯跟随在
  GrillAlarmSimulationTests 两剧本内逐步锁定。
- **IO 通讯测试窗"机台总监"专条**：机台级点不属于任何仓位卡（`Rack>0`
  过滤口径原样保留），窗口网格上方新增一排灯钮（DO 钮模板提取为
  `DoPointBtnTemplate` 资源，仓位卡与专条共用）；塔灯通道注册进 `_points`
  ——刷灯/全部关闭/一键遍历零特判全通用，现场验收塔灯/蜂鸣接线点它即可；
  点表无塔灯时专条隐藏，零视觉变化。
- 点表配置窗"仓位"列：机台级绑定显示"机台"（"—"仍是 Reserved 专属占位）。
- 测试：476/476（467 基线 + 本轮 9 例：模板塔灯参数与校验 5 例、状态机聚合
  3 例（多仓位交叉优先级/等门控/空态首拍）、IO 测试窗专条 1 例）。

## V0.0.64（2026-11-05，固化程控：光栅报警复位真机失效根治 + 总线边沿时序契约）

V0.0.63 复位逻辑代码审查复查发现真机时序隐患：复位判定 = "OFF 边沿事件 ×
快照双让空"双确认，而两条真实总线（`ModbusPointTableBus` 真机 +
`MockPointTableBus` 演示）边沿都在**快照替换前一拍**逐位发出——OFF 边沿处理时
`GrillClear` 读到的快照里本侧必然还是旧值 ON，复位判定恒 false。真机上报警
红灯实际只能靠到点放行/取件/重启才能灭，复位链形同虚设；而测试桩
`ScriptedPointBus.SetInput` 恰好是"先快照后边沿"（与真实总线相反），
测试全绿掩盖了问题。本次根治 + 兜底双管：

- **总线轮询契约（根治）**：`ModbusPointTableBus.PollOnce` 扫描期间只攒集
  变化点（`StoreBit` 不再直接发事件），整拍扫描完**先替换快照、再统一发边沿**；
  `MockPointTableBus.RebuildSnapshot` 同款顺序。从此订阅方在边沿处理时查
  `LatestSnapshot` 必能看到本边沿的新值——状态机的门控放行边沿路径与报警
  复位边沿路径从"判定必失败、全靠 Pump 兜底"变成真正生效。IoBusTests 锁
  契约（`MockBus_EdgeHandler_SeesSnapshotContainingEdgeValue`：每条边沿时刻
  快照值必等于事件值）。
- **Pump 快照兜底复位（双保险）**：Curing 分支新增 `AlarmGrill 且快照双让空
  → 立即复位`（与既有 WaitingGate 兜底开计时同构）——边沿错过（让空与其他
  变化同拍/掉线期间）时最迟 1 秒复位，红灯不再挂到到点取件。补红灯灭的自愈
  也进稳态补写巡回（复位写灯失败的残留红灯下拍兜住）。SlotCuringMachineTests
  新增 2 例（兜底复位 + 稳态零网络写锁定）。
- **模拟耦合器输入信号全链路剧本（用户拍板：IO 耦合器输入信号假定正常，
  报警复位逻辑用 Mock 输入信号过真现场时序验证）**：`GrillAlarmSimulationTests`
  正剧本按一台耦合器一路仓位的真实 DI 时序（托盘到位 → 双光栅先后挡 → 先后
  让空 → 边沿即时复位 → 原计划到点放行 → 取件清场）逐步断言灯写/日志/相位；
  反剧本"人手一直没退"锁"到点放行绿灯接替红灯"。断言全黑盒（灯写+日志+相位），
  状态机改动不受剧本形态束缚。
- **计时语义不动**：客户口径"计时不变，报警复位就可以"原样——复位/兜底
  均不碰 `StartedAt`，唯一打断计时的仍是托盘离开。
- 改口含头注释：状态机类头"光栅两用②"、OnPointChanged 光栅分支注释、
  AGENTS.md"状态机语义五键⑤"同步。
- 测试：467/467（454 基线 + V0.0.63 光栅 8 例 + 本轮 3 例 + 现场剧本 2 例，
  全绿）。

## V0.0.63（2026-11-05，固化程控：计时中光栅报警+复位——客户口径收口）

客户确认："中途光栅信号 ON（人手伸入）的情况，固化计时不需要变化，
报警复位就可以。"——计时不受限口径状态机第一版即按此实现（光栅边沿
只在门控等待相位消费），但"报警复位"链路整条缺失，本次补上。

- **新增 `SlotCuringMachine.SetGrillAlarm`（报警收口，仅 Curing 相位）**：
  - 亮起：计时中光栅 ON → **红灯独亮**（黄绿让位，"红=禁止靠近"现场
    语义）+ 边沿日志"光栅被挡（人手伸入），报警（红灯），计时继续"；
  - 复位：光栅让空 → 红灯灭、**黄灯复亮** + 边沿日志"光栅让空，报警复位
    （红灯灭），计时继续"——**复位带 `GrillClear` 全检**（与门控放行同源）：
    一侧让空另一侧仍挡=人手还在架区，不复位不留"灯灭了人还在"的错态；
    `AlarmGrill` 态位比对短路——重复 ON/OFF 边沿不重写灯不刷日志（铁律 4）。
- **计时口径零变化**（客户"固化计时不需要变化"）：报警亮复位都不动
  `StartedAt`——唯一能打断计时的仍是托盘离开（取件作废）；到点放行
  不受报警影响，人手还在架内时绿灯接替红灯（日志带"报警随放行解除"）。
- **不报警的相位**：WaitingGate（本来就在等门控）、Done（取件伸入是
  正常动作）——红灯只在"计时中+人手在架内"亮。
- **自愈与恢复**：报警态每拍 Pump 补写（与黄灯补写同性质）；报警态不
  落盘（`curingstate.json` 不加字段）——重启对齐/断电续算恢复按当前
  光栅快照重判（人手仍在架内则重新进报警态）；恢复路径顺带补写红灯
  false 防断电前寄存器残留；取件路径（OnTrayLeft）红灯随取件一并灭。
- **UI 零改动**：主窗卡片"占用报警"胶囊本就按红灯 DO 反推
  （`red == true → ApplyKind("Alarm")`），状态机写红灯后 500ms 下一拍
  自动联动；"计时中"相位卡仍以状态机为准（报警不抢相位显示）。
- 测试：`SlotCuringMachineTests` 新增 8 例（报警亮/复位+去重/双光栅部分
  让空不复位/到点解除/取件解除/等待与取件不误报/重启对齐报警/断电续算
  重报），462 全绿。

## V0.0.62（2026-11-05，软件授权：真源收口 kaleidoscope 子模块）

宿主 `Core/Security` 自研的授权三件套（`LicenseGate`/`LicenseCodec`/
`MachineFingerprint`）与已沉淀到 kaleidoscope 的 `Kaleidoscope.Security`
模块（HJVision 同源通用化，V1.x 起子模块资产）形成两份同语义维护线——
用户拍板**真源收口子模块，宿主删散装实现**（铁律 9 无兼容包袱），宿主侧
只留一层接线。

- **删除宿主三件**：`Core/Security/LicenseGate.cs`（门禁 843 行）、
  `LicenseCodec.cs`（编解码）、`MachineFingerprint.cs`（四因子指纹）——
  子模块同语义实现逐字节等价（指纹口径/raw 串与公钥串两边同值，同机指纹
  不变、已签码继续有效），直迁成本为零。
- **新增 `src/CureLine.Core/Security/LicenseHost.cs`（宿主唯一接线层）**：
  `Setup()` 幂等注入四覆盖点（产品 ID=0x434C / 注册表根
  `Software\CureLine\License` / 演示桥=现读 `[setting] Simulate` /
  SQLite 水位桥=`SqliteHelper` app_meta 同键 `LicenseWaterMark`）+ 顶栏/
  激活窗文案转发（保留本项目 UI 口径）+ `StateChanged` 边沿事件（子模块
  无事件，`Refresh` 前后差分产生）+ `TryActivate`（era 挑战收口，落盘
  成功后补发宿主边沿）。业务层只调 `LicenseHost`，勿直碰子模块静态类。
- **消费点改造**：两程序 `App.OnStartup`（`Setup→Refresh→门禁`，巡检
  定时器无参化）；两主窗 VM 订阅改 `LicenseHost.StateChanged`；激活窗
  VM 构造去 gate 参数；两 DialogService；签发工具改引
  `Kaleidoscope.dll`（删 Compile Include LicenseCodec.cs 链接方式，
  csproj 补 Reference；`--generate`/`--issue` CLI 与 GUI 行为不变）。
- **行为变化三件**：
  ① 授权记录落盘从 `config.ini [License]` 段改为 **exe 同目录
     `MainSetting\LicenseState.ini`**（kaleidoscope 缺省自管；
     `config.sample.ini [License]` 段删除留指引，`.gitignore` 补
     `MainSetting/`）；
  ② 挑战值从"每次开窗随机"改为 **era 口径（30 天档确定性派生）**——
     档内设备码/挑战恒定：激活窗重开、激活后换码切换（限期↔永久）
     **免重签**；跨档自动滚动、旧码作废重新抄设备码送签（防重放保持）；
  ③ 开发兜底环境变量键 `CURELINE_DEVLICENSE` → **`KX_DEV_LICENSE`**
     （子模块通用命名，仅 Debug 二进制存在）。
- **水位三存储无缝衔接**：状态文件 `WaterMark` 键 + 注册表
  `HKCU\Software\CureLine\License` + SQLite `app_meta` 键
  `LicenseWaterMark`——与收口前同表同键同物理位置，已激活机器升级
  零感知（运行时验证点在 SQLite 桥——宿主把 `SqliteHelper.GetMeta/
  SetMeta` 桥进 `LicenseBridges`）。
- **测试重写（459 → 454，全绿）**：删注入类语义用例 21 例（假指纹/
  假时钟/临时密钥验签——子模块 `LicenseGate` 是静态类无注入点）；重写
  13 例（编解码/设备码纯函数直迁、era 挑战档内恒定、门禁沙箱三件：状态
  文件笔沙箱 + 注册表测试键 + env 关兜底、激活窗 VM 编排）；补真私钥
  激活链 3 例（永久落盘重启恢复、换码永久→限期热更、HJVision 码产品
  隔离拒绝——依赖 `tools/LicenseIssuer/LicenseSignKey.dat`，缺失环境
  自动跳过，语义锁 kaleidoscope 回归探针 152 例）。
- **冒烟验证（本机实测通过）**：演示模式真链（`Simulate=1` 起 exe——
  顶栏"授权：演示" + 左上角"演示模式（已连）" + Mock 流转正常，不弹
  激活窗）；签发工具命令行真私钥签发（`--issue` exit 0，激活码不落
  对话/文档）。Debug 构建 0 警告 0 错误。
- 文档同步：README 授权节重写（真源/era/记录位置/KX_DEV_LICENSE）、
  AGENTS 授权语义节/导航表/铁律 6-7/构建命令注释。

## V0.0.61（2026-11-05，显示单位：操作日志时长文案跟随时/分口径）

现场反馈（客户测试固化计时日志"开始固化计时 1440 分钟"）：策略窗已把时间
单位切小时，界面卡片/统计/顶栏都换"24小时"了，唯独操作日志还打"X 分钟"，
两套口径看着割裂。

- **日志时长文本跟随显示单位**：`SlotCuringMachine` 照 `clock`/`log` 既有
  注入模式新增 `durationText`（`Func<int,string>?`，可选、缺省 null="X 分钟"
  老口径）；宿主 `MainViewModel` 注入 `DurationUnit.LogText`——单位切小时
  后开计时/到点放行/策略热更/断电续算恢复等全部时长文案换算为"24小时 /
  1小时28分 / 47分"（与卡片同源的智能省略零段），分钟口径保持"X 分钟"
  老字样（历史日志观感零变化）。Core 不背显示单位静态（同"文本拼装收
  UI 层"分层约定：格式化真源在程序① `DurationUnit.LogText` 纯函数，
  状态机后台线程逐条调用零线程问题；日志为边沿即时文本，历史行不重打）。
- 文档同步：README 策略窗段 + AGENTS 时间单位语义⑥a。测试 459/459 全绿
  （456 基线 +3：LogText 两口径锁定、状态机缺省口径逐字锁定 + 注入通道，
  Debug 构建 0 警告 0 错误）。

## V0.0.60（2026-11-05，授权：换码热更切换 + Debug 构建开发自动授权）

两件同源痛点：① 用户反馈"永久码激活后再输期限码弹窗报错"——排查结论是
Gate/签发工具均无"已激活拒绝重激活"拦截，真实拦截点在防重放（激活窗重开
即换新挑战值，拿旧设备码签的码被拦"设备码已刷新"），且激活窗引导文案没把
"已激活也能换码"写明白；② 平常开发编译验证功能要反复真码激活，太繁琐。

- **换码切换（热更，双向）**：`TryActivate` 允许覆盖现有授权本就是现成行为
  （码合法性校验通过即落盘覆盖 + `Refresh` 即刻生效），本轮正式化为口径 +
  文案：激活窗 Permanent/Trial 分支引导"粘贴新激活码切换授权类型（限期↔
  永久均可，立即生效，无需重启）"；永久→限期降级、限期→永久升级均通，换码
  后水位不误伤试用到期判定（LicenseTests 三用例锁定：降级/升级/降级后按时
  到期）。旧设备码签的码被拦维持不动——防重放是根基，换码须用窗口当次显示
  的设备码重新签发（文案已写明）。
- **顶栏授权状态热更闭环**：两程序主窗 VM 订阅 `LicenseGate.Default.
  StateChanged`——激活成功/换码切换/巡检到期边沿即时刷新顶栏文案并记操作
  日志一行（铁律 4 只记边沿；StateChanged 调用线程=UI 线程，直接赋值无需
  封送；程序① Dispose 对称退订，程序② VM 与进程同生死无需退订）。此前只
  在关激活窗的 finally 里刷一次，其余场景顶栏状态滞后。
- **开发自动授权（仅 Debug 二进制存在）**：`LicenseGate` 新增 `#if DEBUG`
  区段（`DevLicenseDays=90` + `ApplyDevLicenseIfUnlicensed`，挂 `Refresh`
  尾部 finally）：生产单例真实判定坏态（未激活/过期/指纹不符）且非演示 →
  注入 90 天内存态试用授权，开发机免输激活码；每次 Refresh 以"今天+90 天"
  重算（开发场景永不过期），**不落盘**（不写 ini/注册表/SQLite 水位——防
  回拨三存储基线零污染）。真码有效（Trial/Permanent）时不动、演示模式不
  覆盖、只认 Default 单例（单测实例经 ReferenceEquals 判定零影响，测试
  口径与 Release 一致）。逃生口：环境变量 `CURELINE_DEVLICENSE=off`
  （0/false 同义）恢复真实判定——该开关同样只存在于 Debug 二进制。
  **发布必须 Release 编译**（`-c Release`）：客户版二进制整段剔除，反编译
  无后门；Debug exe 本机开发用、禁止外发（90 天上限自带兜底）。
- 文档同步：README 授权段（换码切换/开发自动授权两条）+ AGENTS 授权语义
  ⑨⑩。测试 456/456 全绿（Debug/Release 双构建 0 警告 0 错误）。

## V0.0.59（2026-11-04，策略窗：非输入框区域点击一律失焦）

用户拍板："这两个输入框（策略名/全局时长）的焦点丢失逻辑改下，只要不是
点击输入框的区域，都失去焦点。"

- **窗口级焦点口径**（`CuringPolicyWindow`）：WPF 缺省只把焦点转给
  "下一个可聚焦控件"，点参数条空白/画布/图例卡等不可聚焦区域时输入框
  一直带光标（回车仍落在输入框）。现于窗口根挂 `PreviewMouseDown`
  （隧道事件，最先于一切命中处理）：命中链上有 TextBox（策略名/全局时长/
  每层覆盖/浮层时长框）不干预即正常聚焦；其余区域一律
  `Keyboard.ClearFocus`——可聚焦控件（按钮/复选/下拉/列表项）随后会在
  自己的 MouseDown 处理里把焦点抢回（tunnel 先于 bubble，互不冲突），
  不可聚焦区域则输入框彻底失焦。不设 `e.Handled`，画布点选/框选/标题条
  拖动/右键菜单等既有逻辑零影响。
- **补记（同日二轮）：失焦即带出编辑区新值刷画布**。用户实测发现点别处后
  画布格子仍显旧值：根因是 `Keyboard.ClearFocus` 只清键盘焦点、逻辑焦点
  不动，TextBox 绑定的 LostFocus 类处理（推源）不触发——"全局时长"新值
  滞留输入框，`EditGlobalMinutes` 的 setter（内含 `RebuildPreview`）没被
  唤醒。修复：清焦点前对当前焦点 TextBox 的 `Text` 绑定补一发
  `UpdateSource`（改动落在 `CuringPolicyWindow.OnWindowPreviewMouseDown`
  一处，对全部数值输入框一次修补）。行为口径：**输入中途画布保持稳定**
  （缺省失焦推源节奏不变），**点击别处即按新值重建画布展示**（纯内存，
  不落盘不激活——存盘仍只有【激活并生效】/【仅保存】/【套用】三条链）。
  离屏真窗探针（直启 `CuringPolicyWindow` 驱动真绑定）四场景实测：键入
  中途/点其它输入框/点画布/点策略名框，画布均按预期刷新。

## V0.0.58（2026-11-04，策略参数热更收口：在制单向上调 + 顶栏全局时长 + 空闲卡计划预览）

回应用户"改了全局时长为 24 小时主界面没更新是做不到热更吗"：排查结论是
**激活参数本来就热更**（`GetActivePolicy` 每次托盘到位现取，新到位的仓位立
即按新时长计时），用户看不到变化有二：① 进行中（Curing）的仓位按开计时那
一刻锁定的时长走完——工艺红线"宁可重计也不放行没固化够的货"决定了在制
**调小不能立即生效**（等于自动放行未固化货）；② 界面零反馈——顶栏只有策
略名没有时长、空闲卡不显示计划值，改完像"没生效"。本轮把反馈补全。

- **在制单向热更（只延不缩）**：`SlotCuringMachine.ApplyPolicyHotChange()`——
  宿主在策略装载后收口调（`MainViewModel.LoadPolicyBook`，策略窗保存返回即
  触发）：锁内遍历 Curing 仓位，当前策略 `ResolveMinutes`（三级：仓位>层>
  全局）比锁定值**大**才延长（边沿日志"策略热更：在制固化时长 X 分钟延长为
  Y 分钟"），**调小一律不动**；延长后同步 `PersistState()` 重写
  `curingstate.json`（断电恢复按延长后的时长续算）。WaitingGate/Done/Idle
  不参与——Gate 没开计时（开计时那一刻现取新策略）、Done 已放行。
- **顶栏全局时长**：`PolicyText` 由"策略：自定义"升级为
  "策略：自定义 · 全局120分"——随显示单位时/分换口径（`DurationUnit.Text`，
  单位切换广播链 `OnDisplayUnitChanged` 同步重拼）。改全局时长顶栏立见变化。
- **空闲卡计划预览**：空闲（Idle）卡状态词下新增灰色小字"计划 120 分"
  （激活策略三级解析值，每 500ms 拍现取——热更后下一拍立见；单位切换经
  `RefreshUnitText` 缓存重拼）；非空闲态（托盘在架/灯在亮/未配置）不出现
  （XAML `Kind=Idle` 触发器控显隐，缺省 Collapsed 进 Setter）；策略未知时
  显示"计划 —"占位。完成"空闲能看计划、在制能看进度"的时长信息闭环。
- **测试 +6**（453/453）：状态机热更 4 例（延长生效且旧到点被顶掉、调小
  不动防提前放行、延长同步落盘、Done/Gate 不参与且 Gate 开计时现取新值）；
  卡片计划预览 1 例（仅 Idle 有值、单位重拼、非空闲清空、"计划 —"占位）；
  顶栏全局时长 1 例（分钟/小时双口径）。
- **DocShot**：cs-main-idle/cs-main-flow 重拍核实——空闲卡计划行与顶栏
  "全局120分"入画，计时中卡零变化。

## V0.0.57（2026-11-04，策略窗：自定义恒显 + 套用目标可选 + 开窗即显生效策略）

用户拍板三条：① 默认的"自定义"策略必须**永远显示在策略库列表**（此前它能被
删除——删掉后列表就没了，且激活名悬挂）；② 预置模板【套用】不再只能落到
"自定义"，**可选目标**——自定义或用户自建的任意策略；③ 打开工艺策略页面
时**默认显示当前生效在用的策略**（一眼看出"现在跑的是哪条"）。

- **「自定义」恒存在**：删除一律拦（弹提示给出路：【＋添加策略】新建）；载
  入库缺它时**自愈补回**（缺省 120 分钟插队首=与 `BuildDefaultBook` 同口径，
  只补内存、保存时自然落盘，幂等不覆盖用户参数）。它是预置模板的缺省落点、
  激活名失效时 `ResolveActive` 的程控兜底，永不悬空。
- **套用目标可选**：选中预置策略时底部出现"套用目标"下拉（名单=全部非预置
  策略：「自定义」+用户自建，缺省选「自定义」=旧口径）+【套用所选模板（保存
  并激活）】——编辑内容**整体替换**写入所选目标并**激活该目标**；目标被删/
  失效时兜底回「自定义」，套用永远指向存在的策略。名单/选中由
  `SyncApplyTargets` 在载入/增删/保存/套用后重算。命令更名
  `ApplyToCustomCommand`→`ApplyTemplateCommand`（旧写死目标的链路同批删净）。
- **开窗即显生效策略**：既有的"缺省选中 `ResolveActive()`"保持；新增列表项
  **"生效中"徽标**——本项策略名 == `ActiveName`（VM INPC 属性）时亮蓝标，
  比对走新增 `StringEqualsConverter`（IMultiValueConverter：DataTrigger 的
  Condition 只认静态值，两段动态绑定互比必须经转换器；Core 模型不背 UI 态）。
- **改名跟随**（顺手修的悬挂坑）：仅保存被改名的策略恰是当前生效策略时，
  激活名同步换成新名——否则激活名指向已不存在的旧名，重启 `ResolveActive`
  兜底回队首（自愈的缺省「自定义」120 分），现场生效时长会凭空跳变。
- **文案口径统一**：预置拦截/删除提示改指【套用所选模板】（原"激活只认
  自定义"口径随多目标放开作废——非预置策略本就可自由激活，`SaveCore` 拦句
  只有"预置不能直接激活"仍成立）。
- **测试净 +5**（447/447）：4 个套用用例随命令改造（缺省目标=自定义）；
  新增自愈补回、自愈后套用照常、套到用户自建策略、目标名单滚动/兜底、「自
  定义」防删、改名跟随激活名共 6 例；`LoadFromDisk_SelectsActivePolicy`
  断言更新（书缺「自定义」时自愈入列）。
- **DocShot**：cs-policy 镜头改演示预置选中态——套用目标下拉 +「自定义」行
  生效中徽标一屏看全；静默桩补 V0.0.54 `ShowLicenseActivation` 接口（欠账）。

## V0.0.56（2026-11-04，策略窗时间单位：删秒档 + 主窗时长字面同步）

用户拍板两条：① 没有"秒级"的固化工艺，策略窗单位只留 **时/分**；② 策略窗
切了小时，主窗不能再显示"多少分"——时长字面必须同拍换（此前两窗各显示各的）。

- **秒档删除**：`PolicyTimeUnit` 枚举收成 Hours/Minutes（下拉/换算/图例/
  ToolTip 全清"秒"分支）。ini 存量值 `Seconds` 不在新枚举内，开机自愈回
  Minutes（与 PointBitStyle 同款；无兼容包袱）。
- **单位中枢 DurationUnit**：新建 `src/CureStation/ViewModels/DurationUnit.cs`——
  两窗共享的静态真源：`Change()`（策略窗唯一入口）= 落盘 config.ini
  `[setting] PolicyTimeUnit` 记忆 + 广播 `Changed`；`Text/BigText/Suffix`
  三个纯函数决定"分钟用文字怎么说"。策略窗开窗走 `LoadFromIni()` 重读
  （以盘上为准）。
- **主窗同步（不等 500ms 拍）**：MainViewModel 订阅 `Changed` → 全部卡片
  `RefreshUnitText()`（数值/进度不动、只换字面；状态词"剩X"用最近一拍
  Curing 快照缓存重拼）+ 统计条"⚡码·剩X"重拼。卡片大数字/副文改绑
  `RemainNum1/RemainUnit1/RemainNum2/RemainUnit2/RemainHasTail`/
  `TotalDisplay` 六个派生文本。
- **小时口径**（用户拍板"智能省略零段"）：2 小时→"2小时"、1.5 小时→
  "1小时28分"、不足 1 小时→"47分"（0 段省略）；0 兜底"0分"。
- **文本拼装上移收口**（随单位走 UI，Core 恒为分钟数据）：删 Core
  `SlotStatus.StateText`（唯一消费者=卡片状态行，改由 RackSlotViewModel 缓存
  快照自拼）；`SlotStatistics.NextClose` 改返最小项 `SlotStatItem?`（不再
  内嵌"⚡…分"拼串，文本在主 VM 拼）。
- **测试净 +5**（442/442）：删秒取整用例；单位切换/记忆用例改双档（含旧版
  `Seconds` 自愈回归）；新增 DurationUnit 格式表、Change 落盘广播、卡片两
  口径文本、主窗开窗联动共 6 例；TestScope 增单位快照/重读/恢复隔离。
- **二轮（同日用户反馈）：小时口径大数字单位字缩小**——"X小时Y分"不再
  整串 26 号：数字段 26 号（`ExtraBold` 不变），单位字"小时/分"一律 11 号
  `Medium`（与分钟模式"分"后缀完全同规格）。实现：`DurationUnit.BigText/
  Suffix` 换成 `SplitBig`（数字/单位字交替四段，第二段组仅 >1 小时有值，
  空段空串）；卡内第二段组由 `RemainHasTail` 显隐（缺省 Collapsed 写死
  Setter，触发死区口诀）。分钟口径视觉与旧版完全一致（"47"+"分"）。
- **三轮（同日用户反馈）：窄卡显示不全 → 等比缩放**——窗口变窄、卡片均分
  变窄时"XX小时XX分"整行可能超出卡宽被裁。大数字行与副文行各外包
  `Viewbox`（`Stretch=Uniform` + `StretchDirection=DownOnly` 只缩不放）：
  宽度够时保持原字号原样，不够时整行等比缩到正好放下（数字与单位字的
  层次/间距同比保持）；纯 View 层改动，VM/测试零感知。

## V0.0.55（2026-11-04，策略窗：画布全选应用升格为改全局）

修复策略窗"全局时长不同步"（用户实测反馈）：画布框选全部格子统一应用时长后，
标题栏"全局时长"框还停在旧值——逐格覆盖行把值全盖住，全局框与画布数字对不上。

- **全选应用=改全局**（`CuringPolicyViewModel.ApplySelection`）：选中格铺满
  画布（架×层一个不少）时，【应用】不再铺 30 条冗余仓位覆盖行，而是升格为
  设全局时长——同步编辑区全局框 + 清空全部仓位/层覆盖行，数据归一为
  "一个全局值"（画布格子回四档色、特殊蓝退场，运行结果与全量覆盖完全等价）。
  非全选照旧写仓位覆盖行、全局不动（三级覆盖语义不变）。
- **测试 +3**（437/437）：全选升格归一（含层覆盖/手填行清空）、小时单位下
  全局框显示口径同步（"24"时=1440 分）、部分选择永不触碰全局。

## V0.0.54（2026-11-04，软件授权体系：ECDsa 激活码 + 产品隔离）

补齐"软件本身能不能跑"的授权层（与 HSL 通讯组件授权无关）。采用 ECDsa P-256
非对称签名：厂商持私钥签发、程序内置公钥验签，反编译只能拿到公钥，无法离线
伪造激活码。激活码 payload 保留位 `[14..15]` 写产品 ID，本产品为 CureLine
（`0x434C`）——其它产品的激活码（产品 ID 不同）在本程序被明确拒绝；设备码
前缀 `CURE`。

- **Core 授权三件套**（新增 `src/CureLine.Core/Security/`）：
  `LicenseCodec`（设备码/激活码编解码 + Crockford Base32 + 验签单一
  事实源）、`MachineFingerprint`（MachineGuid + 主板/磁盘/CPU 四因子 SHA256
  前 4 字节）、`LicenseGate`（五态判定/激活落盘/产品隔离/挑战值防重放/
  三存储防回拨；可测实例类 + `Default` 生产单例）。
- **五态与门禁**：未激活 / 试用 / 永久 / 已过期 / 指纹不符；全工程放行判据
  只走 `LicenseGate.IsProductionAllowed()`。演示模式 `[setting] Simulate=1`
  免激活放行（仅联调，不得用于生产）。
- **防回拨**：水位三存储（ini `[License]/WaterMark` + `HKCU\Software\CureLine\
  License` + SQLite `app_meta` 表）取最大值，再与构建日期/exe 文件时间取大做
  下限；本地时间早于水位超过 1 小时容差判定回拨（试用按过期处理，永久留痕）。
  单点删改挡不住回拨，三处全删还有 exe 时间戳兜底。
- **启动门禁 + 运行期巡检**：两程序 `App.OnStartup` 先 `Refresh`，未授权弹
  激活窗，关闭仍未授权则退出；启动期 `ShutdownMode=OnExplicitShutdown`，主窗
  建好后恢复 `OnLastWindowClose`；运行期每小时巡检一次。
- **激活 UI**：两程序各一份 `LicenseActivationWindow`（共用 Core 的
  `LicenseActivationViewModel`），显示设备码/状态/原因/激活码输入；主窗顶栏
  常显授权短文案（永久/试用剩 N 天/未激活/已过期/指纹不符/演示），设置下拉
  新增「软件激活」入口（演示模式隐藏入口并禁用命令）。
- **签发工具** `tools/LicenseIssuer`（.NET 8 WPF，源码链接同一份
  `LicenseCodec.cs`，格式永不漂移）：GUI 粘贴设备码签发 + 命令行
  `--generate` / `--issue 设备码 P|T 天数`；按设备码前缀自动识别产品，
  输出 `PRODUCT=` 行。私钥 `LicenseSignKey.dat` 已加入 `.gitignore`
  （丢失=已发激活码全部作废，外泄=可伪造任意激活码，禁止入库/外发）。
- **SQLite 元数据**：`SqliteHelper` 增 `app_meta` 表与 `GetMeta/SetMeta`，
  供防回拨水位与后续运行元数据复用（参数化 SQL）。
- **测试 416→434**：+18（设备码/校验位向量兼容/宽容解析/Base32
  末位补零/ payload 布局/验签与篡改/激活持久化/产品隔离/挑战重放/指纹
  不符/试用到期/时钟回拨/演示模式/清空/指纹失败/激活窗 VM）。
- **文档**：README 授权章节 + `config.sample.ini` 新增 `[License]` 说明；
  AGENTS.md 补授权体系、签发流程与私钥红线。

## V0.0.53（2026-11-04，策略窗时间单位切换 + 保存关窗链修复）

用户反馈两件：① 策略窗要能切 时/分/秒（切后页面全部时间文本跟换）；
② 实测"添加策略 → 激活保存 → 关窗再打开"列表里没有新增策略。真窗口探针
（ShowDialog + AutomationPeer 点按钮）复现：**保存本身是成功的**（磁盘含新增项、
重开可见），根因是 **`CloseDialog` 标志无人消费**——保存成功窗口不关、
`ShowDialog()` 恒返回 false，主窗既不刷新激活策略也不弹"已保存"，用户误判
"没保存/没新增"。本版修复反馈链并落地单位切换，存储/状态机零改动（恒为分钟）。

- **保存关窗链修复**：VM 新增 `RequestClose` 事件（对齐 LoginViewModel 模式），
  保存/激活/套用成功 → View 设 `DialogResult=true` 关窗 → 主窗 `LoadPolicyBook`
  + 弹"工艺策略已保存并生效"；失败路径不触发（窗口留着改）。落盘改走
  `TrySave`——写盘异常弹可见原因（只读目录/占用不再静默丢改动），且**先落盘
  成功才同步选中对象**（写盘失败不污染内存策略）。
- **新增策略回归用例**：添加 → 改名 → 激活保存 → 新开窗断言列表含新增项 +
  缺省选中它 + `ActiveName` 落盘（锁定用户实测链路）。
- **时间单位切换**（策略窗参数条右上"单位"下拉，时/分/秒）：
  `PolicyTimeUnit`（Hours/Minutes/Seconds）+ `TimeUnitIndex`/`TimeUnitSuffix`/
  `TimeUnitName`；切换时编辑区（全局/每层）、仓位行、画布格子数字与 ToolTip、
  浮层摘要与输入后缀、右侧图例四档描述、Expander 标题全部按单位换算
  （旧单位解析→分钟→新单位格式化，`0.####` 精度整分钟无损往返；小数分钟
  四舍五入 AwayFromZero）。**存储与状态机恒为分钟**（CuringPolicy int 语义、
  断电续算、过账时间单位均不动）；秒级输入按整分钟取整（30 秒→1 分）。
  选择记忆 `[setting] PolicyTimeUnit`（程序①专用 UI 键，非法回 Minutes）。
- **架号/层号解析隔离**：仓位行的架/层列恒按十进制整数解析，不走时间单位
  换算（否则小时模式下架号 3 会被当成 180 分钟绑错仓位——本版实测抓到的
  单位切换衍生坑）。
- **测试 409→416**：+7（单位换算全文本 / 未保存编辑与仓位行无损往返 /
  小时小数落分钟 / 秒四舍五入 / ini 记忆与非法回退 / 新增策略保存重开可见
  + RequestClose / 失败不发关窗）。
- **测试基建加固（桩端口飘移治本）**：`MesStubServer`/`MultiGatewayTests`
  桩监听抽随机端口后一次性 `Start()`，xUnit 按类并行下并发桩撞同端口即报
  "另一个程序正在使用此文件"且**每轮挂的用例不同**（飘移）；改为失败重抽
  （≤20 次）。坑：`HttpListener.Start()` 失败后内部把实例置为 Disposed，
  复用重试会抛 `ObjectDisposedException`——失败即 Close 换新再抽。
- **文档**：README 策略窗描述 + `config.sample.ini` 新键 `PolicyTimeUnit`。

## V0.0.52（2026-11-02，程序② Mock 触发按钮 + 内置模拟 MES 桩：演示链路闭环）

V0.0.51 交付后用户追问 mock 数据测试能力——自动演示触发有，但**手动按钮没有**，
且演示环境下 MES URL 是样例占位地址（192.168.120.129，不可达），每次触发都死在
POST 失败出口，**成功链路（POST→应答→回写→UI 观测）在纯演示环境走不通**。本版
三件套把模拟模式补成自洽闭环，协议红线零改动。

- **顶栏「模拟触发」按钮**（仅 `Simulate=1` 渲染，真机模式整个不存在）：单击
  注入一次 mock 触发，机台×接口按计数器轮转——连点 6 下必覆盖全部 6 接口；
  未连接时第一次点击代替用户连接（与开机自动连接同链），连接进行中忽略
  （防双重连接）；注入同时往该机台卡片触发流记"模拟触发: API00xx"，注入→
  消化全程卡片可见。
- **内置模拟 MES 桩**（Core 新件 `MockMesServer`，HttpListener 进程内单例）：
  `Simulate=1` 且接口 URL 为空或指向样例占位地址时自动顶上（端口 5012 起
  逐个试到 5021，全占用/无 URLACL 权限则回退"URL 未配置"失败链不劣化）；
  按 6 接口回协议合法应答（STATUS=1/MSG=OK，0030/0031 带 DATA 数组——正好
  演示到 DATA 三段拆写分支）；**NG 规则**：报文 `RC_NO="NG"` 回 STATUS=2/MSG=NG
  （演示 MES 拒绝→报警窗链路）。**红线**：不写 config.ini（桩地址只填内存
  静态值，现场配置不被污染）；用户自配的非占位 URL 一律透传（保留"模拟机台 +
  自备桩 MES"联调玩法）；真机模式绝不调用。
- **模拟模式开机自动连接**：`Simulate=1` 下构造即后台 ConnectAll（演示开箱
  即亮，不再需要手点"连接设备"）；配置窗保存热重建后重补桩地址（AppConfig.Load
  会把 URL 刷回 ini 原值）。
- **测试 403→409**：+6（MockMesServer 4：幂等同址/六接口应答/NG 规则/占位补桩
  透传；模拟链路 VM 2：**成功全链路**——按钮→注入→扫触发→组包→POST 内置桩→
  回写→观测事件→汇总条/卡片逐台逐接口断言，**NG 链路**——自配桩拒绝→失败行
  红点→黄灯→报警窗记录）。
- **测试基建两处修**：① `MesLayerTests` 无 TestScope 隔离，`Config_Url_Trigger_Map`
  写的 `UrlApi0030="http://x/30"` 静态泄漏给后续测试——模拟链路用例恰好是第一个
  依赖"URL 为空"的用例，全量跑约半数概率被脏 URL 毒到（超时/零失败断言挂），
  补 TestScope 治本 + 模拟用例装配显式清空 6 URL 双保险；② 新增用例等待超时
  时转储计数 + 失败行原因 + Http Error 日志原文（飘移排障直接看断在哪一环）。
- **目检抓到一个 V0.0.51 遗漏**：汇总条副行"触发 N 次"恒 0——`RefreshSummary`
  漏 Raise 派生属性 `TodayDetail`（计数涨了文本不刷）。修复并入库注释。
- **文档**：README 主图重拍（新顶栏含模拟触发按钮 + 全绿链路观感）；手册模拟
  联调段更新；`ApiStatRow` 增 `LastMessage`（最近一次结果原文，排障转储用）。
- **目检两轮全通过**：成功链路（8/8 在线自动连接 + 6 击轮转逐台逐接口 1/1/0
  + 汇总 9 成功 0 失败 + MES 端点显示 127.0.0.1:5012 + 日志窗全链报文）；
  NG 链路（自配桩拒绝 0028 → 报警窗弹报文代码块 → 关闭 → 台2 黄灯 + 0028
  失败行红点 + "MES返回NG"消息 + 汇总 3 成功 1 失败）。

## V0.0.51（2026-11-02，程序② 主窗业务化：CIM 整线过账观测面）

设计稿：`docs/UI设计_CIM主窗业务化_20261102.md` + `..._方案C定稿.html`
（方案 C 用户拍板，galaxy 取形配色走主题语义键）。主界面从"通讯网关脸"
（8 卡日志流，老 Form1 复刻）改"整线过账脸"——协议红线零改动
（触发→组包→POST→回写、STATUS=2/MSG=NG、DATA 拆包、分帧、失败不重传全不动）。

- **Core 观测事件**（`MultiMachineGateway`，回写链不受影响）：`ApiTriggered`
  （扫到触发字）+ `ApiDone`（`ApiResult` 快照：成功/NG/WriteFail 三出口各发一次）
  → `MultiMachineManager` 透传；`ScanElapsed` 扩为全台上报（原只 0 号机是老 UI
  显示限制）。测试 3 例锁定（成功/失败/MES 拒绝三出口 + 协议回写不变断言）。
- **S1 整线汇总条**（主窗筛选条升级，五格等分）：视图 | 在线/启用 | 今日过账
  （成功绿/失败红大数 + "进程内累计，重启清零"）| MES 端点（host:port + 最近
  报文状态点——只反映最近一次报文结果，不做心跳 ping）| 扫描周期（配置值）。
- **S2 卡片业务化**（`StationPanel` 重做）：头行=机台名+心跳灯（新增黄=今日
  有失败）+ 今日三数徽标；6 接口状态微表（`ApiStatRow`：触发/成功/失败/最后
  结果点，失败行淡红底 `Brush.FailRowBg` 两主题新键）；底部最新消息行（三态
  色，点击开分机台日志窗）；卡片日志 ListBox 删除（与日志窗重复的部分收敛）。
- **S3 单机视图**（视图切单台）：单机汇总条（机台信息/IP/该台实测扫描周期/
  该台今日过账/操作钮）+ 左接口明细大表（追加最后 STATUS/最后触发/耗时列）
  + 右最近触发流（原卡片日志的新家，`LogLines` 保留）。
- **S4 机台名中性化**：`DefaultStationNames` 改"机台1~8"（老产线 8 设备名是
  PLC_ReadDataA heritage，与新整线无关）；`[StationNames]` 键不变，D/R 终版
  后现场改名即可；`config.sample.ini` 同步；8 条老设备名英文词条删除（无
  消费方），补"机台1~8"词条。
- **日志窗表格化**：`MesLogger` 加 `MesLogEntry` 结构化条目 + `EntryAdded`
  事件（与 LogAdded 成对、锁外）+ `GetAllCachedLogs()`（全量窗合并 8 台缓存
  按时间序）+ `TryParseEntry`（历史行还原，失败行纯文本兜底）；`MesLogViewModel`
  改结构化行（时间/事件/详情 + Ok/Err/Info 级别点）——**修正全量窗过滤口径**：
  旧逻辑"-1 窗只收无主日志"与"全部机台"语义不符（全量窗恒空），改收全部机台。
- **报警窗/调试窗观感**：报警窗红左缘 + 图标方块 + 红标题/机台时间副文 +
  报文等宽代码块（`Brush.Fresh.CodeBg/CodeFg/CodeDim` 三新键）+ 标题条加高
  48（两行文案）；调试窗报文预览/返回区换同款代码块。
- **演示触发器（仅 `Simulate=1`，真机零影响）**：模拟客户端纯被动、触发字
  不会自己置 1——VM 层后台每 7s 随机一台随机接口预置最小 JSON + 触发字置 1，
  走与真机相同的全链路（手册"模拟含触发回写全链路"的实装）。
- **语言词条**：6 接口语义短名（固化时间/报警异常/进出站/物料绑定/物料上传/
  测试记录）+ 汇总条/单机视图文案共 20 余条；面板/主窗 RefreshTexts 链接
  语言切换重读。
- **测试 395→403**：+8（网关观测 3 + 日志结构化 2 + 卡片 VM 2 + 主窗汇总 1，
  MesLoggerTests GenLogName 断言随 S4 更名）；403/403 全绿。
- **手册截图更新**：gw-main/gw-log/gw-debug 三帧重拍（运行态目检裁帧，
  双主题目检通过——浅/深主窗、浅/深日志窗、单机视图、报警窗、调试窗）。

## V0.0.50（2026-10-31，文档整备：README 图文并茂 + 截图 harness 完全后台化 + 培训文档三级口径同步）

- **登录窗用户名下拉对齐（用户目检发现）**：登录窗本地
  `ItemContainerStyle Padding=19` 是旧模板时代的左拉补丁，现行 FreshCombo
  模板下方向相反——下拉项文本右偏约 13px。删除本地覆盖与死值
  `Padding="17,0"`（模板无 Padding 消费点），下拉项直接继承 App.xaml 隐式
  ComboBoxItem Padding 8,4（Popup 边框1+Padding2+Item8=11 与编辑框
  `PART_EditableTextBox` Margin 8 同线）；实测截图确认 ≤1px 对齐。
  AGENTS.md ⑩ 与程序②键板行旧口径同步重定（V0.0.50 实测重定）。
- **用户管理窗底部红线提示精简**（用户反馈太长）：
  "红线：开发者账号不可删（防锁死）；新密码 ≥6 位，保存即生效。"
- **README 图文并茂重写**：徽章行 + 界面速览（主窗浅/深对照 + 功能窗
  四宫格）+ 两程序卡片 + 三级权限表 + mermaid 架构图 + 目录树 + 文档
  导航 + 快速开始/配置自愈；全部引用重拍后新截图。
- **DocShot 截图 harness 完全后台化（用户拍板：不影响现场用机）**：
  - 全部窗（含两主窗）`ShowActivated=false` + `ShowInTaskbar=false` +
    Left/Top=-20000 离屏——不抢焦点、不进任务栏、不落屏幕；
  - 成品口径反转：**RTB 优先当成品**（按 DPI 缩放渲染视觉树——无 DWM
    阴影黑边、与窗口位置无关；print 离屏拍黑边已被用户目检否决），Print
    Window 降为兜底，`SHOOT` 日志记两者指标与 used 来源；
  - 镜头重命名对齐新现实：`cs-main-idle/flow/dark.png` 三帧、
    `cs-workorder-operator/admin.png` 三级两视角；`cs-login-pwd`（改密
    面板）镜头删除；新增深色主题主窗帧（README 对照用）。
  - `cs-main-dark` 两坑踩平：① `ThemeManager.ApplyTheme` 斜杠相对 URI 在
    harness 解析到 DocShot 组件根 404 FATAL——改手 build
    `pack://…/CureStation;component/Themes/Dark.xaml`；② 首拍盲替
    `merged[0]` 把主样式字典换没（用户目检"深色截图不对"）——改按
    Source 认出主题槽位替换 + `Current` 反射同步防顶栏按钮文案不符。
  - `DocShot.csproj` bin-dll 引用换 **ProjectReference 三件**：bin
    (Reference HintPath) 引用被"神秘引用解析"污染（响应文件 /reference
    指向 runner 旧产物、删 runner 清 obj 均无效），ProjectReference 后
    解析链干净（靠 tests 工程同款先例护航）。
- **培训文档 6 份同步三级权限口径（替代全部四级 LEVEL.1~4）**：操作员
  手册（L1~4 → operator 单角色；功能表按"设置▾"下拉+门禁矩阵重排；
  "修改密码"节 →"忘记密码怎么办"），客户技术工艺手册（LEVEL.3 →
  admin 管理员；工单对比表按三档编辑权重排——operator 可数量/清零），
  内部手册（权限管理窗 → 用户管理窗；防锁死红线换"dev 钥匙永在"
  口径；改密段重写为用户管理重置链；顶栏清单按 V0.0.39 设置下拉重排），
  整线网关内部手册（LEVEL.4 → dev 专属；初始密码两参补 dev123），
  重构设计（P3.2 前半 / P3 行 / 过账窗 L4 / 播种 PLCdatabase→CureLine
  三账号 / 测试基线 395），UI 设计（L1 → 登录即可）。
- **截图全量重拍 + 死图清理**：docs/images 24 → 18 张（8 张旧名孤儿
  删除：cs-main/ -light/ -pwd/ workorder/ workorder-l1/ l3/ -
  main-curing/ -flow2）；`check_config.py` IMG_WHITE/REQUIRED_IMGS 两
  表同步新镜头名，`check_docs.py` 13 FAIL → ALL PASS。
- 产品行为零变化（XAML 提示文案/死资源清理），测试 395/395 全绿。

## V0.0.49（2026-10-31，权限体系重做：四级→三级角色 + 用户管理窗换血）

- **权限模型四级→三级（用户拍板）**：`OperatorLevel.Level1~4` 整体删除，
  新 `OperatorRole` 三级——`Operator 操作员 / Admin 管理员 / Dev 开发者`。
  预置三账号：operator/123456、admin/123456、dev/dev123（**dev 是真正最高
  权限**，角色不开放创建、账号永不可删、密码只有本人可改——防锁死红线
  由"最后一个 L4"改为"开发者钥匙永在"）。
- **operator 无改密权**：登录窗改密面板整体删除（回归纯登录，三框/四道闸
  /Back 链与 TipIsError 等副产品全清）；改密全走用户管理窗由 admin/dev
  **重置**（免验旧密码，立即生效）。
- **用户管理窗重做**（`AccountManagerWindow` + `AccountManagerViewModel`，
  替代原"权限管理窗"）：admin 只能建删操作员、可重置 operator+admin 密码
  （含自己）；dev 建删 operator+admin（删 admin 只有 dev 可做）、可重置
  所有人密码（含自己）。dev 行删除灰禁+原因提示；选中不可操作统一给
  `SelectedActionHint` 中文原因。"改级别"功能删除（换角色=删了重建）。
  删除/重置方法开头加 CanXxx 兜底（RelayCommand 直调 Execute 不判灰，
  程序态调用也拦——与工单 Flush 兜底同思路的双层防线）。
- **门禁矩阵（三级）**：设置按钮 operator 登录后**整钮禁用**
  （`IsSettingsEnabled`，XAML 半透明触发器）；点表配置=dev 专属且 admin
  登录后设置下拉里**直接没有该项**（`ShowPointTableItem` → DataTrigger
  收起）；工艺策略/IO 通讯测试/过账配置/演示开关/用户管理=管理员+；
  工单（operator 可开，窗内拆三档：CanEditDaily 数量/清零、CanEditRoute
  途程、CanEditProcess 制程+上传使能，admin+ 才能改）/日志=登录即可。
  工单 Flush 兜底随三档拆分同步。
- **Store 层 actor 兜底**（VM 置灰之外的防线）：`AddUser/RemoveUser/
  SetPassword` 全带 actor 参数在 `OperatorStore` 收口；`SetLevel` 随
  "改级别"删除；旧库存量 Level1~4 文本 `FromText` 就地映射（L4→Admin、
  L1~3→Operator，纯防老测试库崩，非兼容义务）；脏文本按操作员兜底。
- **两处实现坑（本次踩平）**：① `EnsureSeeded` 原走 `AddUser` 播种，而
  AddUser 对 Dev 角色"不开放创建"边界会把预置 dev 拦下——dev 永远播不进
  库、Verify 全 null；改 `SeedUser` 直写库（与 UserAccountStore 同款）。
  ② `ListUsers` 的 `order by level desc`：level 现存文本 Operator/Admin/
  Dev，字母序与权限序不一致（会排成 Operator>Dev>Admin），改 case 显式
  定权（Dev>Admin>Operator）。
- **老库自愈播种（收尾实测发现+用户追加）**：现场 Debug 库是 V0.0.48 之前
  的老库（operators 只有一行 `admin/Level4`），`EnsureSeeded` 空表才播——
  operator/dev 永远进不了库，**dev/dev123 与 operator/123456 登录全失败**
  （admin 能登纯靠 L4→Admin 兜底映射）。修复：`EnsureSeeded` 升级
  "自愈播种"——启动每次跑：① 清 level 存 `Level1~4` 文本的旧口径残行
  （会占住预置名让补种撞"已存在"；项目未上线，用户拍板直接删掉重建）；
  ② 预置三账号**缺谁补谁**，在册者一律不动（不覆盖运行期改过的密码）。
  现场旧库删文件即全量重建；GUI 冒烟+PBKDF2 复算哈希逐一实证三账号
  （operator/123456、admin/123456、dev/dev123）可登录；程序②（CimGateway）
  users 表语义从未换代，独立无此坑。新增 2 用例（老库自愈回三账号/已改
  密码不被重播覆盖），395/395 全绿。
- **初始化**：`App.OnStartup` 播种改三参 `EnsureSeeded("123456","123456",
  "dev123")`——上线必改初始密码（同前口径，文档不记现场实值）。
- **删除清单**：`OperatorLevel` 枚举、`OperatorWindow.xaml/.cs`、
  `OperatorViewModel.cs`、`OperatorLevelNameConverter.cs`、登录窗改密面板；
  `IDialogService` 签名更新：`ShowLogin()`→`(User, OperatorRole)?`、
  `ShowOperators()`→`ShowAccounts(actor)`、`ShowWorkOrder(level)`→
  `(OperatorRole?)`；DocShot 工具截图桩同步（工单窗改为
  Operator/Admin 双态）。
- 测试：`OperatorStoreTests` 整文件重写（三角色播种/添加边界/删除边界/
  改密边界/文本迁移与门禁判断）；CureStationViewModelTests 登录门禁改
  **三角色矩阵**（operator=设置禁用+管理/点表/演示全拦、admin=除点表全放
  行+菜单项隐藏、dev=点表放行）、工单三档、账号管理 admin/dev 双视角、
  删登改装用例；`FakeCureDialogService` 新签名桩。393/393 全绿（基线 397，
  改密面板与旧权限窗用例删除后净减 4，其余零回退）。

## V0.0.48（2026-10-31，点表窗按钮截断修复 + 点号显示形态单下拉）

- **点表窗标题精简（用户目检反馈）**：标题栏尾缀"(点点鼠标，无需改代码)"
  删掉——窗口大标题回归"IO 点表配置"（Window.Title 与品牌标题条
  FallbackValue 两处同改）；设计理念说明保留在代码注释，不占用户屏幕。
- **点表窗按钮行文本显示不全修复（用户目检反馈）**："删除选中行"按钮
  `Width=110` 放不下"图标18+左右Padding20+边框2=40 固定开销 + 文本约 76px"
  （合计约 116px），末字被截。放宽到 `Width=132`（内容完整的最小整值）；
  文本较短的"＋添加行/测试连接/测试全部"保持 110 不动。
- **点表"点号"列改单下拉显示形态（用户拍板简单化设计：一个下拉能表达的
  不拆"进制+勾选框+前缀下拉"四件套）**：按钮行右端新增"点号显示"下拉，
  `BitDisplayStyle` 六形态——`TerminalXY` 端子号 X8/YF（缺省，GFNB 端子
  丝印口径，对端子总图最顺）/ `TerminalIQ` 端子号 I/Q（IEC 口径）/
  `Hex0x` 十六进制 / `Dec` 十进制 / `Oct` 八进制 / `Bin` 二进制。选择即
  落盘 config.ini [setting] `PointBitStyle` 记忆（非法值开机回缺省，Theme
  同款自愈；程序①专用 UI 键，照 Theme 先例不进 AppConfig）。**Bit 存储恒
  为十进制 int，只换显示**：点号列改模板列"显示 vs 编辑"两口径——显示
  `BitDisplay` 按所选形态渲染（0x 消歧、端子号前缀随行方向换 X↔Y/I↔Q），
  编辑 `BitEdit` 按当前形态裸数字直填（端子号口径下"看到什么输什么"：
  带本行方向前缀 X/I 或 Y/Q 也直接吃，串行前缀不接防手滑；解析失败弹回
  原值；越界不在行内拦——保存前校验统一兜的 V0.0.45 直编口径不变）。
  意义：点号=块内物理端子位（16 位寄存器位号），此前的纯序号显示对现场
  对端子丝印不直观；三道安全闸不变（UI 非法输入弹回 / 保存前 `PointTableValidator`
  越界+同点重复双拦 / `StartBus` 起总线前全量校验兜底）——语义误改属
  表格直编固有风险（用户知情拍板不加确认弹框，靠测试连接+IO 测试窗
  现场验证）。config.sample.ini 同步 `PointBitStyle` 键；新增 3 用例
  （六形态显示/事件广播、编辑解析+垃圾弹回+跨口径前缀、单键持久化+坏值
  自愈），397/397 全绿。

## V0.0.47（2026-10-31，主窗工单带补齐单工位口径 + 点表点号开放编辑）

- **主窗底部工单带 R/L 双卡不随双工位开关注隐（用户现场反馈）**：V0.0.38
  单工位改造只收了工单窗（只显 Side 侧一套面板+文案去 R/L）与顶栏/日志字样，
  主窗底部"R 工位/L 工位"工单卡漏网——DualSide=0 时依旧两卡并排显示 L 工位。
  修复：MainViewModel 新增 `MainSide`/`IsDualSide`/`ShowWoCardR`/`ShowWoCardL`/
  `WoCardColumns` 五属性；顶栏过账文案与工单带显隐收拢为唯一出口
  `ApplyPostOptions`（ctor 初始化 + 过账配置窗保存热更共用——原先两处各写一份
  顶栏文案口径，正是漏了工单带联动的根源；热改 DualSide/Side 立见不重启）。
  XAML：工单带列数绑定 `WoCardColumns`（双 2 并排/单 1 独占整宽，UniformGrid
  跳过 Collapsed 卡不占格）；R/L 卡各自 `ShowWoCard*` 触发器整卡显隐、
  "R 工位·"前缀 `IsDualSide` 触发器隐藏（缺省值全进 Style Setter——坑⑥纪律）。
  测试：热更有例扩展（双↔单切换锁两卡/一卡/顶栏字样）+ 新增 Side=L 单工位
  用例 + 点号开放用例，394/394 全绿。
- **点表绑定表"点号"列开放行内编辑（用户拍板）**：原设计只读（注释口径
  "改它等于换点——加删行才是正路"），但【＋添加行】固定位号 3、行内又不可改，
  "正路"实际走不通——现场换接线挪备用通道时整个 UI 无入口，只能手改
  point-table.json。修复：`PointBindingRow.Bit` 行内可编辑（写穿 Raw），
  点号列改绑 `Bit` 直填（V0.0.45 直编口径补齐）；显示改纯序号 0~15——端子
  X0~XF/Y0~YF 前缀语义由方向列表达，`BitText` 派生文本与 `RefreshDisplay`
  无消费者直接删（铁律 9）；越界（≥每块点数）与同块同方向重复位绑定由
  保存前校验统一弹框拦（`PointTableValidator` 既有闸，无新代码）。

## V0.0.46（2026-10-31，修两处 UI 交互 bug：点表直编不可编辑 + 主窗卡状态徽章死文案）

- **点表绑定表"点击没反应"（用户现场反馈）**：双重根因——
  ① App.xaml 隐式 DataGrid 样式（弹窗通用口径）缺省 `IsReadOnly=True`，
  绑定表没有显式覆盖被钉死只读，全列无法编辑、点击无编辑反应；
  ② 方向/角色列用 `DataGridComboBoxColumn`——下拉只见于编辑态，缺省
  单击只选中不进编辑，"点出下拉框"永远点不出来。修复三件套：绑定表
  显式 `IsReadOnly="False"`（注释防再删）+ 方向/角色改 `DataGridTemplate-
  Column` **常驻 ComboBox**（FreshCombo 隐式命中铺满全框+ClickMode=
  Press，单击直接出下拉无需进编辑态；Height 32→24 免撑行高；数据源
  仍 x:Static）+ 文本列 code-behind"单击即编辑"
  （`OnBindingsGridPreviewMouseLeftButtonDown`：单击设 CurrentCell+选行+
  BeginEdit，e.Handled 阻断缺省链防"刚开的编辑被提交"，已在编辑格
  放行保光标定位；下拉列/点号列/表头滚动条走缺省）。
- **主窗卡状态徽章死文案（用户对照设计图反馈"计时中的卡写空闲"）**：
  顶部"计时中 5"计数正确（VM Kind 判定无恙），卡中部 117 分大数字/进度
  条也正确，唯独右上角徽章橙底写"空闲"。根因=WPF 本地值压死 Style
  触发器：胶囊文字与中部状态词的 `Text="空闲"`/`Text="空 闲"`写在元素
  标签上（本地值优先级高于 Style.Triggers），五组亮态 Text setter
  （计时中/待门控/放行/占用/未配置）永远不生效——底色 Border 的
  Background 没写本地值所以触发器正常变橙，"橙底 idle 文案"的矛盾
  由此自洽；副文案行 `Visibility="Collapsed"` 同款（待门控/放行/占用
  三句副文永不出现）。修复三处：Text/Visibility 缺省值移进 Style
  Setter。顺手清 3 个 xUnit2031 警告（Assert.Single 带 filter 重载），
  全量构建 0 警 0 错，测试 393/393 全绿。

## V0.0.45（2026-10-31，点表窗：修设备切换不回显 bug + 绑定表直编傻瓜式）

- **修 bug（用户目检发现）**：选择设备列表条目后，"设备名/IP/高级参数"
  编辑区不跟随变化——`SelectedDevice` setter 漏调 `SyncDeviceEditor()`
  （只有绑定表和"当前设备"提示在刷新）。补上后切设备全套回显；顺带删
  LoadFromDisk/AddDevice/RemoveDevice 里三处冗余手动调用（setter 统一
  联动，单点口径）；全删设备后编辑区/提示手动清一次（null→null 不触发
  setter 的边角）。
- **绑定表直编（用户拍板"编辑面板合并进表格"）**：原"选中行→右下编辑
  面板→应用修改"三步操作删除——`PointBindingRow` 可编辑化，方向/块/
  角色/架/层/功能名**行内直改写穿 Raw**（所见即所得），点号列只读
  （X/Y 前缀随方向刷新）；角色/方向=DataGrid 下拉（中文文案与落盘英文
  枚举同源转换，`x:Static` 供 ItemsSource——列不在可视树不能绑
  DataContext）；数字列填错弹回原值。`Edit*` 七属性/ApplyBinding/
  FlushSelectedToRaw 链全删（`SlotRows` 同款"改干净改彻底"）；
  【＋添加行】【－删除选中行】双边同步 Raw 集合与行集合（未保存关窗
  可找回）。
- **布局两列化**：右栏编辑面板删掉后绑定表占满全宽（18 行一屏看全），
  测试按钮/结果卡/保存收在表格上下。
- **验证**：构建 0 警 0 错；测试 **393/393 全绿**（新增 3：设备切换
  回显 bug 回归（切耦合器4→切回耦合器1 双向断言）/直编写穿+派生刷新
  （角色·功能名·架·层·块·方向六属性+X→Y 前缀+仓位）/加删行双边同步
  +替代行选中；改写 2 个旧编辑面板用例）；UIA 真机目检三截图：新布局
  两列/点耦合器3 设备名·IP·当前设备提示三处同步/添加行新行选中高亮
  可直改。（目检脚本自身两坑：列表项 TextBlock 合并 Run 前缀匹配、
  DataGridColumn 无 ToolTip 属性——已记 ui-check 脚本注释。）

## V0.0.44（2026-10-31，策略窗布局重排：删编辑面板与覆盖表 + 画布格子定尺寸）

用户拍板"画布能直接改后，编辑面板和覆盖表两个区域可以删掉"，整体重排：

- **删两个区域**：中列"策略编辑"面板与右列"每仓位覆盖"行表整体删除
  （职能已被画布+浮层完全替代，"改干净改彻底"）——
  `AddSlotRowCommand`/`RemoveSlotRowCommand`/`SelectedSlotRow` 命令链全删
  （`SlotRows` 集合保留=编辑区数据模型，画布写值/清除仍走它）；
  保留的四项参数（策略名/全局时长/光栅门控/断电续算）收成**一行参数条**
  （长说明收 ToolTip）；"每层覆盖"折叠区移左列策略库底部。
- **浮层补【清除】**：删该批选中格的覆盖行恢复跟随层/全局（原覆盖表
  "删行"能力的画布闭环——设了能删）；`ClearSelectionOverrideCommand`。
- **橡皮筋改透明框**（用户反馈不透明糊格子）：`Background=Transparent`
  + 主题蓝 1.5px 描边，拖框不再遮挡格子。
- **画布格子定尺寸**（用户定调默认大小）：格子 64×58 固定 +
  `ItemsControl` 定宽 `PreviewGridWidth=列数×68`（VM 属性）——尺寸不再
  随窗口宽度/架号文字浮动；想更大滚轮缩放；窗口 840→760（内容变少画布
  全宽铺满）。
- **验证**：构建 0 警 0 错；测试 **392/392 全绿**（覆盖表命令引用 5 处
  改直操纵集合 + 新增清除覆盖用例：蓝格回跟随层、行删除、选择保持）；
  UIA 真机目检五截图：新布局参数条/全宽画布/单击 45 蓝/清除回 120 橙
  （浮层标题实时变"当前 120 分"）/框选批量 90 四格蓝。

## V0.0.43（2026-10-31，策略画布傻瓜式直改：点格子直接设时长 + 特殊格蓝色识别）

用户拍板"操作尽量简单化，输入框太多显复杂，点方块直接在方块上改"——
仓位时长画布从只读预览升级为**主编辑区**：

- **点格子直接改（浮层输入卡）**：左键单击格子→浮层在选区旁浮出
  （标题"架X-层Y · 当前 N 分"，输入框预聚焦），打数字回车/【应用】即
  写入并关不掉（保持选中可连续改）；框选多格→同一张浮层（标题
  "架X-层Y、架Z-层W 等 N 格"）批量应用；Ctrl+单击=加选/减选；左键拖框=
  框选（橡皮筋，Ctrl 叠加并集）；点空白/Esc=清选择。浮层定位=选区包围盒
  （host 坐标系），缩放/平移/复位后重定位；焦点经 `Dispatcher.BeginInvoke`
  延迟一拍（鼠标 up 处理器内同步 Focus 被 WPF 点击聚焦覆盖的坑）。
- **交互键位重排（缩放平移全保留）**：左键从"平移"让给"点选/框选"，
  平移改由**中键拖动**独立承担（左键+中键共用的旧 `_dragButton` 逻辑收敛）；
  滚轮缩放（鼠标锚点 0.4~4.0）、双击**空白**复位（格子上双击不复位——
  不打断点选）、右键适应图像不变。图例栏操作说明同步重写。
- **特殊格蓝色自动识别（用户补需求）**：`SlotPreviewItem.IsSpecial`=
  草稿 `SlotMinutes` 覆盖字典**存在性真识别**（非"时长与层/全局不同"的
  数值推断——覆盖值恰好等于层/全局时仍算特殊，删覆盖才回普通），
  画布上特殊格=主题蓝 `Brush.Fresh.Accent`（字色 `OnAccent`），普通格
  保持时长四档色；图例加"特殊仓位（单独设过）"条目；ToolTip 带
  "特殊仓位"标注。选中态=黑/白描边（`FgStrong`，底色不变，与特殊蓝并存）。
- **界面降噪**：每层覆盖 4 框收进折叠 Expander（整层同时长推荐画布拖选
  整行批量设置——写仓位覆盖与层覆盖解析等效）；每仓位覆盖表降级为
  核对/精修/删行入口（提示"主入口=下方画布点格子直接设"）；画布行
  250→320、窗口 780→840。
- **数据链路**：选择真源=`_selectedKeys` 键集合（格子对象每次
  RebuildPreview 全新重建，选中态按键恢复）；浮层应用=逐格写
  `SlotRows` 覆盖行（有则改无则增，行匹配宽松化防手填空格）→ 行通知
  自动重建预览（数字/四档色/特殊蓝/右表全联动）；预置策略走同一
  编辑区草稿（套用为自定义时落库，语义不变）。
- **验证**：构建 0 警 0 错；测试 **391/391 全绿**（新增 6：单选应用/
  批量应用+更新已有行/非法输入拦+空输入静默/Toggle 与清空/重建恢复
  选中/IsSpecial 真识别）；UIA 真机目检四截图：单击 3-2 应用 45→蓝格
  +浮层标题实时"当前 45 分"+右表同步；框选 2-2~5-2 批量 90→四格蓝
  +右表 4 行；框选描边浮层批量卡正常；残留进程锁 exe 的构建坑已记
  （脚本开头兜底清理）。

## V0.0.42（2026-10-31，两窗目检修：点表布局重排 + 过账工位按需显示）

用户目检两轮反馈的界面修复（均真机截图验证）：

- **过账配置窗"过账工位"按需显示**：单工位（缺省）现场只有一套工位，
  常显 R/L 选择器会让人误以为要配双工位（用户拍板）——改为**勾选
  "双工位模式"才出现**（与同窗"双架工位映射/L 专用参数"同款 BoolToVis
  显隐）。**隐藏不等于停用**：`EditSide` 照常 Sync/Flush，ini
  `[CuringMes] Side`（缺省 R）原样往返，`SideOfRack` 单工位恒回它，
  语义零变化；口径说明同步（"按固定工位上报…勾开后才出现『过账工位』
  选择与 R/L 架号映射"）。
- **点表配置窗布局重排（V0.0.41 加批量生成后左栏内容爆栏）**：
  ① 窗口 1120×780 → **1400×880**（Min 1200×720，可缩不放破版）；
  ② 左栏下半部（设备名/IP 编辑、设备高级参数、批量生成、一键缺省模板）
  包进 **ScrollViewer**——旧版设备编辑区是 DockPanel 填充区、两个模板区
  钉在 Bottom，高度不足时**填充区被整体挤出可视区**（用户截图里设备名/IP
  与高级参数完全消失）；左栏顺序改为"选设备→改名/调参→批量生成→单台
  模板"动线；③ 中栏绑定表去钉死 `Height=420`，改 DockPanel 末位**占满
  剩余高度**——18 行绑定一屏看全（用户核心诉求"表格显示完整"），
  `HeadersVisibility=Column` 去行头省宽；④ 右栏 270 → 380（旧版测试结果
  5 列固定宽 300 > 可用 250，"结果"列被裁剩半字），消息列悬停展开全文
  （顶栏"短词+悬停全文"同款口径）。
- **验证**：构建 0 警 0 错；测试 385/385 全绿；UIA 真机目检三截图
  （点表新布局 / 过账单工位无工位行 / 勾双工位后出现且映射·L 参数同显），
  勾选未保存、config.ini 无写盘。

## V0.0.41（2026-10-31，多耦合器现场适配 + 全设备连接热更）

现场实况落定：一台机台 = **10 列 × 上中下 3 层 = 30 仓位，每列 1 台町洋
（Dinkle）iO-GRID NEMO GFNB-1A3A**（16DI+16DO，Modbus TCP，iO-GRID 家族
寄存器型访问与通讯库已接入的 GX-CL140 同款——架构层本就原生支持多设备，
本次全部补在"配置体验 + 热更"层）。**耦合器 IP 现场已配置：192.168.1.20~.29，
软件直接预置现值，现场零改 IP**。

- **批量一键生成（`IoPointTableStore.BuildMachineTemplate`）**：台数/起始架号/
  每架层数/IP 首址+步长 → 循环复用单台模板合成 N 台（每台 rackCount=1、
  GFNB 占位地址 DI 0x1000 / DO 0x2000、**TimeoutMs=300**——多台串行建连
  3s/台会把首轮拖到 30s，LAN 同网段 300ms 快失败快重连，配置窗可改）；
  IP 末段递增按四字节整数算（跨段进位也正确），多台步长 0 当场抛。
  点表配置窗左栏新增【批量生成机台耦合器】区（缺省参数=现场现值，
  确认弹框后覆盖重建设备列表）。**占位地址已对照官方手册核实**（iO-GRID
  NEMO GFNB Modbus TCP Operation Manual 6.4/6.5 节）：1A3A 的 DI 输入
  寄存器@0x1000（FC04）、DO 保持寄存器@0x2000（FC03 读/FC06 写），与
  缺省占位一致；另有位区 FC02@0x0000/FC05@0x0000 可用但无需。
- **自愈缺省模板改现场口径**：`MainViewModel.LoadOrDefault` 空表自愈由
  "1 台 10 架"改 `BuildMachineTemplate()`——10 台 × 1 架 × 3 层、IP .20~.29，
  现场首次开机落盘即是现值。
- **测试连接补 UI（原死命令）**：VM 的 `TestConnectionCommand` 与
  `IoCouplerConnectionTester` 一直都在但 XAML 没绑按钮——补【测试连接】
  （当前选中设备）+【测试全部】（逐台后台跑，结果行"时间/设备/IP/OK·NG/
  消息"进列表，最近 50 条，测试期间两钮齐灰 `IsTesting`）。测的是编辑区
  草稿值（先测再存）。
- **校验器补两道闸（`PointTableValidator`）**：跨设备**重复 IP:端口**拦
  （"两台不能连同一地址"）、**设备重名**拦（错误提示用 Name 定位，重名
  分不清台）。
- **轮询按块去重（`IoBus.cs`）**：`ScanPoints` 由"逐绑定各读 1 帧"改
  "按 (方向,块) 分组共用一帧"（纯函数 `ScanPlanner.BuildScanPlan` 可测）——
  10 台 × 每台 1 块 × 18 绑定从 **180 帧/250ms 降到 20 帧**；帧序稳定
  （块号升序、同块输入在前）。`WritePoint` 的 RMW 路径不动。
- **通道归属可见性**：点表窗中栏顶部"当前设备：名称（IP:端口）"提示随
  左栏选中联动；IO 测试窗每路通道悬停 Tip 带"设备：名（IP）"——10 台
  排障一眼定位耦合器。
- **程序②机台连接热更（本次热更专项唯一缺口）**：原"保存并重启"改
  **保存即生效**——`MainWindowViewModel.RestartConnections()`（后台
  Dispose 旧 `MultiMachineManager` → `InitMulti` 重建（factory 读新
  `AppConfig`）→ 复用 `ConnectMulti` 后台重连），配置窗保存返回后调用；
  文案"保存并重启"→"保存并生效"。**程序化重启链路整体删除**
  （`RestartApp`/`IsRestarting`/接口方法/Fake 桩/语言 key——按"改干净
  改彻底"），程序①耦合器点表保存→`StartBus` 整换总线本就是热更，
  不动。至此两程序所有连接/参数配置保存即热生效。
- **语言表**：新增"保存并生效/重连中.../连接已按新配置重建（保存即生效）"
  等 key，删除"保存并重启/已保存，重启软件后生效"等无消费旧 key。
- **验证**：全量构建 0 警 0 错；测试 **385/385 全绿**（新增 11：批量模板
  布局/自定义参数/零步长拦截/重复 IP/重名/同 IP 不同端口放行/读取计划
  单台与现场口径/批量生成 VM/取消确认/测试全部——真机自愈用例随
  TimeoutMs=300 由 34s 回落 7s，全量 17s）；Mock 冒烟：CureStation 删
  pointtable.json 重启自愈落盘 10 台现值，CimGateway 进程存活。

## V0.0.40（2026-10-30，程序②登录窗账号/密码输入左缘对齐修复）

用户目检反馈：程序② CimGateway 登录弹窗里 "admin" 首字符比密码圆点靠右
约 14px（V0.0.31 的 8:3 校准值出错）。像素级冒烟（UIA 点登录 → PrintWindow
截帧 + 逐像素扫描）定位根因：**自定义模板 ScrollViewer 已 Margin=Padding，
控件内部又消费一次 Padding——文本左缘 = 框内白 + 2×左Padding + 控件基础
内缩（TextBox 系 7px / PasswordBox 3px）**；2×8+7 与 2×3+3 差 14，与目测吻合。

- **校准（App.xaml FreshPwdInput + LoginWindow.xaml 注释）**：密码框左
  Padding 3→**10**（2×10+3 = 2×8+7，两框首字符左缘同线，冒烟实测两框
  墨迹 x=126 = x=126）；用户名 TextBox 保持左 8 不动。
- **程序①不动**：其"FreshPwdInput 左 3"是对 ComboBox（左 17）目检定标
  的另一套口径，两程序 UI 资源各自私有，勿互相套值。
- **验证**：全量构建 0 警 0 错 + 测试 374/374 全绿；冒烟截图像素扫描
  两框首字符 x 坐标同线。

## V0.0.39（2026-10-30，两主窗顶栏精简：低频按钮收拢"设置 ▾"下拉）

背景：两程序主窗顶栏按钮一排拉满（程序①原 12 钮/程序②原 7 钮），现场
屏幕宽度紧张、杂讯多。用户拍板"最精简"档：高频钮留顶栏，其余收进一个
"设置 ▾"下拉，**VM 层零改动**（命令/门禁/显隐/动态文案绑定原样搬移）。

- **程序① CureStation 顶栏**：只留 登录/工单/【日志】+【设置 ▾】；
  重新连接/演示开关/权限管理/工艺策略/过账配置/IO 通讯测试/点表配置/
  【深色】收进下拉（演示项用 `SettingsMenuBtnAccent`，开时强调色高亮）。
  **退出钮删除**——右侧系统 ✕ 走同一条退出链（code-behind `OnExitClick`）。
- **程序② CimGateway 顶栏**：只留 连接设备/【日志】/登录+【设置 ▾】；
  调试/网关设置（仅 dev 可见，`GatewayVisible`）/修改密码/快捷方式
  （登录启用，`SettingsItemEnabled`）/English/【深色】收进下拉。
- **实现（两 MainWindow.xaml + xaml.cs，各程序样式私有不下沉）**：
  `ToggleButton("SettingsToggleBtn")`+`Popup`（`StaysOpen=False` 点外自关、
  `AllowsTransparency`、`IsOpen`↔`IsChecked` 双向绑定）；弹层卡片走主题键
  `Brush.CardBg`/`Brush.CardBorder` + `Fx.WinShadow`（右/下边距留阴影区）；
  菜单图标复用既有 `Geo.*`，App.xaml 零改动；触发钮 `Content="设置"` 纯
  字符串（UIA/读屏 Name 由此生成）；菜单项点击统一 code-behind
  `OnMenuClick` 复位 `IsChecked` 收合。
- **冒烟验证（UIA 脚本，临时已删）**：PrintWindow 拍主窗 + 展开下拉后
  CopyFromScreen 拍弹层，两程序截图目检通过（程序①首拍曾出现重复"日志"
  钮——Popup 节后残留一份重复按钮，已删净重拍复验）；构建 0 警 0 错 +
  测试 374/374 全绿。
- **文档**：README 两程序界面描述同步（顶栏按钮清单/主题切换入口/IO
  测试与快捷方式入口措辞）；AGENTS.md 主窗导航行同步。

## V0.0.38（2026-10-30，双工位开关：现场单工位一步适配）

背景：现场确认只有一套工位（无 R/L 双工位），工单窗双面板与"上传 R/L
物料"双按钮、架号映射等对现场是噪音。取开关方案——**缺省单工位**，
真有双架分开记账的线再勾开，代码零分支部署。

- **新增配置键 `[CuringMes] DualSide`（缺省 0=单工位）**（`CuringMesOptions`）：
  - 关（缺省）：`SideOfRack` 恒回 `Side`（RackSides 即使残留配置也忽略，
    防误配把唯一一套工单引到空 L 槽）；进/出站与物料上传全按 Side 报本侧
    参数（`Mac*_L` 不生效）。
  - 开：老双架口径原样（RackSides 架号映射 + L 工位专用机台参数）。
- **工单信息窗单/双工位布局（`WorkOrderViewModel` + `WorkOrderWindow.xaml`）**：
  构造接 `postOptions`（生产装配 `DialogService.ShowWorkOrder` 现读
  `[CuringMes]`）。**视图↔槽恒定映射不动**（R 视图=Right、L 视图=Left，
  Sync/Flush 零改动——隐藏侧数据原样往返=盘上等值落回）：单工位只显
  `Side` 对应那套面板（`Side=L` 时主面板用 Left 槽，报文口径与界面一致），
  窗标题/面板标题/清零钮/上传钮文案全去 R/L 字样（"工单信息""计数清零"
  "物料上传"）；双工位=老 R/L 双面板口径不变。可见性走窗内
  `BoolToVis` 转换器 + `FallbackValue`（与 IoTestWindow 同款，设计时纪律）。
- **过账配置窗（`MesPostConfigWindow`）**："过账开关与口径"卡新增
  **双工位模式**勾选（L4 门禁内，保存即热生效）；双工位专属区块（架号
  映射、`MAC_NO_L`/`MAC_LOC_NO_L`）在开关关（单工位）时整块隐藏；口径
  说明补单/双工位一条。
- **过账顶栏文本随开关（`CuringMesPoster`）**：单工位不带工位字样
  （"物料上传 OK""进站 OK …"），双工位保持"进站[R]""R工位物料上传"
  等原样（报文瘦身仅文本层，接口地址/报文字段零变化）。
- **`config.sample.ini`** 同步键与注释（RackSides/Mac*_L 标注"仅双工位
  模式生效"）；README 工单窗/双架/过账三段同步。
- **测试 +6（全量 374/374 绿）**：`CuringMesPosterTests` 三例（DualSide ini 往返
  + 单工位 `SideOfRack` 忽略 RackSides + 单工位出站端到端报 Side 侧）、
  `CureStationViewModelTests` 三例（双工位双面板带工位字样 + 单工位 R 侧
  单面板无工位字样且 L 槽原样落回 + 单工位 L 侧主面板=Left 槽数据）。

## V0.0.37（2026-10-30，四窗目检优化：顶栏抓重点 / 画布中键拖动+右键适应图像 / 角色下拉中文 / 过账窗防重叠）

背景：用户连发四条目检——① 主窗顶栏左上"策略+设备+连接超时详情"文字
堆到显示不完整，要求抓重点；② 工艺策略窗预览画布要"按住滚轮拖动"+
"右键菜单适应图像（恢复打开时大小）"；③ IO 点表配置窗角色下拉显示
英文名（TrayDetect），要求像左表"角色"列一样显示中文，代码存储仍用
英文；④ 过账配置窗内容太挤、多处重叠。

- **主窗顶栏抓重点（`MainViewModel` + `MainWindow.xaml`）**：连接状态
  改两段口径——`ConnectionText`=短词（`DeriveConnectionShort` 纯函数
  派生：起停/配置/演示三类态原样；连通="已连接"；部分台在线
  （`1/2 台已连`收尾）保台数进度；全断或任意错误串="未连接"，与灯点
  红/绿同拍）；`ConnectionDetailText`=详情全文（总线摘要或设备错误串，
  如"A线OP30固化架IO耦合器 192.168.1.20:502 连接超时（3000ms），请检查
  IP/端口"）——**只走悬停 ToolTip，错误长文永远不进栏面**。顶栏布局
  顺改：dot+连接短词（Col0，点与词相邻语义直观）/策略（Col1）/（* 空列
  弹性撑开）/过账/操作员/按钮组（Auto 连排各补 18px 左间距防粘连，
  DocShot 首帧实拍抓出后修）。日志"系统状态卡"的"总线"行换用详情全文
  （快照定格要完整信息，短词留给栏面）。被推翻的旧口径"顶栏连接文本
  不截断"同步作废（AGENTS.md 已改写）。
- **策略窗画布交互补两项（`CuringPolicyWindow`）**：① 中键（按住滚轮）
  拖动平移=第二平移入口（左键保留，同一平移路径；只接管中键+已在拖动
  时忽略新键防双键互覆；拖动键记 `_dragButton`，只有放下"当前拖的那个
  键"才结束拖动）；② 右键菜单【适应图像】=显示恢复至窗口打开时的原始
  大小（与双击复位共用 `ResetView`）；图例侧栏说明补"左键 / 中键拖动"
  与"右键：适应图像（还原大小）"两条。
- **点表窗角色下拉显示中文（`PointTableViewModel.RoleOptions`）**：
  选项列表由 `IoPointRole[]` 改为（Value=英文枚举，Text=`IoPointRoleInfo.
  ToText` 中文文案）包装对 record `RoleOption`——与左侧表格"角色"列
  **同一来源永远同口径**；XAML `DisplayMemberPath="Text"` +
  `SelectedValuePath="Value"` → `EditRole`——落盘 JSON/校验/业务键全链
  仍是英文枚举（只改显示不改存储，用户口径原话）。
- **过账配置窗防重叠（`MesPostConfigWindow.xaml`）**："过账工位""进站
  上传时机"两组与静态参数 6 项由两列式 UniformGrid 改**纵排**（标签一行
  +控件一行，与"固化时间单位"V0.0.28 同因同治）——两列各 ~157px 装不下
  长标签（`进站上传时机（API0030 I）：` 截尾、`机台位置号-L工位
  (MAC_LOC_NO_L)：` 与右邻输入框挤同排），220 宽下拉还溢出到右列形成
  视觉重叠；窗体 720×560 → 880×800（首屏基本放全，仅底两项轻滚）。
- **测试 +2**（CureStationViewModelTests）：`PointTableVm_RoleOptions_
  TextIsChineseButValueStaysEnum`（选项数=枚举数、Text=ToText 同口径、
  Value=枚举原序）+ `MainVm_DeriveConnectionShort_CoversKeyStates`
  （六态：起停/配置/演示/连通/部分台/错误串——含"请检查 IP/端口"借
  '/' 误判台数进度的回归锚）。基线 366→368。
- **DocShot 四帧换代**（cs-main-idle 顶栏 / cs-policy 画布说明 /
  cs-pointtable 角色下拉 / cs-mespost 纵排重拍，其余 cs-*/gw-* 为
  时序刷新属正常入库）。

## V0.0.36（2026-10-30，IO 两窗目检答疑：测试窗圆点形状说明 + 点表窗选中行联动修复）

背景：用户目检两问——① IO 通讯测试窗仓位卡里"小圆是什么、大圆是什么"
（猜小圆=DI、大圆=DO，猜对了但界面没说）；② IO 点表配置窗右侧"绑定编辑"
面板不随表格选中行变化，疑似 bug（实锤：`PointBindingRow.RefreshDisplay`
注释写着"选中行变更→编辑面板回显"，意图存在而 `SelectedBinding` setter
没接线，编辑面板永远停在换设备时的首行）。

- **IO 测试窗圆点形状说明（`IoTestWindow.xaml`）**：顶栏说明改写为
  "小圆=DI 输入（只读灯）；大圆=DO 输出（可点切换 ON/OFF）——与用户
  猜测一致（卡内上排 15px 小圆 Ellipse=Inputs 只读、下排 24px 大圆
  Button=Outputs 可点击）；详细形状/颜色/悬停释义全文放 ToolTip（顶栏
  宽度有限，正文保精简）。
- **悬停提示方向首标（`IoTestPointVm.Tip`）**：每个圆点悬停第一段改为
  "DI 输入·角色 / DO 输出·角色"——与顶栏"小圆=DI/大圆=DO"呼应，
  悬停即可确认通道方向，无需回看顶栏。
- **点表窗选中行联动修复（`PointTableViewModel.cs`）**：`SelectedBinding`
  setter 联动 `SyncEditorFromSelected()`（值没变不回显，不打断正编辑的
  草稿）；随改删三处显式重复调用（`ReloadBindings`/`DeleteBinding` 的
  手动 Sync 与 `GenerateTemplate` 的重复 `ReloadBindings`——setter 已
  覆盖，双份口径容易日后改一半漏一半）。
- **DocShot 点表帧联动演示（工具链）**：`cs-pointtable.png` 改拍"选中
  位号 2 托盘检测行"状态，表格选行与右侧编辑面板同屏展示"选中谁就
  编辑谁"（手编点表无 X2 输入行时回落首行兜底，帧照拍）。
- **测试 +1**：`PointTableVm_SelectedBindingChange_ReechoesEditor` 锁
  联动链（生成模板自动回显首行 + 选 X2 行编辑面板七字段全同步）。
  基线 365→366。

## V0.0.35（2026-10-30，主窗仓位卡设计图一比一复刻：胶囊+大数字+进度条，头带/灯点退役）

背景：用户出最新设计图（B02 卡=白底黄描边+右上"计时中"胶囊+中部"47 分"大
数字+副文"共 120 分 · 已固化 61%"+进度条+底部状态点），拍板主窗 30 张仓位卡
一比一复刻（结构/字号/风格全对齐）；V0.0.26 的"头带+灯点"口径随之退役。

- **卡片模板重写（`MainWindow.xaml` SlotCard）**：top=库位码 17px ExtraBold
  （空闲/未配置灰降权）+ 右上六态状态胶囊（Curing/Gate/Done/Alarm/未配置=
  `Brush.State*` 彩底白字，Idle=浅灰底灰字，顶替灯点）；mid=状态词 15px Bold
  +副文 10.5px（Gate"光栅让空后计时"/Done"待取件"/Alarm"红灯 · 请检查"）
  或大数字 26px ExtraBold"47 分"+副文 Run"共 120 分 · 已固化 61%"+ 6px 圆角
  进度条（Grid 槽+Rectangle ScaleTransform.ScaleX 直绑 `ProgressRatio`，
  轻量不走 ProgressBar 控件）；foot=7px 状态彩点（随 Kind 六态）+层名+
  托盘（"◈ 托盘在"深色半粗，不再绿强调）；5px 头带 Border 与 Ellipse 灯点
  整件删除；非空闲卡状态描边加厚 1.5（触发器 `BorderThickness`）；Alarm
  呼吸脉冲动画转挂 mid 状态词（原口径保留）。
- **VM 同源进度比（`MainViewModel.cs`）**：`RackSlotViewModel.ProgressRatio`
  （double 0~1）与 `ProgressPct` 同在 `ApplyKind` 一处计算（不变量：
  TotalMin=0 → Pct/Ratio 双零）——进度条 ScaleTransform 与副文百分比同源同拍。
- **主题键板同步（Light/Dark 同名异值，改干净改彻底）**：删退役键
  `Brush.Head*` 六键（头带）+ `Fx.DotGlow*` 五键（灯点发光，唯一消费者
  已删除）；新增 `Brush.PillIdleBg`（胶囊空闲灰底）；Light 改值`TintIdle`→
  #F5F7FA 浅灰空闲卡、`SlotBorderGate`→#B39DDB 紫描边、`NumCuring`→#F59E0B
  设计图橙大数字；Dark 同删同加，`NumCuring` 保持霓虹浅白（G1 无设计图，
  原拍板不动）只补说明注释。
- **DocShot harness 修复升级（工具链）**：① `SilentGatewayDialogs` 补
  V0.0.32 改名后的 `ShowGatewayConfig` 桩 + alias 去 PLC 化
  （`GwPlcConfig`→`GwGatewayConfig`）；② 程序②资源装载重做——原
  `Styles/FreshBlue.xaml` 已随 V0.0.20 删除（pack 404 → gw 段 StaticResource
  全爆），改为 `run_docshot.ps1` 从两程序 App.xaml 摘段生成
  `Cure/Gw.App.Resources.xaml` + 从程序集 pack 装主题键板，gw 段截图恢复；
  ③ 新增高进度演示帧 `cs-main-curing.png`——Mock 演示计时卡恒"刚开跑"口径
  （剩 119/进度 1%）拍不到续算填充，harness 反射停 500ms 刷→直改 rack1/L1
  为"剩 47/共 120=61%"（设计图 B02 数）→拍帧→复跑刷新（统计条同拍重算，
  下一拍恢复真实状态零污染）。
- 测试：新增 `Kind_ZeroTotal_RatioAndPctClampedZero`（双零不变量），
  `Kind_Curing_CarriesRemainAndProgress` 补 ProgressRatio 断言；全量
  365/365 绿，0 警告 0 错误。

## V0.0.34（2026-10-30，IO 测试窗多机台下拉切换——一次 30 库位不再挤压）

背景：双架（及以上）点表在 IO 通讯测试窗默认平铺全部架号的卡（RackCount=20 时
UniformGrid 一行 20 列），60 张卡挤一行每张窄如竖条，通道看不清——用户拍板
"参考主窗机台分域思路，一次只测一台机台，每行固定 10 库位"。

- **机台下拉框（程序① IO 测试窗顶栏）**：双架及以上点表时顶栏连接灯旁新增
  【机台选择】下拉（FreshCombo 同款样式），选项文案="N号固化架"（全局架号每
  10 站一台，`SlotLocationCode.RackGroupOf` 同源分组）——切换即重建显示卡，
  **一次只显示当前机台的 30 个库位**（每行固定 10 个，与主窗行优先契约一致）。
  单机台（仅 1 台）**隐藏下拉框**，视觉与旧版完全一致。
- **选项只列"有绑定"的机台段**：rackStart=11 的单机台点表只出"2号固化架"一项
  （不会冒出空荡荡的"1号固化架"占选项）；一个绑定都没有（空表）按 1 号机台
  兜底铺占位卡。
- **卡标题换库位编码口径（对齐主窗）**：`架11-层1` → `A01-上层`——
  `SlotLocationCode.EncodeInRack` 架内站号换算，每台架各自一套 A01~J12，
  与现场库位标签对照；切换机台后编码从 A01 重新起算，同源不歧义。
- **内部口径**：全量卡按全局架号先建齐（`_allSlots`），`Slots` 收窄为"当前
  机台的 30 张"（切换零重建，只换引用集合）；`_points` 全量点位链不变——
  读取状态/全部关闭/一键遍历照旧**全域 DO 生效**，不随当前选中机台收窄；
  XAML 行宽绑定改吃 `Columns`（=RacksPerRow），`RackCount` 不再当显示列数。
- 测试：`IoTestVm_BuildsSlotsFromPointTable` 换新口径断言 + 新增
  `IoTestVm_MachinePicker_SwitchesSlots`（切换重建/架号段/库位编码/行优先/
  切换日志 5 项锁定）；全量 364/364 绿，0 警告 0 错误。

## V0.0.33（2026-10-30，六份培训手册随 V0.0.31/32 改版同步：新图 + 新界面口径）

背景：V0.0.31（程序②双主题/无边框/按钮组）与 V0.0.32（去 PLC 命名 + 机台名
配置化）改变了界面与配置口径，原培训手册的截图与描述已过期。

- **截图全面重拍（18 张，docs/images/）**：程序① 12 张（主窗浅色/深色/双主题
  对照、登录窗、改密面板、工单窗、权限窗、策略窗、过账配置窗、IO 测试窗、
  点表窗、日志悬浮窗）；程序② 6 张（主窗、登录窗、日志窗、调试窗、改密窗
  admin 态、网关配置窗 dev 态）。全部走"演示模式 + 真实状态机"实拍
  （Mock 演示数据驱动，非 P 图）；改密窗改用 **admin 登录态**拍摄（顶栏无
  "网关设置"钮），供客户两版使用。
- **六份手册更新**：`固化程控_操作员/客户技术工艺/内部手册.md` +
  `整线网关_操作员/客户技术工艺/内部手册.md`——
  ① 图片引用全部换新图（旧名 cs-main-idle/cs-main-flow/cs-workorder-l1/l3/
  gw-plcconfig 等已废）；
  ② 程序② 顶栏描述由"菜单 设置▼"改为按钮组口径（连接设备/日志/调试/修改
  密码/快捷方式/English/登录/深色）；程序① 补【演示：开·关】与【深色·浅色】
  按钮说明（操作员版明确"产线不许开演示"）；
  ③ 程序② 内部手册配置键名中性化（`StationUse`/`StationIp1..8`/`StationPorts`/
  `API00xxStationDataAddr`/`CureLine.db3`/`cure_record`）+ 机台名 `[StationNames]`
  配置化说明；客户版补"机台名/主题可配置"两段；
  ④ 权限红线复查：客户/操作员四份零出现"网关配置/网关设置/dev/开发者面板"
  （check_docs 禁词门禁全绿）。
- **核验工具更新**：`tools/DocShot/check_config.py` 常量表换新图集
  （IMG_WHITE 18 张、DEV_ONLY_IMGS 收敛为 gw-config.png、REQUIRED_IMGS 按新图
  重排）；`check_docs.py --pdf` ALL PASS（6 份 md + 6 份 PDF >50KB 配对）。

## V0.0.32（2026-10-30，机台名配置化 + 全项目去 PLC 命名中性化）

背景：审视扫描发现最后一个"换产线要改代码"的硬编码——8 台机台名写死在
`MesLogger.StationNames`；用户同时拍板"项目没有 PLC，不要考虑兼容老项目，
改就改干净彻底（数据库 db 文件可直接删）"。

- **机台名配置化（`[StationNames]` 节键 1..8）**：缺键/空值逐台回落缺省名
  （`AppConfig.DefaultStationNames`=老项目 Designer 原样，ini 自愈语义）；
  `MesLogger.StationNames` 改为委托 `AppConfig.StationNames`——机台面板名/
  主窗视图筛选下拉/MES 日志文件名三处同源；网关配置窗"机台连接"页每行新增
  **机台名输入框**（加载即回填当前生效名，改名保存重启生效）；校验拦"非空 +
  ≤50 字 + 无文件名非法字符"（机台名会当日志文件名用）。
- **全项目去 PLC 命名中性化（用户拍板：本项目与机台通讯，无 PLC）**：
  - 文件/类型：`IPlcClient`→`IStationClient`、`SimulatedPlcClient`→
    `SimulatedStationClient`、`PlcConnectionTester`→`StationConnectionTester`、
    `PlcConfig.cs`→`StationConfig.cs`（`PlcConfigStore`→`StationConfigStore`、
    `PlcConfigValidator`→`StationConfigValidator`、`StationPlcConfig`→`StationConfig`）、
    `PlcConfigViewModel`→`GatewayConfigViewModel`、`PlcConfigWindow.*`→
    `GatewayConfigWindow.*`（与界面标题"网关配置"对齐）、`ShowPlcConfig`→
    `ShowGatewayConfig`、`PlcVisible/PlcEnabled`→`GatewayVisible/GatewayEnabled`、
    `BtnPlcText`→`BtnGatewayText`、`PlcChanged`→`ConfigChanged`、
    `IsPlcAddress`→`IsStationAddress`、`ApiAddressSet.PlcData`→`StationData`、
    `AppConfig.PlcUse/PlcIps`→`StationUse/StationIps`。
  - ini 键名：`PLCuse`→`StationUse`、`PLCIP2..7,9,10` 跳号键→**`StationIp1..8`
    连续键**（"多机键名跳号勿整理"的历史包袱随之解除，用户拍板覆盖）、
    `PLCPorts`→`StationPorts`、`API00xxPLCDataAddr`→`API00xxStationDataAddr`。
  - 数据库：`PLCdatabase.db3`→`CureLine.db3`、表 `PLCtable`→`cure_record`
    （EnsureDatabase 自建，项目未上线无兼容包袱，现场删旧 db 即可）。
  - 文案/词条：界面错误文案"PLC地址格式须为D/R+数字"→"寄存器地址格式须为
    R/D+数字"；日志标题"PLC Trigger/PLC Read Data"→"Station Trigger/Read Data"；
    LanguageService 删除无消费方的 6 条老词条（"连接PLC/PLC心跳/PLC地址:
    /手动从PLC读取/单机PLC/连接PLC时发生异常"——单机链路遗产），带消费方的
    4 条改中性键并同步英译；注释按语境改"机台/寄存器"。
  - **保留例外**（非本项目命名）：kaleidoscope 子模块外部 API
    （`PlcMasterConfig`/`PlcAddress`/`MultiBrandPlcConfig`——子模块零改动红线）；
    密码学字面量（PBKDF2 Pepper 与 DPAPI 附加熵含旧项目名 "PlcMesBridge"，
    改动会使既有哈希/密文全部失效）；VB 老项目控件/函数专名
    （`PLC_ReadData`/`ScanPLC1`/`LabelPLClive`——复刻溯源标识）。
- **测试**：新增 6 例（机台名缺省回填/保存往返/AppConfig 带出且 MesLogger
  同源/名字校验/配置窗改名保存落盘/非法名拦保存）；适配键名与词条改动的
  既有断言；357→363 全绿。模拟模式 GUI 冒烟通过（配置窗机台名框回填、
  面板/下拉同源）。

## V0.0.31（2026-10-30，程序② CimGateway UI 对齐程序①：无边框自绘 + 双主题 + 全弹窗换肤）

背景：用户要求程序②界面与 CureStation 风格保持一致，深浅双主题都要有，
各弹窗界面全部优化。架构与程序①同构不同文件（主题键板是程序私有资产，
分机部署独立演进，与"对话框接口不下沉"同精神）。

- **主题体系移植（`src/CimGateway/Themes/`）**：Light.xaml（G2 浅色渐变浸染）/
  Dark.xaml（G1 深空玻璃舱）语义键同名异值字典 + `ThemeManager` 切换中枢
  （ParseTheme 纯函数非法回 Light + 测试态防御），App.OnStartup 按
  `[setting] Theme` 应用（与程序①同名键，各自 exe 的 ini 独立生效）。
  字典只保留本程序有消费者的键（无仓位卡/统计胶囊/工单卡——无消费者不放键）；
  `Styles/FreshBlue.xaml`（单一浅色键板）废止删除，全站取色改走主题语义键。
- **App.xaml 键板重建**：GhostButton/PrimaryGhostButton（顶栏胶囊钮）+
  Fresh 弹窗样式族（次级/主/危险钮 + FreshInput/FreshPwdInput/FreshCombo +
  ComboBoxItem）+ 隐式 CheckBox/ListBox/ToolTip/胶囊滚动条 + WinTitleBar
  三样式（弹窗自绘标题条）+ WinSysBtn 系统钮；**新增 TabControl/TabItem
  主题样式**（配置窗两页：选中页签=卡底与内容框连体，未选=透明纯文字）；
  Geo.* 图标库按需精简（新增 Geo.Link 快捷方式图标）；Label 缺省字色走
  Brush.FgMid（原系统黑字深色下不可读）。
- **主窗无边框自绘**（对齐程序① V0.0.28 口径）：OS 标题栏移除，品牌顶栏
  即标题条（CaptionHeight=44：chip"CIM"+标题+时钟 / 功能按钮组 / 系统三钮
  ─ □·❐ ✕，最大化 RootGrid 垫回 resize 边框防裁切）；原 WPF Menu 菜单栏
  拆为顶栏按钮组（"设置"下拉拆成 网关设置/修改密码/快捷方式 三枚独立钮，
  门禁原样：网关设置 dev 可见、修改密码/快捷方式登录后可用）；新增
  【深色/浅色】主题钮（切换即写 ini + VM 记操作日志）与 BtnLoginText 短文案
  （按钮上只显示"登录"/账号，原 LoginHeader 保留给测试与提示文案）。
- **StationPanel 机台卡换肤**：白卡/玻璃卡随主题（CardBg/CardBorder 三键），
  心跳灯由硬编码色名（Lime/Red）改 DataTrigger 映射主题状态键
  （StateGreen/StateRed，缺省 StateIdle）——深浅主题灯色自动跟随。
- **全部弹窗统一圆角自绘骨架**（WindowStyle=None + WindowChrome +
  Fx.WinShadow + WinTitleBar 品牌标题条 + 自绘 ✕）：登录窗（对齐程序①
  登录窗布局：FreshInput/FreshPwdInput 左缘对齐契约 + AlertErr 提示条 +
  主蓝确定钮）、改密窗（FreshCombo 用户下拉 + 三密码框）、网关配置窗
  （Tab 主题化 + FreshInput 表单 + 测试结果字色改语义名触发器——VM
  ResultForeground 由 "DarkGreen"/"Red" 改 "Ok"/"Err" 映射 AlertOkFg/
  AlertErrFg）、调试窗（FreshPrimaryButton 上传 + 只读框复用 FreshInput
  框体）、日志窗（危险清空钮 FreshDangerButton）、报警窗、图片查看窗。
  可缩放弹窗（调试/日志/报警/图片）ResizeBorderThickness=6。
- **测试**：新增 `CimGatewayThemeTests` 12 例（ParseTheme 纯函数 + 两字典
  x:Key 集合全等锁 + Fresh 弹窗键板/主窗键板全集在两字典齐备——键漂移
  挡在最便宜的位置）；345→357 全绿。

## V0.0.30（2026-10-30，顶栏按钮紧凑化 + 演示模式开关 + 登录窗密码对齐）

背景：用户目检指出顶栏功能按钮高度撑满整条 44px 顶栏（"都顶到顶了"）；
随后要求把 Mock 演示模式做成主窗开关按钮；又指出登录窗密码首字符与
账号框文本左缘不对齐。

- **顶栏按钮"顶到顶"修复**：功能按钮组与 Height=44 的系统三钮（最小化/
  最大化/关闭）同处一个水平 StackPanel——水平 StackPanel 子元素垂直方向
  默认 Stretch，系统钮把整条撑到 44 高后所有 GhostButton 被跟着拉满
  （V0.0.28 无边框化引入）。`GhostButton` 加 `VerticalAlignment=Center`
  根治 + Padding `10,4`→`13,5` 对齐设计稿 `.btn` 尺寸（约 27px 高）。
- **演示模式开关（Mock 数据热切换，L4 门禁）**：顶栏"重新连接"后新增
  【演示：开/关】按钮——写回 `[setting] Simulate` 并立即经 StartBus 重建
  总线（Mock↔真机免重启，状态机 Attach 换通道流程不丢）；开启态高亮
  （PrimaryGhost 三键 DataTrigger）一眼区分；L4 门禁（演示边沿会照常驱动
  状态机与过账链，影响生产数据口径）。ini 只是开机初值，按钮即改即生效。
- **登录窗密码首字符对齐**：`FreshPwdInput` Padding `8,0`→`3,0,8,0`——
  PasswordBox 内部渲染无 TextBoxView 的额外内缩，同抄 FreshInput 的 6
  反而比用户名编辑框文本（模板 Margin 8）靠右约 3 逻辑 px；实机像素
  定标 3（两框首字符左缘同列，"账号/密码文本左缘对齐" UI 契约）。
- **总线停机竞态根治（测试长跑暴露）**：两总线 `StopCore` 原 `Cancel` 后
  立即 `Dispose` CTS 且不等线程——在飞 `Task.Delay(token)` 摸到已释放
  CTS 冒脏 Error、连接线程卡超等待上限时残留事件晚到，把新总线的顶栏
  连接文本覆盖成旧总线报错（热切换/重连偶发）。三道闸：① StopCore 先
  竖 `_stopped` 静默阀再 Cancel，RaiseError 拦截 + `Wait(2000)` 等线程退出
  后才放资源；② VM 侧三事件回调统一比对 `sender==_bus`，旧总线事件
  无论多晚一律忽略；③ 测试收集容器换 `ConcurrentQueue`（Mock 演示线程
  并发 Add 与断言 enumerate 竞态）。修复后 30 轮压测全绿（修复前失败率
  约 13%）。

## V0.0.29（2026-10-30，深色模式黑字清零 + 弹窗圆角化 + 主窗顶栏对齐 G1 对比稿）

背景：现场目检发现深色模式下各功能弹窗大量裸 TextBlock（字段标签/图例）
未设前景色，落 WPF 系统默认黑字在深空底上不可读；另用户指出主窗顶栏结构与
`docs/UI设计_固化架显示区优化_对比稿.html`（G1）对不上、要求全部弹窗圆角化。

- **深色黑字清零（根治法）**：9 个窗体根节点统一设 `Foreground` 兜底
  （7 个 Fresh 弹窗=`Brush.Fresh.FgMid`、主窗/日志窗=`Brush.FgMid`）——
  未显式着色的裸文本沿树继承主题亮色，Light=#333333 深字浅底、
  Dark=#9DB8DC 亮字深底两主题自动正确；已显式着色/样式着色的文字不受影响
  （Control.Foreground 元数据默认值截断继承的裸 Control 本项目无裸用，
  输入框/下拉/按钮/表格全走主题化样式）。不采用隐式 `TextBlock` 样式——
  样式 Setter 会截断"容器着色→子继承"链（按钮亮字/表格选中亮字会被压回）。
- **登录窗下拉项回归主题**：用户名下拉 `ItemContainerStyle` 原无 BasedOn，
  整体覆盖回系统默认模板（深色下弹层白底刺眼）——补
  `BasedOn={StaticResource {x:Type ComboBoxItem}}`，只留 19px 左缘对齐补丁。
- **弹窗圆角化（8 窗统一骨架）**：`AllowsTransparency=True + Background=
  Transparent` + 外层 `CornerRadius=10` 圆角 Border（底色 `Fresh.WinBg`/
  `WindowBg`）+ 新增 `Fx.WinShadow` 浮层投影（Blur 24/Depth 2，窗根
  Grid Margin=14 留渲染白）；`WinTitleBar` 共享样式与日志窗 `LfHead`
  补顶部 `CornerRadius=10,10,0,0` 贴弧。新弹窗照抄该骨架即可。
- **主窗顶栏对齐 G1 对比稿**：删品牌 chip"固"（对比稿无此元素）；左侧=
  连接灯点+策略+连接状态（对齐稿）；过账/操作员两段状态文本（功能超集，
  稿中无）移到按钮组前弱化显示；按钮相对顺序对齐稿（登录/工单/权限/策略
  在前、【日志】高亮居末段、退出收尾——原"退出"夹在中间）；过账配置/
  IO测试/点表/重新连接/深色为稿后新增真实功能按钮保留。
- **按钮图标化（galaxy 本地资源沉淀，2026-10-29 用户拍板落地）**：新增
  `Geo.*` 图标几何库（App.xaml，17 键）——全部取自 `E:\Project\galaxy`
  （uiverse-io/galaxy 本地镜像）按钮样例内嵌 SVG 的 path（24×24 线性
  风格，来源文件见各键注释），转译 XAML Geometry 原样搬 d；`GhostButton/
  FreshButton` 模板加图标位（`Tag` 挂 `Geo.*` 即显示，`Stroke` 绑定
  `TemplateBinding Foreground` 自动跟随主题前景/悬停色，无 Tag 折叠向后
  兼容）；落点=主窗顶栏 10 钮（深色钮语义即文案不加）+ 各弹窗高频操作
  （保存/激活/删除/添加/读取/修改密码等约 20 处）。资源来源约定写入
  AGENTS.md"UI 资源来源"节：各类 UI 图形资源先翻 galaxy 本地库、缺失才
  上游获取，配色一律换主题语义键。

## V0.0.28（2026-10-29，主窗 OS 标题栏自绘 + 过账配置窗"固化时间单位"截断修复）

背景：V0.0.26 主窗仍是 OS 系统标题栏（顶部 30px 白条与品牌顶栏割裂），
V0.0.27 已把 8 个弹窗统一无边框自绘，主窗作为最后一块补齐；另过账配置窗
"固化时间单位"下拉文案尾部截断（V0.0.26 既有列宽口径）一并修。

- **主窗无边框自绘**：`WindowStyle=None + WindowChrome`（CaptionHeight=44
  对齐品牌顶栏，整条命中拖动 + 双击最大化还原；ResizeBorderThickness=6
  还原态可拉伸；GlassFrameThickness=0 关 DWM 玻璃边）。顶栏功能按钮组末补
  **系统三钮**（最小化 ─/最大化还原 □↔❐/关闭 ✕，新增 `WinSysBtn/
  WinSysClose` 两通用样式——关闭与"退出"按钮同链 Dispose+Shutdown，
  还原图标随 WindowState 切换）；顶栏 `GhostButton` 样式级声明
  `IsHitTestVisibleInChrome`（caption 区内所有按钮可点）；最大化时根 Grid
  按 `SystemParameters.WindowResizeBorderThickness`（已含 DPI 修正）垫回
  边距，防顶栏/工单卡被屏幕边裁切（`ApplyRootMargin`，Loaded+StateChanged
  双锚）。Light/Dark 同构生效。
- **过账配置窗"固化时间单位"行重排**：定宽 220 与 Auto 均被 UniformGrid
  两列式列宽（≈164px）钳住，最宽选项"Seconds（秒，老项目口径）"（自然宽
  ≈206px）尾部截断；该行拆为"标签一行 + 下拉一行"独占整卡宽，Auto 自然
  舒展完整显示（"进站上传时机"行保持两列式不动）。Light 侧该窗布局随之
  微调（用户批准，其余界面 Light 零变化）。
- **DocShot 双主题重拍**：cs-main-idle/flow/flow2/cs-mespost 四张两套均重
  拍归档后仅保留受影响四张入库；Dark 全套像素白区扫描 cs_ 12/12 OK
  （主窗 OS 白条消失，不再计入白区）；gw_* 属程序②浅色窗口固有白底控件
  形态，不在主题跟随范围，与本轮无关。
- 测试 0 改动：全量 342/342 全绿；build 0 警 0 错。

## V0.0.27（2026-10-29，弹窗跟主题第 2 期：Fresh 键板两字典化 + 8 窗无边框自绘 + ListBox 容器换肤）

背景：V0.0.26 主窗双主题完成后，8 个功能弹窗仍是硬编码浅色一套，与 Dark
主窗配色断层。本轮把"弹窗维持浅色"的旧口径**整体废止**：弹窗与主窗同用
Light/Dark 两套主题字典，切主题（V0.0.21 起的顶栏按钮）全程序一动全换皮。

- **Fresh 键板两字典化**：`Brush.Fresh.*` 54 键（输入框底/边框/前景三阶/
  强调/按钮三态/卡片/胜利红/警示橙/点表网格等）收进 `Themes/Light.xaml`
  与 `Themes/Dark.xaml` **同名异值**；`App.xaml` 删除全部固定色键（grep
  0 残留），FreshButton/FreshInput/FreshCombo/CheckBox/DataGrid 等样式
  Setter 全改 `DynamicResource`——弹窗浅色值一字未动（Light 零回归），
  Dark 出一套 G1 深空玻璃同族口径（WinBg=#0F1B30/CardBg=#12203A/
  InputBg=#0F1D33/ButtonHoverBg=#22345A 等）。
- **8 窗无边框自绘统一**：登录/工单/策略/IO 测试/点表/权限/过账配置/日志
  窗全部 `WindowStyle=None` + `WindowChrome`（标题条命中拖动 Caption 34/
  36，ResizeBorder 6 可拉伸，登录窗 0）+ `WinTitleBar/WinTitleText/
  WinTitleClose` 三通用样式；各窗 xaml.cs 加 OnCloseClick。
- **通用控件主题化（App.xaml 隐式样式）**：ComboBoxItem/CheckBox/
  Expander/ToolTip/ListBoxItem/ScrollBar/DataGrid 行列选中 + FreshCombo
  自绘下拉模板（PART_Popup 主题弹层）；**ListBox 容器本体也上隐式样式**
  （缺省 Aero2 呈白底大块——"选中行白底"的表象根因是整框没换肤，策略库/
  设备列表/日志窗一并覆盖）。
- **DocShot 双主题截图 harness**：`DOCSHOT_THEME=Dark/Light` 环境变量
  注入（与 seed ini 主题同源）；run_docshot.ps1 从 App.xaml 摘生成的
  字典剥壳 + 移除内层 MergedDictionaries（相对 Source 在 DocShot 组件
  解析不到），DocShot.cs 直接 pack 加载 CureStation 编译好的主题字典。
  两主题各 20 张全 ALL PASS，Dark 像素级白区扫描除主窗系统标题栏外 0 白。
- **测试 +2**：`ThemeDictionaryTests`（两字典 `x:Key` 集合全等锁键不漂移
  + Fresh 全集两字典齐）；全量 342/342 基线只增不减。

## V0.0.26（2026-10-29，主窗 G2/G1 对比稿一比一复刻）

背景：V0.0.25 方案 D 的双主题是"意译色板"（键都有但视觉与设计稿对不上）。
本轮按 `docs/UI设计_固化架显示区优化_对比稿.html` **一比一复刻**：Light=
G2 浅色渐变浸染 / Dark=G1 深空玻璃舱，两主题截图对照 HTML 逐项迭代贴版。
纯展示层改动，业务逻辑零改动（文案锚点 `SlotStateText`/`NextCloseText` 格式
不动——有测试断言锁死）。

- **主窗全量重写**（`MainWindow.xaml`，对齐 HTML `.g2-*/.g1-*` 直译）：
  - 顶栏合一单条（全宽贴边 44px）：Light=品牌蓝渐变 / Dark=#101A2C 深蓝实底。
    左=chip"固"+连接灯点+策略+连接（* 弹性列完整显示）+过账+操作员；右=功能
    按钮组（登录/工单/权限/策略/过账配置/IO测试/点表/重新连接/退出/深色/
    【日志】高亮 PrimaryGhost）。命令与门禁与旧两段顶栏完全一致；
    GhostButton 圆角 14→4（HTML .btn 直译）。
  - 仓位卡换 **G 卡三段式模板**（makeG 直译）：top=库位码+灯点 / mid=垂直居中
    大数字（17px + "分·%"小字）或状态词 / foot=层名+托盘。**卡内无进度条**
    （HTML G 卡无 bar，V0.0.25 的 4px 卡内进度条删除）；idle/gate 灯点=灰不发光
    （HTML makeG：dot 只在 lampOn 才发光）；Done="✓ 放行"、Alarm="⚠ 占用"
    用触发器字面量（不绑 VM）；Alarm 脉动从整卡改挂 mid 文本（Opacity
    0.7↔1，1.5s）；G1 光斑（CardGlow*）与状态头带同为 Kind 触发器；卡投影
    Fx.CardShadow（Alarm 切红光圈 Fx.CardShadowAlarm）。
  - 统计胶囊行：StatPill 通用样式（18 圆角/padding 11,4），文案对齐 HTML 口径
    （空闲/计时中/待门控/**待取件**（原"放行"）/**占用报警**（原"红灯"））+
    ⚡剩余最短虚线框胶囊（Rectangle StrokeDashArray="3 2" 直译）。
  - 工单双卡（HTML g2-wo/g1-wo 直译）：R/L 各"工位 · 单号"+过账角标
    （PostingEnabled DataTrigger→"过账启用"绿 / 否则灰底"过账未启用"）+
    6px 渐变进度条（R 蓝/L 紫；G1 加霓虹 glow `Fx.WoBarGlowR/L`，Light 同名键
    x:Null=无光）+"已产出 N / 总"（新增 `WoQtySplitConverter` 拆分，VM 零改——
    `SummarizeWorkOrder` 输出格式被测试断言锁死不动）。
- **LogWindow 标题条**换 LfHead 系列（HTML lfhead 直译：渐变头+绿点+白字；
  底边共用 TopbarBorder 键）。
- **VM 三项小改**（`MainViewModel.cs`，废弃直接删·铁律 9）：删 CardState/
  TrayText；加 TrayFoot（"◈ 托盘在"/"无托盘"/"—"）、LayerName（上层/中层/
  下层）、PostingEnabled（工单卡角标，与 PostingText 同两处赋值点）。
- **字典死键清除**：删 PanelGrad/PanelBg2（两字典）与 PanelBorder2（两字典）；
  PanelBg/PanelBorder 仍被 LogWindow 使用保留。
- **测试 +2 例（340 全绿，基线 338+2）**：TrayFoot 三态/LayerName 映射、
  WoQtySplitConverter 拆分与兜底。
- **已知取舍**（对比稿有但 WPF 贴不齐，主动放弃）：空闲"空 闲"字距
  letter-spacing:3px 无 WPF 等价物，用字面空格占位；G1 卡 text-shadow 光晕
  （XAML 文本投影成本高、增益小）放弃。
- **冒烟踩坑沉淀**：PowerShell 5.1 `Set-Content -Encoding UTF8` 写 UTF-8 带
  BOM，kernel32 读 ini 时 BOM 破坏首节名 → `[setting] Theme/Simulate` 全落
  缺省（改 ini 必须无 BOM 写，`[System.IO.File]::WriteAllText` + UTF8Encoding
  ($false)）。
- **验证**：`dotnet build` 0 警告 0 错误；`dotnet test` 340/340 全绿；
  GUI 冒烟双主题截图对照（Light=G2 / Dark=G1 均贴版，mock 点表自愈 60 卡）。

## V0.0.25（2026-10-29，程序①主窗方案 D 重画 + 双主题 + 日志悬浮窗）

背景：程序①主窗沿用骨架期灰色网格，信息密度与观感落后于拍摄设备实景。
本轮按 docs/UI设计_固化架显示区优化_20261029.md 拍板的**方案 D（紧凑网格
+ 下部信息带）**全量重画主窗，并落地**双主题切换**与**日志/控制台悬浮窗**。

- **方案 D 五段布局**（`MainWindow.xaml` 全量重画）：品牌条（品牌蓝渐变）/
  运行条（连接状态 + 过账 + 操作按钮）/ 统计条（五态 pill + ⚡剩余最短）/
  固化架分组（双架纵向堆两组，单架视觉不变）/ 工单带（R/L 双工位纪要，
  LastWriteTime 变了才重读工单簿，500ms 同拍不反复碰盘）。卡片换新模板：
  顶部 5px 状态渐变头带 + 状态浸染底/描边 + 六态 Kind（Idle/Gate/Curing/
  Done/Alarm/NotConfigured，`RackSlotViewModel` 新增，老 CardState 保留），
  计时中显示剩余分钟大数字 + 4px 进度条（`SlotProgressBar` 模板，
  PART_Track/PART_Indicator）；脉冲动画仅挂 Alarm 卡。行优先集合契约不动。
- **双主题**：`Themes/ThemeManager.cs`（ParseTheme 纯函数 + ApplyTheme 换
  MergedDictionaries[0]）+ `Themes/Light.xaml`（G2 浅色渐变浸染，缺省）/
  `Themes/Dark.xaml`（G1 深空玻璃舱）——两字典语义键同名异值（约 60 个
  `Brush.*`），主窗/日志悬浮窗全键化 DynamicResource 取色，窗体 XAML 零
  主题分支；`[setting] Theme` 落盘（缺省 Light、非法回 Light，主窗右上
  【深色/浅色】按钮切换即写回，App.OnStartup 按 ini 应用）。**其余功能弹窗
  维持浅色**（`Brush.Fresh.*` 固定键收 App.xaml 主字典，切主题不影响），
  弹窗随主题属第 2 期。
- **日志/控制台悬浮窗**：主窗日志带移出 → 顶栏【日志】按钮（L1+ 门禁）
  弹出非模态悬浮窗 `LogWindow`（右下角定位、Owner=主窗、`DialogService`
  静态单例防重复开）：左栏操作日志流（`LocalLogService.Written` → 无锁入队
  → 100ms 批量搬运，最新在上封顶 200 条），右栏系统状态卡（打开一刻定格
  快照，含当日日志目录路径）。锁内事件"轻量投递"红线以 ConcurrentQueue
  落地；关窗 Detach 退订防悬挂。
- **统计纯函数下沉 Core**（可测）：`SlotStatistics.Count`（五态计数）/
  `NextClose`（⚡剩余最短库位）；主窗工单带文案映射 `SummarizeWorkOrder`
  纯静态函数。测试 +23 例（338 全绿，基线 315 只增不减）。
- **crash 修复（关键）**：`ProgressBar.Value` 默认双向绑定，绑到 VM 只读
  属性（`ProgressPct`/`WorkOrderPctR`/`WorkOrderPctL` private set）在
  500ms 刷新首次给值时抛异常——现场表现为启动后报"无法对只读属性
  ProgressPct 进行 TwoWay 绑定"错误弹窗（无人点框时 fail-fast 0xC0000405，
  事件日志伴生 TextShaping.dll 栈溢出假象）。三处绑定补 `Mode=OneWay`。
  教训沉淀：**给只读 VM 属性绑 RangeBase 类控件（ProgressBar/Slider/
  ComboBox.SelectedItem）必须显式 Mode=OneWay**。
- **配置样例同步**：`config.sample.ini` 新增 `[setting] Theme=Light`（铁律 8）。
- **验证**：`dotnet build` 0 警告 0 错误；`dotnet test` 338/338 全绿；
  GUI 冒烟双主题截图目检（Light/Dark 各 30 卡与双架 60 卡两版）。

## V0.0.24（2026-10-29，项目更名——PlcMesBridge → CureLine）

背景：仓库/解决方案/共享库的历史名 PlcMesBridge 源自 VB 老项目 PLC_ReadData 的
"PLC 桥接 MES"定位。项目重心早已是**固化产线设备端软件套件**（程序①固化程控 +
程序②整线 CIM 网关），PLC/MES/Bridge 字样都不再准确概括。随远端仓库同名变更，
全仓库统一更名为 **CureLine**（固化产线；与程序① CureStation 同词根，
"站∈线"语义自洽，甩掉所有 PLC 残留）。

- **改名范围**（git mv 全程保留历史）：`PlcMesBridge.slnx` → `CureLine.slnx`、
  `src/PlcMesBridge.Core` → `src/CureLine.Core`（工程文件同步更名）、
  `tests/PlcMesBridge.Tests` → `tests/CureLine.Tests`（工程文件同步更名）；
  全部 namespace/引用/文档同步（`PlcMesBridge.Core.*` → `CureLine.Core.*`、
  `PlcMesBridge.ViewModels` → `CureLine.ViewModels`、`PlcMesBridge.Tests` →
  `CureLine.Tests`），共替换 119 个文件。
- **补上 V0.0.21 刻意不动的两样**（当时唯一悬留)：共享库/测试工程名与解决方案
  文件名本轮一并更名完毕，仓库内自助检索已无 PLC 字样的现役标识。
- **远端仓库**：`lq700212/PLC_ReadData` → `lq700212/CureLine`（GitHub 仓库改名
  后旧地址自动重定向；本地 remote url 已同步更新为新地址）。
- **现场无感**：exe 名不变（`CureStation.exe`/`CimGateway.exe`）、运行时落盘
  （config/DataBase/log）与仓库名无关，现场无需迁移任何数据或配置。
- **刻意不动的两处字面量**（继承并固化 V0.0.21 的盐值纪律）：
  `PasswordHasher.Pepper = "PlcMesBridge.v1::field-panel"`、
  `RememberMeProtector` 熵 `"PlcMesBridge.RememberMe.v1"`——它们是内部盐值/
  DPAPI 熵不是身份标识，改动=现网 users/operators 全部哈希复核失败（无人能登录）
  + "记住密码"已存密文失效；两文件注释均已写明缘由，后续维护者勿手痒。
- **历史严格不动**：CHANGELOG 历史条目、各处"原名 PlcMesBridge"括号注、
  docs 施工文中的历史称谓保持原样（git 考古与现场旧文档对照不受影响）。
- **验证**：`dotnet build` 0 警告 0 错误，`dotnet test` 315/315 全绿
  （基线只增不减）。

## V0.0.23（2026-10-29，培训文档套装 6 份——两程序全量交付件）

背景：交付清单缺客户可读的三档文档（操作员/客户技术工艺/内部）。
本次全流程跑通培训文档生成：盘点权限口径 → 截图 harness 实拍 →
分段写作 → 核验全绿 → PDF 转换，沉淀成两程序各三份共 **6 份 md + 6 份 PDF**。

- **6 份文档**（`docs/`，PDF 在 `docs/pdf/`）：
  程序①固化程控（操作员 L1 视角 / 客户技术工艺 L3 视角 / 内部全量）+
  程序②整线网关（操作员 / 客户工艺 / 内部全量）。
  **权限可达铁律**：程序② dev 专属页（网关设置/网关配置窗）在其中
  4 份客户向文档**零出现**（正文禁词双保险 + 截图 `gw-plcconfig.png`
  仅内部手册引用——`tools/DocShot/check_docs.py` 断言锁死）。
- **截图 20 张**（`docs/images/`，`cs_*`=程序① 12 张 + `gw_*`=程序② 8 张）：
  离屏 WPF 拍摄 harness（`tools/DocShot/`，PrintWindow 含标题栏 +
  RenderTargetBitmap 兜底 + 宽高/像素指标三道 R3 断言）——
  Mock 种子配置自动注入（演示数据注明）、关窗确认弹窗链路全程绕开
  （主窗 Hide+Environment.Exit 收尾）、演示掉线时段自动避开。
- **核验脚本**（`tools/DocShot/check_config.py` + `check_docs.py`）：
  6 份文档 H1/必含截图/白名单引用/客户向禁词/内部版全量图 5 道闸，
  `--pdf` 追加 PDF 存在性 + >50KB 防空渲染；**check_docs: ALL PASS (md+pdf)**。
- **PDF 转换脚本**（`tools/DocShot/md_to_pdf.py`）：markdown→HTML→
  Edge headless 打印（A4/微软雅黑/print-color-adjust 保色、中文文件名
  经 ASCII 临时名双保险、临时 HTML 转完即删）。
- **README**：目录节补培训文档条目 + 测试总数口径修正（223→315）。
- **测试零改动**：本轮只加 `tools/Docs*`（不进 slnx、不进 git 的
  bin/obj/seed/runner 跑完即删）；src 零触碰，315/315 保持全绿。

## V0.0.22（2026-10-29，整线网关参数全配置化——P2.2 联调预备）

背景：P2.2（6 接口迁移与整线联调）卡在等 D/R 终版地址 + CIM W68 终版寄存器
表。盘点发现 URL/触发字/6 组地址束/DataLength/字节序**早已 ini 可配 + 配置窗
可编辑 + 保存热生效**，真正残余硬编码只有两处——本次补齐，W68 终版到位后
**改配置即可，代码零改动**（用户拍板"做成动态可配置，通用性更强"）。

- **DATA 分段偏移配置化**：API0030/0031 返回 DATA 三段拆写（DATA/+30/+60）
  的偏移做成 `[MES] DataSegmentOffsets`（缺省 "30,60"=老项目口径，须 2~8 段、
  每段 1~65535；**任一非法整体回缺省并回写 ini**，不做部分生效防现场配一半）。
  `MesConfig.DataSegmentOffsets` + `MultiMachineGateway.WriteDataSegment`
  改读配置；`ShiftAddr` 算法本体不动（heritage 锚点）。
- **扫描周期配置化**：网关触发轮询间隔 200ms 硬编码 → `[setting]
  ScanIntervalMs`（钳制 50~5000，越界回写钳制值）；`StationGateway.Loop`
  每次 Sleep 读静态值——配置窗保存 `AppConfig.Load()` 后**即时热生效，
  无需重连**。
- **配置窗补两个输入**：接口页"数据长度"行旁加"分段偏移"（ToolTip 口径
  说明）；多机页"全部测试"行前加"扫描周期ms"。校验与 AppConfig.Load 同
  口径双保险（窗拦一道、Load 兜底自愈）。
- **刻意不做（过度设计防线）**：① 触发判定值（=1）不配——CIM 触发协议
  约定，配置化无意义；② 接口数量/schema 不配——6 接口报文模型是 CIM W68
  约定，真变了本来就要改代码（ValidateJson switch + MesModels）；③ 每机台
  独立地址束不配——8 台 PLC 布局相同是整线网关前提（老项目口径），真有
  差异再立项。
- **测试 +7（308→315）**：偏移/周期加载缺省自愈、合法照读、非法整体回缺省、
  网关自定义偏移拆写（旧偏移地址不写）、配置窗 VM 回显/保存热生效/非法拦；
  `TestScope` 静态快照纳入两个新静态（防用例间污染）。顺带清了上轮遗留的
  `IoTestViewModel.StopSweep` CS8602（全量重建才暴露的可空流分析告警）。
- **界面名去 PLC 化（V0.0.22 补丁，用户拍板）**：程序②已定名 CimGateway，
  界面框架名跟着定位走——主窗标题"PLC通信"→**"CIM通信网关"**、设置菜单
  "PLC设置"→**"网关设置"**、配置窗"PLC配置"→**"网关配置"**、页签
  "多机PLC"→**"机台连接"**、机台面板心跳 ToolTip→"通讯心跳"；英文词条
  同步（CIM Gateway/Gateway Settings/Gateway Config/Stations）；桌面快捷
  方式默认描述跟主窗标题。**刻意保留**：日志内文"连接PLC成功"等（描述的
  就是 PLC 连接行为，属实）与代码标识符（PlcConfig* 类型名）；LanguageService
  中的死词条（连接PLC/PLC心跳/单机PLC/运行模式等，单机链路遗留零调用）
  留待后续大扫除。
- **验证**：`dotnet build` 0 警告 0 错误；`dotnet test` 315/315 全绿；
  Simulate=1 冒烟见配置窗两新输入；主窗标题"CIM通信网关"截图目检通过。

## V0.0.21（2026-10-29，程序②改名 CimGateway 定名）

背景：拆分设计里程序②的定位就是 **CIM 整线过账网关**（Phase 2 目标命名
CimGateway），但目录/工程/exe 一直叫 PlcMesBridge，与"固化单线"和"整线总账"
的分工容易混淆——按用户拍板正式改名定名。**纯身份改名，业务零改动**。

- **改名范围**：目录 `src/PlcMesBridge` → `src/CimGateway`（git mv 保留历史）、
  工程文件 `CimGateway.csproj`（显式 `RootNamespace`/`AssemblyName`=CimGateway，
  exe 产出即 `CimGateway.exe`）、程序②内全部 namespace（`PlcMesBridge`/
  `.ViewModels`/`.Controls` → `CimGateway.*`）+ 10 个 XAML 的 `x:Class`/
  `clr-namespace`、解决方案条目与测试工程 `ProjectReference`。
- **刻意不动的三样（防误会也别改坏）**：① 共享库 `PlcMesBridge.Core` 工程
  与 namespace 整体不动（基建下沉既定约定，两程序 + 测试零感知）；②
  `PasswordHasher` 的 Pepper 与 `RememberMeProtector` 的熵串仍含 PlcMesBridge
  字样——**密码学派生常量，改动即现场已存密码哈希/记住密文全部失效**，
  它们是内部盐值不是身份标识；③ 解决方案文件名 `PlcMesBridge.slnx` 保留
  （对应仓库名 PLC_ReadData，是"整个仓库"的名字，不是程序②的名字）。
- **顺带**：`DesktopShortcut` 快捷方式兜底名 "PlcMesBridge" → "CimGateway"
  （与 exe 名对齐，测试断言同步）；文档口径统一（README/AGENTS/重构设计
  全部 `src/CimGateway` 路径 + 改名说明）。
- **验证**：`dotnet build` 0 警告 0 错误；`dotnet test` 308/308 全绿；
  Simulate=1 起 `CimGateway.exe` 冒烟（进程存活 + 主窗 8 机台面板正常 +
  DataBase 自建落盘）。

## V0.0.20（2026-10-28，双固化架 60 仓位 + 待定项全配置化 + 登录/权限窗美化）

背景：客户现场可能出现**一台工控机接两台固化架**（每台 10 站×3 层=30 仓位，
合计 60 卡），要求主窗同时显示、布局可配置兼容；同时用户要求把"未完成无法
确定"的现场校准项尽量全部做成傻瓜式配置（部署人员点点鼠标，几乎不改代码）。
顺带：登录窗参考 HJVision 登录页布局重做（配色仍按本项目 Fresh 风），权限
管理窗按钮语义色化。

- **双架主窗布局（上下分组）**：`MainViewModel` 新增 `RackGroups` 分组视图
  （`RackGroupViewModel`：标题"N号固化架"/组内行优先卡列表/列行数/标题条
  显隐），全局架号每 10 站切一组（1~10=1号架、11~20=2号架，与
  `SlotLocationCode.RacksPerRow` 同源）；`MainWindow.xaml` 主内容改绑分组
  ——外层 `UniformGrid Rows=GroupCount` 纵向均分铺满，每组带标题条 + 组内
  10×3 网格；**单架分组数=1 且标题条隐藏，视觉与旧版完全一致（零回归）**。
  平铺 `Slots` 集合与行优先契约原样保留（回归锚点不动），组内卡片是同一批
  实例（引用共享，500ms 一遍刷两组同步）。
- **客户库位编码双架口径**：`SlotLocationCode` 新增 `RackGroupOf`/
  `StationInRack`/`EncodeInRack`——库位标签（Date Matrix）贴在每台架自己的
  仓位上，每台架各自独立一套 A01~J12，全局架号按**架内站号**换算（架 11
  层 1 → A01），归属靠分组标题区分；`Encode`/`TryDecode` 本体（客户约定
  锚点）不动，单架两口径完全等价。卡片 `Code` 改走 `EncodeInRack`。
- **双架接入配置化（点表窗点点鼠标）**：① 模板生成加"起始架号"参数
  （`BuildDefaultTemplate` 缺省 1，第二台设备填 11 即生成架 11~20，设备内
  地址换算不受影响）；② 点表校验"语义唯一"提升为**跨设备全场查重**——两台
  耦合器撞架号保存前拦下（快照按语义键合并多台设备，撞号会同键互相覆盖）；
  ③ 点表窗新增"设备高级参数"折叠区（端口/从站号/DI·DO 起始地址/块跨度/每块
  点数/超时/轮询周期/输入·输出取反）——此前这些只能手编 pointtable.json，
  现场校准全 UI 化，地址文本支持 `0x` 十六进制与十进制两种写法。
- **双架过账工位映射**：`[CuringMes]` 新增 `RackSides`（"11-20:L" 架号段:
  工位，分号多段，非法段忽略；空=全用 Side，单架零感知）——自动进/出站按
  全局架号查映射定工位槽；静态参数新增 `MacNo_L`/`MacLocNo_L`（L 工位专用，
  留空回落主值）；物料上传不走映射（按钮工位红线不变）；过账配置窗加对应
  输入框。报文无架号字段（批次级过账口径不变），顶栏状态文本带架号可追溯。
- **字符串字节序配置化（程序②，W68 联调预备）**：`[setting] StringByteOrder`
  （BigEndian=老项目口径缺省 / SwapBytes=CIM 侧低字节在先）——
  `ModbusStationClient` 新增 `SwapStringBytes` 开关 + `SwapPairs` 纯函数，
  ReadString/WriteString 按开关字节对交换，现场校准零改代码。
- **登录窗重做**（`CureStation/LoginWindow.xaml`，布局参考 HJVision 登录页、
  配色按本项目 Fresh 蓝系）：无边框窗 + 蓝色品牌标题条（拖动/× 关闭走
  CancelCommand）+ 居中横幅 + 左标签右输入（新增 `FreshInput`/`FreshPwdInput`
  统一输入框样式：圆角 4、聚焦变主蓝边）+ 错误提示条（Tip 非空才显示）+
  底部按钮行（登录=新增 `FreshPrimaryButton` 实色蓝、取消=次级）；键盘链
  用户名回车→密码框、密码回车→登录、Esc→取消。**VM 与门禁链零改动**
  （PasswordChanged 转交/RequestClose 挂 DataContextChanged/Level·LoginName
  输出原样）。`FreshButton` 升级带圆角+悬停反馈模板（全局观感统一）。
  **补丁（2026-10-29）**：输入框模板裁字修复——PART_ContentHost ScrollViewer
  不得设 `VerticalAlignment=Center`（会收缩内容宿主、裁掉文字下半截），
  改 Stretch 填满 + 控件 `VerticalContentAlignment=Center` 居中，Height 加到 32。
  **功能对齐 mFormLogin（2026-10-29 补丁，参考 HJVision mFormLogin 功能清单）**：
  ① 登录窗内置**修改密码面板**（登录 ⇄ 改密双面板同窗切换，横幅随面板换文案）
  ——四道闸：账号在册（`OperatorStore.Exists` 新增）→ 原密码验对 → 规则
  （≥6 位 + 不得与旧相同，走 `PasswordHasher.ValidateNewPassword`）→ 两次一致，
  过了 `SetPassword` 写盘即生效，成功回登录面板 + 绿色成功提示条（错误红条/
  成功绿条随 `TipIsError` 切换）；② **记住密码 + 密码跟随账号**（复用主程序
  同款 `RunModeSettings` 记忆件：DPAPI 密文存 config.ini，ini 里永无明文）
  ——分账号各记各的，用户名改谁密码/勾选跟谁；登录成功落盘（勾记住存本户、
  没勾清本户），改密成功同步新密码到记忆；③ **用户名下拉=在册账号实时表**
  （`ListUsers`，比 mFormLogin 的登录历史文件干净：无已删账号残留零新存储）；
  ④ 键盘链对齐 mFormLogin 矩阵（View 层 PreviewKeyDown 统一处理，按钮不用
  IsDefault/IsCancel 防双面板吃错回车；下拉展开时回车/Esc 放行给 ComboBox）：
  登录面板用户名回车→密码框、密码回车=登录、Esc=关窗；改密面板三框回车依序
  跳框、确认回车=保存、Esc=回登录面板。冒烟走通全链：改密→新密码登录→
  记住回填（重开窗勾选自动勾上）→改回初始密码。
  **UI 微调（2026-10-29 二轮）**：① 登录窗删三处文本——副标题"四级操作员
  登录（LEVEL.1~4）"、级别说明行、标题条"操作员登录"文字（蓝条+× 保留，
  拖动/关闭不受影响）；② 用户名下拉编辑框/下拉列表项（`ItemContainerStyle`
  Padding 补 19px）/密码框三处文本左缘对齐（放大截图逐像素核对）；③ 主窗
  顶栏登录态改"**管理员：admin**"格式（`OperatorLevelInfo.ShortName` 级别
  短名开头，不带"操作员"前缀、不带 LEVEL 字样；级别全名只在权限管理窗展示）；
  ④ 顶栏连接状态文本去掉 40 字硬截（骨架期防挤残留，* 弹性列本不挤按钮），
  完整显示 + `TextTrimming` 极窄兜底 + ToolTip 悬停看全文。
  **工艺策略预置库 + 可视化画布 + IO 通讯测试窗（2026-10-29 二轮）**：
  ① **预置策略库**：`CuringPolicy.IsPreset` 出厂模板标记（老 JSON 无字段
  缺省 false=全按自定义，兼容零迁移）；缺省库 6 策略——"自定义"（激活）+
  5 个预置样例（标准 120/快速 60/深度 240 带门控/分层固化演示每层覆盖
  90·120·150/特殊仓位示例演示仓位覆盖 3-2=45·7-1=180）。预置策略可选中
  查看/编辑参数，但**保存/激活/删除一律拦下**（激活只认自定义——预置是
  起点模板保证可回溯），唯一出口=【套用为自定义策略】（编辑内容整体替换
  写入"自定义"并激活，对齐 AgingTestSystem 重名覆盖语义；先改副本：草稿
  进库校验通过才落选中对象，改名撞车不污染原策略）。开窗默认选中激活
  策略（新库=自定义）。② **仓位时长可视化画布**（策略窗底部）：30 格
  （架×层，与主窗网格同源，双架点表自动铺 60 格）按解析时长四档着色
  （绿<60/黄 60~119/橙 120~179/红≥180）+ 图例；**拖动平移 + 滚轮缩放
  （鼠标锚点，0.4~4.0）+ 双击复位**（View 层 RenderTransform，业务零
  耦合）；编辑全局/每层/仓位任一时长实时反映（数字错兜底照画）。
  ③ **IO 通讯测试窗**（顶栏"IO测试"入口，L3+；移植 AgingTestSystem
  通讯测试思路并通用化）：通道清单完全来自点表（界面可配——换项目/
  换耦合器零代码）；仓位卡网格与主窗同布局，DI 只读状态灯（500ms 快照
  刷新）+ DO 点击灯钮（Task.Run 后台写，真机走总线 RMW 不误伤同寄存器
  其它通道；写入中防抖；失败弹回真实读数不误导）；读取状态/全部关闭/
  **一键遍历**（500ms/路跑马灯逐路点亮验接线，运行中按钮变"停止遍历"，
  停止自动全关）；共享主窗 `IPointTableBus` 连接（不另建 TCP，事件桥接
  进日志，关窗 Detach 退订）。④ 全项目输入框/下拉框统一 32 高与按钮
  对齐（App.xaml 新增 `FreshCombo`，六窗 TextBox/ComboBox 批量套
  FreshInput/FreshCombo）。测试 287→308（+21：预置库/套用链/三拦截/
  先改副本防脏/预览解析与分档/老 JSON 兼容 13 + IO 测试铺格/快照三态/
  写点回显/失败弹回/防抖/全关/遍历启停/事件桥接与退订 8）。
- **权限管理窗语义色**：按钮编排参考用户管理页——新增=实色蓝、改级别=次级、
  重置密码=绿（`FreshSuccessButton`）、删除=红（`FreshDangerButton`），补
  ToolTip；布局与逻辑不动（明文密码框维持现状，改 PasswordBox 属单独任务）。
- 测试 248→287（+39：库位编码双架口径 13 + 双架分组/单架回归 3 + 跨设备
  查重与 rackStart 模板 3 + RackSides 解析与端到端 12 + SwapPairs 3 + 登录
  记忆/跟随/改密链 5，含各既有回归）；构建 0 警告 0 错误。

## V0.0.19（2026-10-28，主窗仓位布局对齐机台实景 + 客户库位编码）

背景：客户给定《自然静态养护(24H)库位编码表》（Date Matrix 格式：10 站一排
A~J × 上中下 3 层，编码 = 列字母 + 「列序+层序−1」两位数字，如 A01/J12），
主窗 30 张仓位卡要求与现场机台编排一致（三排十站），且后续有扫码绑定工序。

- Core 新增库位编码换算（`Curing/SlotLocationCode.cs`）：架×层 ↔ 库位编码
  互转（`Encode`/`TryDecode`），常量 10×3 即客户编码表口径；收在 Core 是为
  扫码绑定预留同源入口——界面显示与将来扫码绑定同一套换算，防口径分叉。
  越界（点表绑 >10 架 / >3 层）给占位码 `R{rack}L{level}`，不抛异常不猜码。
- 主窗布局重排（`CureStation/MainWindow.xaml` + `MainViewModel.BuildSlots`）：
  集合改**行优先**（先层后架：上层 10 站一排 → 中层 → 下层），UniformGrid
  Columns/Rows 绑 VM 新增 `RackCount`/`LevelCount`——三排十站与机台实景
  一致；卡片主标题改库位编码（架层辅助小字），新增状态底色（红/黄/绿/空闲
  四态 DataTrigger）与三色灯状态点；托盘/光栅信息保留（光栅弱化为小字）。
- 屏幕适配：默认最大化启动（`WindowState=Maximized`），卡片不设固定宽高、
  随窗口拉伸均分（大屏铺满/小屏压缩，`MinWidth=1200`/`MinHeight=600` 兜极
  小屏），卡片内容垂直居中。
- 测试 223→248（+25：`SlotLocationCodeTests` 24 例——编码表逐格对照/全表
  唯一/往返反解/非法拒收 + VM 布局契约 1 例——行优先顺序/RackCount/
  LevelCount/编码首末卡）；构建 0 警告 0 错误；GUI 冒烟通过（Simulate=1
  全屏截图：三排十站、编码 A01~J12、演示流转黄底计时卡与灯点正常）。

## V0.0.18（2026-10-28，P3.2 后半：单线过账全配置化）

背景：程序①固化程控接 MES 上报（复刻老项目 `PLC_ReadData` 单机固化收料的
"装载/卸载/资料获取"命令字链路）。**CIM W68 终版未定 → 全部不确定项做成
可配置 + 界面化**（用户口径：现场"点点鼠标，配置下就结束"，代码零改动）。

- Core 新增过账配置模型（`Curing/CuringMesOptions.cs`）：`config.ini [CuringMes]`
  节——总开关 Enabled（缺省 0=关）/工位 Side（R/L）/固化时间单位 TimeUnit
  （Seconds=老项目口径/Minutes）/进站时机 PostInAt（Arrive=托盘到位/Start=
  开计时）/中途取件口径 PostAbortOut（缺省 1=老项目 Case3 照常传出站）+
  静态参数五件（MAC_NO/MAC_LOC_NO/PLANT/PRA_CODE/CHECK_RESULT，留空回退
  `mes_params.json` 记忆值）；缺键回填缺省（IniFile 自愈同款）。
- Core 新增过账服务（`Curing/CuringMesPoster.cs`）：状态机边沿 → MES 报文。
  * **触发映射**（老项目命令字 → IO 边沿）：托盘到位=进站（API0030 ACTION=I，
    老项目"装载"）；托盘离开=出站链（先 API0027 固化时间——外层数组、
    PRA_Value 按单位配置，后 API0030 ACTION=O，老项目顺序）；出站被 MES
    接受（STATUS=1）→ 对应工位"已生产数量"+1 落盘（0027 失败只报警不挡
    累计——出站才是过账完成标志）。
  * **WaitingGate 离开补出站**：Arrive 口径下进站已发，固化 0 秒补出站
    （有进必有出）；Start 口径没发进站则出站也不发（自洽）。
  * **发送门槛双保险**：总开关开 且 接口 URL 非空 才发——现场没配 MES 不
    产生网络请求；失败只记 MES 日志 + 主窗顶栏状态文本（**不弹窗不重传**
    ——老项目写 PLC 报警位+弹窗，新项目点表只有三色灯，差异已登记）。
  * **线程模型**：四入口全 Task.Run 后台 + 最外层 try-catch 兜底（状态机在
    _sync 锁内调本类方法，方法体只投递不等待，绝不阻塞程控——铁律 2）。
  * **热更新**：`UpdateOptions` Volatile.Write 换引用——配置窗保存即生效，
    不重启不重建不重订阅。
  * **BC_NO=工单批次物料条码**（批次级过账）：IO 耦合器方案无字符串寄存器
    读产品 ID 通道，板级上报走程序②整线网关（架构差异已登记）。
- `SlotCuringMachine` 挂三事件（TrayArrived/CuringStarted/TrayLeft，带相位
  与已固化秒数）：**只发"真实边沿"**——重启对齐（AlignFromSnapshot）不发，
  防 MES 重复过账；事件在 _sync 锁内触发，**红线=处理器禁止同步回调状态机**
  （Poster 内部 Task.Run 立即返回）。
- CureStation 装配：App 启动 `AppConfig.Load()`（[MES] URL + 参数记忆）；
  主窗建 Poster + 订阅状态机事件（创建处一次，重连 Attach 不重复订阅）+
  顶栏过账状态文本 + "过账配置"按钮（L4 门禁，保存后热更新 + 顶栏刷新）。
- 新增过账配置窗（`MesPostConfigWindow`，L4）：开关/工位/单位/时机/中途取件/
  静态参数五件/三接口 URL 一窗全改；URL 格式校验（http/https）→ 写 ini →
  MesConfig 本进程立即生效；右列口径说明（现场人员看得懂）。
- 工单窗上传接线（API0032 物料上传，对照 HMI"批次物料上报"）：R/L 各一
  按钮，**先保存工单再后台提交**（把刚录条码落盘，过账现读盘上工单）；
  按钮可用性=过账服务已装配，使能校验 Poster 里再查一道（双保险防绕过）；
  **上传按按钮工位取槽**（不走全局配置 Side——自动进/出站才用配置工位）。
- `config.sample.ini` 加 `[CuringMes]` 节注释样例（铁律 8）。
- 测试基线 201 → 223（+22：`CuringMesPosterTests` 13 例——进站报文/Start
  时机/空途程跳过/出站链+累计/分钟换算/MES 拒绝不累计/WaitingGate 补出站/
  中途取件开关/Side=L/开关关/URL 空/物料上传+使能关/PostingChanged；
  `SlotCuringMachineTests` +3——三事件真实边沿发/对齐不发/门控放行触发/
  离开带相位与秒数；`CureStationViewModelTests` +6——工单上传先保存再触发/
  无服务按钮禁用/过账配置往返与 URL 校验/主窗过账配置门禁与热更新）。
- 验证：构建 0 警告 0 错误，测试 223/223；GUI 冒烟通过（Simulate=1 起
  CureStation.exe：三 json 自愈落盘 + Mock 流转触发状态机计时/取件日志 +
  出站链过账门槛日志"总开关未启用"——状态机→Poster→门槛全链路真进程打通）。

## V0.0.17（2026-10-28，P3.2 前半：四级权限 + 登录 + 工单信息页）

背景：P3.2 拆两半——工单页/权限页不依赖真机先做；单线过账（复用 MES 层
与 16 字段参数记忆）等 CIM W68 终版一起动。对照 `docs/参考界面/` 两张 HMI
（工单信息页 / 权限管理页）落地。

- Core 新增四级操作员账号体系（`Security/OperatorStore.cs`）：
  * `OperatorLevel.Level1~4`（操作员/班长/工程师/管理员，对照 HMI LEVEL.1~4，
    数字越大权限越高）；`operators` 表与 PLCtable 同库（备份拷一个 db3 全带走），
    密码哈希复用 PasswordHasher（PBKDF2 同款锁芯）。
  * **自建表不复用主程序 users 表**：两程序分机部署，账号是各程序私有资产
    （与 IDialogService"不下沉"同理）；主程序 admin/dev 零影响。
  * **防锁死红线**：最后一个 LEVEL.4 删除/降级一律拒绝——现场永远留一把
    最高权限钥匙；未知级别文本按 L1 兜底（安全侧：错降无害错升危险）。
  * 播种：空表播一个 L4 `admin`（初始密码 123456 只在 App 启动一处，上线必改）。
- Core 新增工单模型（`Curing/WorkOrderStore.cs`）：`config/workorder.json`
  ——R/L 双工位各 { 途程单号 RC_NO / 预设数量 / 已生产数量 } + 员工工号
  EMP_NO + 物料条码 BC_NO + 制程代码 PT_NO×2 + 物料上传使能。字段名与
  MesParamStore 16 字段刻意对齐（过账映射靠它）；运行时数据非配置，缺/坏
  回 null 自愈空工单，首次保存才落盘。
- CureStation 新增三窗（照点表/策略窗模式与 XAML 纪律）：
  * **登录窗**：四级操作员验证，级别带出做门禁依据（PasswordBox 事件转交
    同主程序 workaround）。
  * **工单信息窗**：R/L 双工位 + 基础信息 + 批次物料 + 制程代码，计数清零，
    保存落盘；**门禁在编辑区**——途程/数量/清零 L2+、制程代码 L3+、员工工号/
    条码 L1+，级别不够的编辑区禁用且 Flush 兜底回原值（防绕过界面直改）。
  * **权限管理窗**：账号列表 + 新增/改级/改密/删除，防锁死错误弹框展示。
- 主窗接线：顶栏加"登录/工单/权限"入口与操作员展示；**门禁统一出口**
  `Gate(级别, 功能)`——未登录先拦、级别不够提示所需级别；工艺策略 L3+、
  点表配置 L4+（登录语义变化：主窗功能入口现在必须先登录）。
- 顺手修 V0.0.15 遗留 bug：主窗顶栏"工艺策略"按钮 Grid.Column 与连接文本
  重叠（冒烟只看进程存活没看布局细节）；本轮顶栏重排一并修正。
- 测试基线 184 → 201（+17：OperatorStore 7（播种/验证/增删改/防锁死/级别
  工具）+ WorkOrderStore 3（往返/自愈）+ VM 7（门禁/登录/工单门禁与往返/
  权限管理往返））；既有用例两处适配：策略窗用例补登录（门禁生效）、
  MockBus 写点断言改"事件序列存在"（自动演示线程并发边沿的竞态安全）。
- 验证：构建 0 警告 0 错误，测试 201/201；GUI 冒烟通过（建库 + operators
  播种 admin/Level4 + 进程存活）。

## V0.0.16（2026-10-28，P3.1 补充：计时状态持久化做成可配置）

背景：V0.0.15 交付时"计时状态不持久化（断电重计）"登记为报价加价点；用户
拍板做成**可配置**——开关放工艺策略上（`CuringPolicy.PersistMinutes`，缺省
关=行为与 V0.0.15 完全一致），现场按工艺口径自行决定是否断电续算。

- `CuringPolicy` 新增 `PersistMinutes` 开关（跟激活策略走：热切换策略即切换
  持久化行为，无需重启；缺省 false=宁可重计也不放行没固化够的货）。
- Core 新增 `Curing/CuringStateStore`：`config/curingstate.json` 读写（运行时
  数据非配置——现场自动生成、不入库、删了即回退重计口径）；记录恢复所需
  最小集（仓位/相位/起点墙钟/锁定时长）。
- `SlotCuringMachine` 挂持久化：三个状态变化点（开计时/到点放行/取件清空）
  全量重写状态文件（文件几十行、边沿级频率，比定时落盘简单且不丢边沿）；
  `AlignFromSnapshot` 对齐时开关开则读记录续算——**断电期间流逝的时间自然
  计入固化时长**（Curing 按记录起点续算，Done 直接恢复绿灯）；没记录/开关
  关/文件坏 → 兜底重计，永不卡流程。WaitingGate 不落盘（没开计时，重启
  重走门控）。落盘失败只记日志下次再写（持久化是加分项不是命脉）。
- 工艺策略窗编辑区加"断电续算"勾选框（含说明文字，Sync/Flush 往返）。
- 测试基线 178 → 184（+6：持久化开计时/到点落盘、重启续算剩余分钟、
  Done 恢复绿灯、取件清记录、开关关零落盘且无视旧记录、坏文件兜底重计；
  VM 往返断言并入既有保存用例）。
- 验证：构建 0 警告 0 错误，测试 184/184；GUI 冒烟通过（旧策略文件无新
  字段反序列化兼容 → 开关关不生成状态文件，行为自证）。

## V0.0.15（2026-10-28，两程序拆分 P3.1：仓位状态机 + 工艺策略）

背景：P2.2（6 接口迁移与整线联调）仍等外部输入（D/R 终版地址 + CIM W68），
阻塞期间推进 P3 无阻塞项——固化程控核心：仓位状态机 + 工艺策略（参考
AgingTestSystem 配方管理模式）。用户拍板三项：①流程"到位即计时"（托盘到位→
黄灯计时→到点绿灯放行→托盘离开灭灯回空闲，红灯留异常语义）；②固化时长
三种粒度全兼容；③光栅角色可配 + 做工艺策略界面。

- Core 新增 Curing 家族（`src/PlcMesBridge.Core/Curing/`）：
  * `CuringPolicy`：策略模型——时长**三级覆盖**（全局打底 → 每层覆盖 →
    每仓位覆盖，`ResolveMinutes` 一处收敛优先级，三种粒度可混用；不用
    "三选一模式"枚举，避免"选错模式大面积回退"的坑）+ 光栅门控开关
    （true=左右光栅都灭且托盘在架才开计时，防人手在架内就计时；没绑光栅的
    仓位门控自动放行）+ `CuringPolicyValidator`（时长 ≥1 分钟/层号 1~4/
    仓位键"架-层"格式/库内策略名唯一）。
  * `CuringPolicyStore`：`config/curingpolicy.json` 读写（策略库 + 激活名），
    缺/坏回 null 自愈缺省库（"标准固化" 120 分钟，现场工艺时长确认后改），
    照点表 Store 自愈语义。
  * `SlotCuringMachine`：仓位状态机——边沿驱动（托盘启停流程/光栅放行门控）
    + 1s 心跳 `Pump`（到期放行 + 灯写补写自愈 + 门控兜底推进）。线程模型
    （铁律 2）：灯写全在后台（宿主转发边沿 + 内部 Timer，绝不进 UI 线程），
    测试注入虚拟时钟手动 Pump。自愈三件：灯写"期望 vs 已写"去重比对
    （稳态零网络写，失败下轮自动补写）；断连恢复 `AlignFromSnapshot`
    （托盘在架重新计时——计时状态不持久化属报价加价点登记项，宁可重计也
    不放行没固化够的货）；策略热切换（进行中仓位按开计时那一刻锁定的时长
    走完，改参数不影响在制品）。日志只记边沿（铁律 4）。
- CureStation：新增**工艺策略窗**（策略库增删选 + 编辑面板 + 每仓位覆盖
  行表 + 激活并生效/仅保存，照点表窗"编辑面板+Flush"模式与 XAML 纪律）；
  主窗顶栏加"工艺策略"入口与"策略：XX"展示；仓位卡状态文本升级状态机
  口径（空闲/待门控/计时中 剩X分/放行），灯色反推口径保留给空闲仓位。
- `MainViewModel` 接线：总线边沿后台直转状态机（不碰 UI）；断连恢复对齐；
  重连改"先建/换妥新通道再停旧总线"（状态机不摸已释放对象，`Attach` 换
  通道流程状态不丢）；策略自愈静默落盘（与点表弹框自愈不同——有缺省值
  可直接跑，不扰操作员）。
- 测试基线 148 → 178（+30：策略解析/校验/存储 9 + 状态机 13 + VM 6 +
  主窗集成 2）；新增 `ScriptedPointBus` 桩（手动发边沿 + 录灯写 + 可控快照，
  与 MockPointTableBus 自动演示互补）。
- 验证：构建 0 警告 0 错误，测试 178/178 全绿；GUI 冒烟通过（CureStation.exe
  存活 + pointtable.json/curingpolicy.json 双自愈落盘）。

## V0.0.14（2026-10-28，两程序拆分 P2.1：删三菱 + Modbus 统一底座）

背景：P2 第一步——程序②（现 PlcMesBridge，Phase 2 演化 CimGateway）删三菱
链路，真机底座统一 Modbus TCP。用户拍板"物理搬运即可"= 彻底删，git 历史
可找回。本轮为纯结构改造（6 接口业务逻辑零改动），真机联调待 D/R 终版
地址与 CIM W68。

- 新增 `src/PlcMesBridge.Core/Comms/ModbusStationClient.cs`：`IPlcClient`
  的 Modbus TCP 实现，包装子模块 `ModbusTcpMasterClient`（手动超时建连/
  锁串行化/断连标记/5s 节流重连全套现成，零自造轮子）。三个关键语义
  集中在此一处（`ModbusChannelTests` 24 例锁定）：
  ① 地址="剥 R/D 前缀取数字"=Modbus 协议地址（0x0000 起保持寄存器），
     残缺/超 65535 拒收——配错地址当场走失败链，绝不误写寄存器 0；
  ② 字符串打包 2 字节/寄存器 big-endian（首字节装高位，"NG"→0x4E47），
     `PackAscii/UnpackAscii` 纯函数，现场校准只改这一处；
  ③ 分帧：FC03 单帧 ≤125 / FC10 ≤123 寄存器（网关 DataLength=799 字节
     ≈400 寄存器必须分块），区间越界整次失败。
- 删除清单（单机链整链）：`MelsecPlcClient`、`SingleMachineCoordinator`、
  `ProductRowViewModel`、`ModeSwitchViewModel`、`ModeSwitchWindow`(+.cs)、
  `SingleMachineTests`/`SingleMachineEdgeTests`/`CoordinatorCustomAddrTests`；
  配置模型删 `RunMode` 枚举/`[setting] Mode`/`[SinglePLC]` 段/`PLCAscii`
  协议键（残留旧 ini 键无害，程序不再读取）；主窗删单机视图与"运行模式"
  菜单（多机网关单视图）；PLC 配置窗三页→两页（多机 PLC/接口地址）。
- 保留与沿用：`IPlcClient` 抽象与 `SimulatedPlcClient`（测试地基）不动；
  `RunModeSettings` 类名不改（只剩登录记忆+门禁，注释说明历史）；多机
  网关 6 接口 JSON 段与触发/回写地址全部原样（MES 侧约定零改动）。
- 测试基线 156 → 148：删单机链连带用例 32 例（工程必然，随业务删除），
  新增 `ModbusChannelTests` 24 例；`ConnectionTesterTests` 真机不可达
  用例改走 `ModbusStationClient`（顺带覆盖新通道连接失败链）。
- 顺手清 CureStation 两个既有警告：CS0105 重复 using；CS0649
  `MainViewModel._config` 未赋值——实为真 bug（重连按钮永远传 null
  点表→显示"未配置设备"），启动/点表保存两处补记当前点表。
- `config.sample.ini` 同步：删 Mode/单机注释/PLCAscii/MESPLCALarm/
  [SinglePLC] 段；PLCPorts 缺省改 502（Modbus TCP 标准端口）；头注释
  说明真机统一 Modbus TCP 与地址语义。
- 验证：构建 0 警告 0 错误，测试 148/148 全绿；双程序 GUI 冒烟通过
  （PlcMesBridge.exe 存活 + config/DataBase/log 自愈落盘；CureStation.exe
  存活 + pointtable.json 自愈落盘）。

## V0.0.13（2026-10-28，两程序拆分 P1：子模块升级 + CureStation 固化程控骨架）

背景：现场 IO 方案定为 IO 耦合器（Modbus TCP 从站，替代 PLC 直读触发），
业务拆两个独立程序（①固化程控 ②CIM 整线过账）。设计文档
`docs/重构设计_20261028.md` 承载全部点表布局规律与 Phase 路线。本轮为
P1（基建与骨架）交付。

- 子模块 extern/kaleidoscope 85811e9 → f53d14b（V1.8.2）；并在子模块内
  新增 `ModbusTcpIoController.ReadInputRegisters(ushort, ushort)`（FC04
  任意地址，与 `ReadHoldingRegisters` 对称）——IO 总线逐块读 DI 的原始
  方法（子模块存量连续读不适用于块状布局；**该方法未 commit，随本轮请示**）。
- VM 基建下沉共享：`ViewModelBase`/`RelayCommand` 移到
  `src/PlcMesBridge.Core/ViewModels/`（namespace 不变，两工程零感知）；
  对话框接口不下沉——窗集合是各程序私有资产，程序①自建 `IDialogService`。
- Core 新增 IO 点表家族（`Comms/`）：`IoPointTable`（模型 + 校验器：
  物理点/语义键重复绑定两道闸）+ `IoPointTableStore`（JSON 持久化 +
  缺省模板生成）+ `IoBus`（真机 `ModbusPointTableBus`：逐块 FC04/FC03 各读
  1 寄存器、DO 写走读-改-写防误伤同寄存器其它通道、5s 节流重连、状态差分
  边沿；演示 `MockPointTableBus`：托盘/光栅仓位流转 + 演示掉线重连）+
  `IoCouplerConnectionTester`（三态连通诊断）。布局落死电气 IO 表：块 K
  线性外推 DI=0x1000+(K-1)×0x20、DO=DI+0x10；块内每 4 位一组=1 层
  （输入 0=左光栅/1=右光栅/2=托盘，输出 0=红/1=黄/2=绿）；起始地址/
  步进/取反三键可配，现场分叉代码零改。
- 新程序①骨架 `src/CureStation`：主窗 30 仓位卡（10×3 起步，跟随点表
  扩展）+ 连接状态卡；点表配置窗（设备增删/一键缺省模板/绑定行增删改/
  测试连接/保存校验——点点鼠标，现场不改代码）；点表自愈（缺 → 模板
  落盘，坏 → 错误列表 + 模拟兜底）；工程挂 `PlcMesBridge.slnx`。
- 演示开关：`config.ini [setting] Simulate=1` 同名键沿用到程序①。
- 测试 133 → 156（新增点表/IO 总线/程序① VM 用例；基线只增不减）；
  GUI 冒烟通过（CureStation.exe 存活 + pointtable.json 自愈落盘）。
- 验证：构建 0 警告 0 错误，测试 156/156。

## V0.0.12（2026-09-23，XAML 设计时纪律入 AGENTS）

- AGENTS.md 代码约定新增"XAML 设计时纪律"（V0.0.11 教训固化）：
  新建/改动任何 Window/UserControl 必带 `d:DataContext` +
  展示文本 `FallbackValue` + `Visibility`/数值 `FallbackValue`
  （同格多视图只留一个 Visible），改完重开设计器确认预览≈运行。
- 验证：文档改动，无需构建测试（V0.0.11 已验证构建 0 警告 0 错误，测试 133/133）。

## V0.0.11（2026-09-23，XAML 设计时预览修复）

- 修设计器预览与运行不一致：全仓 XAML 纯 `{Binding}` 且无设计时
  DataContext，设计器里 DataContext 为空→绑定全失败→控件无文本；
  主窗单机/多机两视图绑定失败后取 Visibility 缺省值 Visible 而非折叠，
  在同一格重叠，按钮看起来"叠在一起"（运行因 VM 注入真值故正常）。
- 10 个 XAML（9 窗 + StationPanel）加 `d:DataContext`（DesignInstance，
  IsDesignTimeCreatable=False，只给智能提示）+ 展示文本补
  `FallbackValue`（取各 VM 中文默认文案，预览≈运行；mc:Ignorable=d，
  运行时零影响）；单机视图 FallbackValue=Visible、多机视图
  FallbackValue=Collapsed，设计器只显单机视图不再重叠；
  UniformGrid 列数 FallbackValue=4。
- 验证：构建 0 警告 0 错误，测试 133/133。

## V0.0.10（2026-09-23，设置下拉修复 + 弹窗居中）

- 修设置下拉子项全空、点不了：子项在 Popup 独立视觉树里，
  `RelativeSource AncestorType=Window` 全灭（Header/Command 绑不上），
  改直接绑 VM（DataContext 走逻辑树继承不受影响），dev 的 PLC设置
  同一根因一并恢复。新增 `FreshMenuSubItem` 子项样式（悬停整行变蓝白字，
  与顶栏药丸呼应；未登录置灰靠它）。
- 弹窗统一屏幕居中：`DialogService` 加 `Prep` 给所有新窗挂主窗 Owner
  （CenterOwner 有主可依；非模态窗关主窗跟着收不残留），
  `MesLogWindow` 补 `CenterScreen`（之前唯一缺启动位置的）。
- 验证：人工测试通过（设置下拉文本/高亮/可点、dev 三项、弹窗居中）。

## V0.0.9（2026-09-23，全量 MVVM：View 绑定 + VM 编排 + 服务开窗）

- 确认旧架构不是 MVVM（全仓无 ViewModel/INPC/ICommand/DataContext），
  9 个窗 + 1 控件一次迁完，无双风格尾巴；Core 业务与行为零变化。
- 新 `ViewModels/` 基建：`ViewModelBase`（INPC + `UiInvoke` 跨线程封送，
  后台节拍/网关更新属性不跨线程崩）+ `RelayCommand` +
  `IDialogService`（VM 开窗/提示唯一出口，生产 `DialogService`，
  测试 `FakeDialogService` 桩）。
- 主窗 VM 化最重：双视图绑定显隐、160 行产品表、8 面板 VM、后台节拍、
  时钟 Timer、菜单门禁全进 `MainWindowViewModel`；xaml.cs 只剩
  DataContext + 转发关窗。PLC 窗三页改 ItemsControl 绑定
  （行内按钮经 RelativeSource 找父 VM 命令）；PasswordBox 经事件转交
  （不可绑定的官方 workaround）；`StationPanel` 的 VM 由主窗注入。
- 测试 126→133：新增 `ViewModelTests` 7（登录失败/跟随、模式保存、
  主窗门禁拦放、退出清态、改密码规则/代改显隐；Fake 服务 +
  TestScope 隔离）；测试工程增引主工程（只用 ViewModels，不建窗）。
- 验证：构建 0 警告 0 错误，测试 133/133，UIA 端到端
  （启动→dev 登录→菜单回显→设置下拉三项）通过。

## V0.0.8（2026-09-23，密码真正安全：SQLite 账号体系 + PBKDF2 + DPAPI）

- 明文密码彻底清零：代码里不再有密码常量（`AdminPassword`/`DevPassword`
  删除），ini 里不再存明文（旧 `RememberLogin`/`SavedPwd` 系键启动时清扫）。
- 新 `Core/Security/`：`PasswordHasher`（PBKDF2-SHA256 12 万次迭代 +
  独立盐 + Pepper，恒定时间比对；新密码≥6 位、不得与旧相同）、
  `UserAccountStore`（`users` 表与 PLCtable 同库，全参数化；
  空表播种一次，已改密码永不覆盖；未知用户与密码错同回 None，防枚举）、
  `RememberMeProtector`（记住密码走 Windows DPAPI CurrentUser 加密，
  P/Invoke crypt32 零新包，ini 只存 Base64 密文）。
- 登录窗校验改走账号体系；"设置"下拉新增"修改密码"（自己改自己，
  dev 可下拉代改他人）；App 启动播种 + 清扫旧明文键。
- 初始密码只在 App 启动播种处出现一次，上线前必须修改，文档不记录明文。
- 测试 116→126：新增 `SecurityTests` 9（盐唯一/验对错/规则/播种/
  全拒绝/库无明文/改密全流程/代改/重播不覆盖/DPAPI 往返），
  记忆用例加"ini 无明文""旧键清扫"2 例。
- 验证：构建 0 警告 0 错误，测试 126/126，GUI 冒烟通过。

## V0.0.7（2026-09-23，菜单栏：运行模式独立 + 设置下拉 + 双账号登录）

- 菜单栏新增"运行模式"独立按钮：登录后点击弹模式切换窗
  （单机/多机二选一，保存写 ini，变了自动重启；逻辑与旧设置窗内切换一致）。
- "设置"改为下拉：admin 见"修改密码" + "创建桌面快捷方式"，
  dev 另见"PLC设置"（PLC 配置窗直开，保存后自动重启；
  未登录点子项先提示登录）。
  修 bug：顶菜单小药丸样式把 MenuItem 模板换成纯 Header、无 Popup，
  有子项也展不开——"设置"改用带 Popup 的 `FreshMenuDropButton` 样式
  （同外观 + 右下箭头 + 子项下拉，UI 自动化真实点击验证展开正常）。
- 新增菜单栏"登录"按钮：两档账号 admin（普通管理）、dev（最高权限）；"记住密码"按账号各记各的，用户名框改谁就跟出谁的密码；
  已登录再点可退出或切换账号，按钮回显当前用户名。
- 旧 `SettingsWindow` 删除（模式部分由 `ModeSwitchWindow` 接替，
  快捷方式逻辑搬进主窗 `MiShortcut_Click`）；`RunModeSettings` 删密码常量
  与全部老记忆键兼容分支（项目未上线，不留迁移包袱；
  登录校验后移 SQLite 账号体系，见 V0.0.8）。
- 测试 115→116：登录用例改角色断言，新增记住密码跟随账号
  （分账号存取、取消只清自己）1 例；中英覆盖在原用例内追加 7 新键。

## V0.0.6（2026-09-23，程序图标三件套）

- 图标归位 `src/PlcMesBridge/Assets/`（根目录 `app.ico`/`app.png` 迁入；
  `app.ico` 256 程序图标，`app.png` 800 高清源备用）：exe 文件/任务栏图标
  走 csproj `ApplicationIcon`，8 个窗体左上角走 `Icon="Assets/app.ico"` 资源。
- 设置窗新增"创建桌面快捷方式"：一键建桌面 `.lnk`（图标取 exe 内嵌图标，
  换图标重编即跟新；已存在不覆盖），逻辑进 Core（`DesktopShortcut` 纯函数 +
  WScript late-bound COM，可测），WPF 只搬运。
- 测试 111→115：`DesktopShortcutTests` 4（命名/兜底/图标指向/新建+不覆盖，
  临时目录真建 `.lnk`，不碰真实桌面）；`LanguageCoverageTests` 追加 3 新键。
- 验证：构建 0 警告 0 错误，测试 115/115，GUI 冒烟通过。

## V0.0.5（2026-09-23，主窗菜单栏布局）

- 主窗操作入口按模式分家：单机顶菜单（日志/调试/语言/设置）+
  连接蓝按钮进状态卡放心跳灯右侧；多机顶菜单留四项，
  仅连接设备按钮进第二行（+ 视图 + 扫描周期）；时钟并入菜单栏右侧。
  双模式真实主窗离屏渲染目检通过。
- 单机左列改为纵向状态带 → 统计带 → 日志（原来按钮区位置），右产品表
  高度拉满（行高 30）；多机顶栏只留视图筛选 + 扫描周期。
- 顶菜单项换肤 `FreshMenuButton`（白底小药丸 + 浅蓝边 + 深蓝字，
  悬停变蓝底白字），离屏渲染目检通过。
- 状态带 / 统计带分区卡片化：浅蓝 `FreshHintBorder` 运行状态卡 +
  白底 `FreshCardBorder` 统计卡（新增复用样式键）+ 深蓝小标题，
  真实主窗离屏渲染目检通过。
- 验证：构建 0 警告 0 错误，测试 111/111，GUI 冒烟通过。

## V0.0.4（2026-09-23，PLC 可配置：现场零写代码）

- 新增 PLC 配置窗（三页：单机PLC / 多机PLC / 接口地址）：
  设置窗 → "PLC配置..." → 填表 → "测试连接"（拿表单值直测，不用先保存）
  → "保存并重启"（先校验，错当场拦）→ 主窗自动重启生效。
- 单机 11 处硬编码地址收敛进 `SinglePlcConfig`（IP/端口/命令/完成/心跳/
  固化/进入/PC时间/库位/产品区算法参数/报警位），缺省=老项目硬编码，
  老 ini 无新键行为零变化；报警位读链：新键 → 老 `MESPLCALarm` → D30013。
- 多机端口（老项目写死 6060）与协议（老项目写死 1/2/5 号 ASCII）进 ini
  （`PLCPorts`/`PLCAscii`），改后点"连接设备"重连生效；触发/地址束改后
  下次扫描（200ms）即生效。
- 新增 `PlcConnectionTester`（连通 + 读回验证，超时 3s，后台跑不冻界面）。
- 测试 95→111：`PlcConfigTests` 10（缺省/自愈/往返/校验/读链）/
  `CoordinatorCustomAddrTests` 3（换 D500xx 全链路，防写回硬编码）/
  `ConnectionTesterTests` 3（成功/失败链）；中英覆盖扩展 PLC 新键。
- 验证：构建 0 警告 0 错误，测试 111/111，GUI 冒烟通过。

## V0.0.3（2026-09-22，全量走查 + 测试加固 42→95）

- 走查修 4 个 bug：
  （1）`AppConfig.Load` 的 `DataLength` 用 `int.Parse`，ini 手改错一个字符
  启动即崩——改为容错解析，非法/非正数回填 799；
  （2）`IniFile.ReadInt/ReadByte` 自愈按 `"#0.000"` 写（如 "799.000"），
  下次自己解析不了——改为纯整数写，自愈一次就好（`ReadDouble` 保持三位小数）；
  （3）`StationGateway.ShiftAddr` 大小写敏感 + `int.Parse` 无保护——改为
  大小写不敏感、非法地址返回原值不抛（合法输入与老项目逐字一致）；
  （4）`MultiMachineManager.ConnectAll` 失败网关也进 `Stations`——改为当场
  释放、不进列表（`Stations` 只收连上且线程已起的）。
- `LocalLogService` 从 WPF 层搬进 `Core/Services`（纯逻辑无界面依赖，
  按"业务进 Core"约定；`MainWindow` 只改 using，行为不变）。
- `MesLogger` 新增 `ClearForTests()`（仅清内存缓存，供测试隔离，生产不调）。
- 测试 42→95（新增 53 例，全部串行约 7s）：沉淀 `tests/.../Mocks/`
  （`MesStubServer` 本地桩 MES + `PlcScenarios` 标准报文/单机预置 +
  `TestScope` 静态全局快照恢复 + 落盘重定向临时目录，下次直接复用）；
  新增 `AppConfigTests` 7 / `IniNumberFormatTests` 4 / `ShiftAddrRobustTests` 4 /
  `MesLoggerTests` 5 / `LocalLogServiceTests` 4 / `SingleMachineEdgeTests` 9
  （桩 MES 精确断言进站 ACTION=I、出站两次 POST）/ `GatewayExtendedTests` 10
  （0031 拆包/HTTP500/空 URL/空格占位/双触发单次处理）/ `SimAndHttpTests` 8 /
  `LanguageCoverageTests` 2（UI 常用键英文全覆盖）。
- 验证：`dotnet build` 0 警告 0 错误，`dotnet test` 95/95（连跑两轮稳定），
  GUI 冒烟（exe 存活 + config 自愈 + 建库）通过。

## V0.0.2（2026-09-22，界面设置切换模式）

- 主窗新增"设置"按钮（单机/多机视图各一）：点击先弹登录窗
  （本地防误触门禁），通过后弹设置窗。
- 设置窗单机/多机二选一，保存写入 `config.ini [setting] Mode`，
  模式变了主窗自动重启（先拉新进程再退当前进程，并跳过"是否退出"确认，
  否则确认框卡住旧进程会双开；没变只提示已保存）。
- 登录窗密码下方加"记住密码"：勾选存账号到 ini 下次预填，取消即清。
- 逻辑进 Core（`RunModeSettings` 纯函数：登录校验/解析/落盘/重启判断/登录记忆），
  新增 `RunModeSettingsTests` 9 例，测试 42/42。
- 换肤：天蓝色小清新全局样式（`Styles/FreshBlue.xaml`，对标 AgingTestSystem：
  白底+微软雅黑+DodgerBlue 主按钮+浅蓝提示条），同行控件统一上下居中。

## V0.0.1（2026-09-21，复刻基线）

- 单机/多机融合成一个程序，`config.ini [setting] Mode=Single/Multi` 切换；
  新增 `[setting] Simulate=1` 内存模拟联调（无真机跑全流程）。
- 复刻范围：单机版 Form1（含 4 分支命令字、160 行产品表、统计、进出站 MES）、
  多机版通用网关（6 触发→JSON→POST→回写，含 0030/0031 拆包）、调试窗
  （追加 API0033）、报警窗、日志窗（单机全量/分机台）、图片查看。
- 补齐（相对老项目残缺）：Hsl 引用转正（走子模块 `libs`，不再靠 bin 残留）；
  Form2/Form6 死窗体改为视图筛选下拉；D22xx 注释代码不复刻。
- 修正：（1）第 1 台设备名英文误译（抄第 2 台）；（2）节拍移后台线程
  （老项目 UI 线程跑 160 次 PLC 读会冻界面）；（3）连接按钮后台化；
  （4）`SQLiteHalperObj` 拼写修正为 `SqliteHelper`；（5）统计短 ID 归 R
  （老项目会抛异常）。
- 通讯：`extern/kaleidoscope` 子模块零改动直引（net472→net8 已验证），
  `push.recurseSubmodules=on-demand` 一次 push 双更新；HSL 授权复用子模块
  `hsl.dat` 机制；SQLite 用官方 `System.Data.SQLite.Core` 1.0.119。
- 测试 33 例全绿：冒烟4/基础6/统计4/单机7/MES层6/网关4（本地桩 MES 端到端）/管理2。
