# 小核心执行契约（版本 1）

`Application.Abstractions` 只包含启动身份及阶段、时钟、输入契约；`Application.Core` 依赖它与固定 CordiSharp 0.2.0。二者不依赖桌游内核、Editor 或图形后端。已有 `RuntimeStartup`／`RuntimePluginSelection` 保持 JSON、命名空间及字段，旧程序集通过类型转发保持引用兼容。原 Runtime 作为桌游兼容门面委托分离后的实现。

## 生命周期与作用域

图形宿主拥有设备能力，运行实例拥有模拟与唯一驱动，视口拥有绘制资源。每个作用域通过独立 CordiSharp 根装配，依赖只能来自本作用域或显式父作用域；实例可以依赖图形宿主，视口可以依赖实例，反向依赖拒绝。停止实例先取消并等待其 update，再关闭视口，再逆序释放运行插件；不释放独立的图形宿主。关闭一个视口不影响其他视口或模拟。

插件可以只提供接口、不提供回调。`Provides`／`Requires` 表示唯一服务能力，`PhaseContribution` 表示多贡献集合；update 和 render 不是唯一服务键。初始化按能力图，帧内执行按独立的 Before／After 图；边指向 `plugin/contribution`，必须存在且同阶段同作用域。未约束的贡献按稳定 ID 排序，注册和订阅顺序不影响结果。缺能力、重复唯一能力、循环和非法阶段在激活前失败。

插件声明 Headless／Graphical 模式与 GraphicsHost／Instance／Viewport 作用域。Headless 不激活设备与视口，仍验证被选择插件的身份和版本；需要被排除图形能力的更新插件报缺能力。Graphical 不能因后端缺失降为 Headless。启用配置与内容身份保留全部原始选择。

## 时间、输入与线程

宿主向唯一 `IApplicationDriver.AdvanceAsync` 提交已过去的受控时间，不要求阻塞 while。可变更新每次正 delta 执行一 tick；固定更新累积时间，每次最多 MaxCatchUpSteps，保留不足一步余量，超过追赶上限的完整步计入 DroppedTime。MaxFrameDelta 限制单帧时间，默认 250 ms；被限流的时间也计入 DroppedTime。不用墙钟参与权威模拟。无界面可连续注入逻辑时间，无实际帧率等待。

Paused 跳过模拟并清除积压时间，不冻结展示。StepAsync 仅在暂停时执行一个固定步（可变模式为 1/60 秒），不重置输入序号。输入按递增 Sequence 入队并复制字节；旧序号拒绝。一个 tick 的输入是只读快照，只在第一个追赶 tick 消费一次；所有更新贡献观察同一批次，插件按自己的输入契约处理。暂停时输入保留，停止时丢弃。每实例限 4096 条积压输入、每条 1 MiB，超预算显式拒绝。

update 在线程池中串行执行，不捕获 UI 同步上下文。并发或递归推进直接拒绝，慢操作未结束时不会再次启动。每个 update 异步准备结果，返回可选同步提交动作；整 tick 的准备全部成功且未停止／取消后，在串行安全边界执行提交。插件须将准备阶段的可见修改留到提交，提交须由插件保证原子且不抛异常；小核心无法回滚任意插件的内存副作用。任何故障停止该实例推进并标明插件与贡献。正常失败和取消保留上个成功 tick 的展示状态；提交违反不抛异常契约时禁止继续 render，以免展示部分提交。

render 是同步回调，在宿主调用线程执行，图形宿主负责在设备线程调用；它消费已发布只读状态，不接收提交入口。模拟发布与绘制互斥，准备阶段可以与绘制并行。每个视口有独立展示时间，暂停模拟时仍绘制；多视口只读同一 CompletedTick，不能触发 update。绘制故障只停止该视口并定位插件，不改变已提交模拟。投影权限由所选桌游能力保证，小核心不向 render 自动发放权威服务。

## 停止与故障

StopAsync 立即拒绝后续输入及推进，取消未完成任务，并等待任务退出再释放资源。迟到准备结果不提交。不强制终止不合作的 .NET 回调，插件必须响应取消；隔离执行器的超时和 worker 终止属于提供者责任。停止与释放可重复调用，失败清理尝试所有资源并汇总错误。启动失败清理已完成及失败插件的 effect，不留可执行回调。

`RuntimeHost.StartScopedAsync` 接受显式父宿主、作用域、模式与时钟；实例的 `Driver` 是唯一推进所有者，视口的 `Render` 只绘制。可选 `dispatch` 同步封送该作用域的激活与 `Own` 资源释放，图形适配用它维持设备线程归属；默认在当前工作线程执行。render 必须由宿主在正确线程调用。异步启动与关闭应被等待，UI 不得同步阻塞等待自身 dispatch。父宿主关闭会等待仍在初始化的子作用域，不提前释放其依赖。积压输入另有 4 MiB 总字节上限。

契约验证：`dotnet run --project tests/Application.Tests`。宿主实现及桌游迁移分别验收；该契约文档不能作为真实图形或非桌游游戏交付证据。

## 内容与兼容门面

`BoardGame.AppRuntime.GameRuntime.Load(source, catalog, preset)` 和 `GamePackage.Pack(directory, destination, catalog)` 位于 Application.Core，获准 `ContentCatalog` 由宿主传入。加载只激活提供者声明的准备能力；`IContentLoader` 返回自身 format/version 的初始内容载荷，通过 `IContentSource` 读取受路径和大小限制的内容。所有预设及其实际读取的依赖都纳入身份，运行状态由 update 插件自选内存模型，不要求每帧 JSON。

通用快照为 `kind: application-content, format: 1`，通用包为 `.bgm format: 3`。快照同时保留完整内容字节、有效启动身份和提供者载荷；恢复只从快照读取，重新准备并比较载荷、版本、内容指纹与完整文件集合。修改声明以外的载荷、缺件、重复路径、未知版本或内容不一致拒绝。目录和包使用同一准备路径，不执行规则或更新回调。

桌游基础提供者位于 `BoardGame.Core`，只依赖 Kernel 与 Application.Core；实体／席位／命令等仍属于 Kernel.Abstractions 的桌游契约，小核心不引用它。权威、流程事务、记录与会话服务要求安装目录授予 `board.authority` 权限；权限不来自启动配置。普通规则、CPU 或展示即使声明依赖也不能取得受保护服务。投影服务使用独立包装，可信适配按已授权席位生成 `ISeatProjection` 后只将它交给展示，包装不实现权威调试接口。`IAuthoritySession` 明确属于可信系统／作者接口，由原 Runtime 程序集转发到 BoardGame.Core。

原 `BoardGame.Runtime.GameRuntime.Load`／`GamePackage.Pack` 保留既有 LoadedModule、桌游快照与 format 2 包的显式适配，不自动升级旧数据；新增传入 `ContentCatalog` 的重载转交上述通用实现。仅依赖小核心的宿主直接引用 `BoardGame.AppRuntime` 门面，既有桌游宿主保留原命名空间。通用加载器不尝试旧桌游解析器；旧桌游调用也不静默解析 format 3。插件作者应显式选择对应数据契约，默认桌游组合不能靠伪造桌游数据兼容非桌游内容。

## 执行器与桌游绑定

`Lua.Execution` 仅依赖通用抽象和 MoonSharp，提供 `LuaExecution`（单次 VM）与 `LuaProcessSession`（受限工作进程）。调用者显式传入函数、JSON、种子和 `LuaCallShape`；执行器不识别 actions、commands、winners 或规则验证入口。数组结果、数组字段和需要验证的导出函数由绑定指定。每请求重建 VM，OS 进程按作用域复用；保持指令、内存、墙钟、输入输出预算与父进程退出清理。

现有 `LuaWorker`／`LuaWorkerSession`／`LuaEvaluator`／`LuaRules` 名称和桌游语义保留在 Lua 绑定／worker 程序集，规则、CPU 与流程调用继续使用受限输入及原重载边界。worker IPC 升为 api 2，携带显式结果形状；缺版本／未知版本拒绝，发行时必须使用匹配 worker，不回退旧协议。通用宿主可直接引用 Lua.Execution 并传入获准 worker 路径，无需引用桌游会话。共享随机算法移入通用抽象并保留旧类型转发，权威随机状态的所有权仍在桌游事务。

`Wasm.Execution` 只引用固定版本 Wasmtime，管理编译模块、每次调用的新 Store、fuel／内存／模块数量与体积预算及释放。调用期间的 `WasmCall` 不能跨调用保留使用，不开放 imports、WASI 或宿主状态句柄。桌游 `WasmPlugins` 继续负责 API／版本／哈希／权限校验及 component／command／snap／container 绑定，结果转换为标准命令进入原权威事务。没有启用 WASM 插件的组合不创建执行器。

执行器使用显式 trap 检查，兼容 Windows CET 保护；不改变系统安全策略。48.0.2 原生库支持此配置，但托管绑定尚未暴露，因此 `WasmtimeTrapCompatibility` 只获取配置 SafeHandle 调用对应原生 setter，失败时拒绝启动。升级至包含[上游 PR 390](https://github.com/bytecodealliance/wasmtime-dotnet/pull/390) 的正式版本后应删除此兼容层并使用公开 API。这是普通 .NET 的已验证路径，不能推导为 NativeAOT 验收通过。

## 流程推进

`FlowRuntimePlugin.Create` 可独立登记规则与 `IFlowProgression`，只依赖桌游权威及事务能力，不依赖 session 或 driver。推进契约位于 BoardGame.Core；会话仅通过该接口协调 Advance／Submit／Resume，Cancel 可并发发出。自动节点的效果及续行仍在同一权威事务内提交，规则控制来源互斥及不支持 WASM 组合的诊断保持原样。

读取投影、render、启动观察视口和空的 update 不推进流程。协调者显式 Advance 后停在玩家等待边界；重复 Advance 不再重复查询等待节点的动作脚本。节点刚进入等待、玩家提交后仍即时验证下一组动作，保留原故障语义。取消、预算暂停及已提交恢复边界须显式 Resume；图形生命周期不能隐式恢复或重开流程。

## 桌游记录与观察回放

`BoardRecordingPlugin.Create` 注册桌游记录能力，只依赖受保护的权威接口。权威内核在事务中生成命令、随机结果和流程续行日志，记录提供者捕获该日志并在脚本切换的同一串行边界记录版本，不依赖事件订阅顺序。通用 Application.Core 不识别这些格式。

可信宿主可调用 `BoardRecordingPlugin.Observe(recording, authorizedSeat)` 得到与实时展示相同的 `ISeatProjection`。它验证并应用已经记录的结果，不启动规则／CPU／WASM／流程推进器；返回对象只保留该席位的投影，每次读取均复制，没有权威或提交接口。席位授权由宿主负责，权威记录包含秘密，不得发送给玩家；联网玩家记录仍通过自己的历史投影读取器处理，不能转换为权威记录。保留原 format 1／2 及显式验证路径，未知格式和损坏数据拒绝。

## 默认桌游 update

`session.local/advance` 是 Instance 的 update 贡献。它消费 `board-preparation`、规则、记录及已选择的 CPU／流程／效果；内核提供受权限保护的 `IBoardTransactionSource`。候选分支复制可变状态，复用只读的私有初始值和历史条目，日志列表独立。发布检查原权威版本，成功后关闭候选句柄，不能通过保留句柄绕过下一次提交边界。

`board.command`、`board.controller`、`board.resume` 输入使用 `BoardUpdateRequest`，必须包含权威日志 Revision；提交需要 Seat／Command，控制方式变更需要 Seat／Controller。原始输入 Sequence 去重，候选内每条操作再次检查 Revision，结果通过 `IBoardUpdateState` 返回，最多保留最近一 tick 的 256 条。无桌游输入的 tick 最多执行一次 CPU 决策；等待真人不创建候选分支。输入 tick 不附带额外 CPU 决策，绘制不推进游戏。桌游逻辑不使用显示帧率或墙钟作为随机来源。

准备在驱动线程池上执行，规则／效果／流程事务只修改候选内核；流程候选使用独立执行上下文，准备结束即释放。所有阶段成功后才在发布边界切换权威状态、日志、诊断及流程状态，取消或其他阶段失败不发布。发布一旦开始，取消从下一边界生效，不能把多个提交动作拆成半帧。准备期间旧投影可读，直接变更接口明确拒绝并发；准备完成后发生的直接变更使候选过期。

脚本重载仍在串行边界校验候选并记录版本，失败保留旧版本；与正在准备的 update 并发时明确拒绝。玩法回调必须保持原有纯决策约定，不能在提供者私有字段中保存未参与事务的游戏状态。成功终局／故障后的执行器仍由插件作用域持有，关闭作用域统一释放；这不授权后续 tick 继续决策。

## 宿主驱动

`PlaySession.SubmitHumanAsync`／`StepCpuAsync` 使用每局独立串行门禁和同一 `IApplicationDriver`，原同步方法只是该路径的兼容包装。输入由驱动分配序号；取消或未能启动的请求撤回仍在队列里的输入。自动步骤使用受控的 1/60 秒逻辑单位；宿主也可用 `AdvanceAsync(elapsed)` 注入经过的时间。暂停时显式单步执行一个逻辑单位，普通 Advance 不推进。

PlayerSession 和 LocalTableSession 直接等待异步入口；CLI 批量、独立命令行、内嵌／外部调试的同步兼容调用最终都进入同一驱动。规则与 CPU 的 Lua 请求接收当前 update 的取消令牌，按调用上下文隔离，取消不污染下一次执行。DisposeAsync 取消正在执行的请求，等待驱动停止后释放插件；同步 Dispose 用于同步所有者。

Editor 的 board.sessions 插件在工作线程创建内嵌桌游会话，捕获当前模块与文档代次；停止或切换文档取消尚未完成的启动，外部 Player 握手同样可取消并回收进程。调试暂停／单步绑定驱动时钟，观察和面板重建不触发推进。图形线程负责视口设备调用，WindowsDX 通过独立 render 契约绘制，视口不会推进模拟。

## 独立资源能力

`Resources.Abstractions` 提供 `AssetSet`、图像裁剪／旋转描述和字体引用，不依赖桌游或图形设备；`Resources.Core` 提供文件、单图、TexturePacker 与字体加载器、`AssetRegistry` 和 `AssetPlugins.Catalog`，只引用资源抽象及 Application.Core。资源插件仅注册准备服务，无需空 update／render。资源字节及描述按内容版本冻结，GPU 缓存仍由各视口持有和释放。

定义提供者通过 `ContentResourceInput(IContentSource)` 让资源注册表解析格式。`IContentSource.Enumerate` 返回已验证、排序且受数量预算限制的路径，拒绝越界、链接和大小写重复；不暴露入口与包清单。枚举本身不捕获文件字节，通配符匹配后实际读取的依赖才进入指纹、包及快照。目录、包与快照使用相同加载器，保持命名、字体许可与大小预算。

桌游 `ResourcePool` 继承通用资源描述，只追加动画和分页文档元数据；旧类型名通过程序集转发保留，JSON 属性顺序保持原指纹。桌游资源插件显式附加动画／文档加载器，牌面、打印及既有视口继续消费相同图像与字体描述。兼容命名空间 `BoardGame.Kernel`／`BoardGame.Runtime` 不表示通用资源程序集依赖桌游程序集；依赖边界由独立测试检查。

## 渲染后端与平台视口

`Rendering.Abstractions` 的 `IDraw2D` 仅提供几何、文字及资源图片绘制；`ViewportTarget` 描述平台句柄、像素尺寸和比例，没有席位、牌桌或规则对象。`IRenderBackend` 是宿主级工厂，`IRenderSurface` 独立拥有每视口设备和缓存。后端描述明确平台与 NativeAOT 支持，不从普通运行成功推断 AOT 兼容。

`RenderingPlugin.Backend` 在 CordiSharp 图形宿主作用域发布唯一 `render.backend`；`RenderingHost.StartAsync` 要求恰好一个此能力且作用域正确，安装目录中未选择的后端不会激活。无界面模式没有此要求，也不激活图形插件。选择在启动后固定，切换需关闭旧宿主和视口后重建。运行实例可依赖父图形宿主，关闭单局不释放父宿主或其他视口。

宿主传入图形线程 dispatch，后端、视口、绘制上下文均验证创建线程。绘制上下文只在当前回调有效，不能跨帧保留，也不能在绘制期间重入、释放设备或替换后端。截图使用同一绘制契约及独立目标，提供者必须在失败时恢复原目标。关闭宿主先关闭子运行作用域，再释放剩余视口，最后释放后端；单个资源释放失败仍尝试其他资源并汇总错误。UI 调用异步启动／关闭必须 await，不同步等待自己的 dispatch。

`Rendering.WindowsDX` 实现普通 Windows 后端，明确不支持 NativeAOT；仅依赖通用绘制／资源契约、MonoGame、字体栅格化和 Windows 绘图支持，不引用桌游。`Rendering.Avalonia.PlatformViewport` 负责原生窗口、输入、DPI、镜头和帧调度。同一顶层窗口选择同一后端，每个视口独立创建设备／纹理，尺寸变化只重建设备资源。框架回调通过视口 RuntimeHost 的 render 阶段执行，展示根没有模拟更新贡献。最后一个视口解除关联后异步关闭图形根；原生窗口由 Avalonia 在移除后的调度边界销毁。

现有 `DesktopViewport`／`TableRenderer` 保留为桌游调用的兼容适配：主题、牌桌画布和快捷键留在 View.MonoGame，设备操作已迁出。适配不会让图形后端按主题启用规则；完整桌游绘制由 board.render 贡献。字体类型保留原命名空间及程序集转发。

CordiSharp 0.2.0 的不同根共用 pump。RuntimeHost 将图形 dispatch 放到线程池发起，插件激活和资源释放以 Task 异步等待，避免 pump 同步等待 UI 时阻塞另一个根的同步内容加载。无 dispatch 的准备插件保持原执行方式；异步等待不会跳过资源释放，作用域关闭仍等待全部任务完成。

## 独立桌游 render

`BoardGame.Presentation` 的 `board.render` 只依赖 `board.visual-source` 和 `render.target`，无权威提交、Lua、CPU 或图形实现引用。可信适配将现场、回放或远程 `ISeatProjection` 与资源组合为只读 `BoardVisual`；图形线程在当前帧内开放 `IDrawingTarget`。平台视口允许显式替换整组展示贡献，默认 Paint 回调也通过同一 render 阶段执行。`InteractiveTable` 使用正式插件组合，截图使用相同绘制链路，不运行 update。

FreeCell 原来由 classic 样式硬编码的标题、区域说明和皇冠已迁入 `samples/freecell/board.json`，通过资源别名 `board.presentation` 显式声明。格式 1 的 captions 支持文字、位置、字号、颜色和可选可见实体锚点；隐藏锚点不产生文字。旧快照仍可绘制牌桌，但不再由引擎凭样式补出这些专属文字；需要保留标题时，显式加入资源声明并重新打包／生成快照，内容身份随之改变。规则、动作及原有回放算法不变，历史记录不得静默套用新指纹。

## 独立交互与提交权限

`BoardGame.Interaction` 承接指针状态、快捷键、牌桌动作菜单和原意图解析，不引用 Runtime、Lua 或任何图形实现。`board.interaction` 消费可信宿主绑定的 `board.submit`：接口只接受版本和命令，没有选择其他席位的参数。两项服务要求安装目录授予 `board.input`，普通展示插件不能取得提交能力；观察和回放只绑定投影，不注册提交目标。

每个输入连接使用单调序号，重复或倒序输入被拒绝；忙碌时收到的输入被消费而不排队。提交前核对投影版本和活动状态，实际会话再次在串行入口检查版本，防止两个视口重复推进。PlayerSession 与 LocalTableSession 使用正式交互插件，最后仍进入唯一 PlaySession update 驱动。关闭输入插件取消尚未完成的提交，关闭会话不发布迟到帧。原 PlayerSession.Resolve 保留为旧调用的显式适配，算法位于独立模块。

## 通用动画和分页

`Presentation.Core` 提供无 UI／桌游依赖的 `TimelineCurve`、`TimelinePlayback`、已解析页内容和 `PageNavigator`。`Presentation.Avalonia.PageShelf` 只接收通用资源、页背景和已解析文字，负责缩放排版、分页、常驻页及独立参考窗口；没有实体查找或表达式执行。页刷新保持各面板页码，结构变化须重建，关闭会释放全部图片和子窗口。

原 AnimationLibrary／DocumentLibrary 作者格式保持不变。`SceneAnimationPlayer` 解析授权场景中的触发计数和实体绑定，交给通用插值；隐藏目标不产生绘制，隐藏来源不参与位移。`DocumentProjection` 在桌游层解析可见属性，再把文字交给通用页面。交互视口使用展示时钟，暂停模拟或等待输入不会冻结已开始的展示动画；停止视口会重置动画和释放页资源，不执行新的命令。资源库改变会清除旧播放和曲线缓存。

## 显式获准装配与可选程序集

`ApplicationCatalog` 接收发行宿主显式提供的工厂，以 `GameRuntime.Load`／`GamePackage.Pack` 和同一 ContentCatalog 完成内容发现、校验和运行。启动时重新核对快照属于当前获准目录，只绑定启动配置实际选择的实现；安装目录中其他格式或能力的工厂不会读取该游戏载荷。没有全局程序集扫描、默认桌游补装或从数据包执行 DLL 的路径。

桌游规则契约位于 BoardGame.Core；Lua／WASM 绑定分别位于 BoardGame.Lua／BoardGame.Wasm；记录和原更新协调器分别位于 BoardGame.Recording／BoardGame.Session。新程序集复用原算法，均无需反向引用默认 Runtime。BoardGame.Hosting 提供可显式组合的普通桌游装配，`definition.board-state` 从已有状态文档解析器生成 format 3 内容，资源由通用 AssetRegistry 加载。无脚本组合不引用 Lua／WASM；脚本组合由宿主另行加入 LuaRuntimePlugins 等获准工厂。

既有 Runtime 是兼容默认组合入口，保留原目录／format 2、PlaySession 与作者调试行为，并转交分离后的实现；它的全量引用不再是新通用宿主的依赖。Player.Hosting 与预编译发行服务不反向依赖桌游实现，默认可执行程序显式安装 Player.Board。旧 `SessionRecording.Replay()` 现在由 Runtime 命名空间的扩展适配供应默认目录校验；选择性宿主必须显式传入其快照验证策略。已编译调用者须与本次程序集版本一起重建，不承诺跨版本托管 ABI。记录数据格式、哈希和算法不变。

普通 BoardGame.Hosting 的内容实例固定来源版本，其记录不能替换为另一份内容。当前此入口通过重建实例切换来源；既有默认组合的作者脚本重载仍保持原行为。所有格式迁移均显式选择目录和加载器，不把原 format 2 包交给 format 3 解析器静默转换。

## 最小实时组合

Sample.Motion 与 motion-lab 提供独立内容、update 和 application.view；ApplicationWindow、ApplicationViewport 只消费通用契约。ApplicationPump 每实例一份，固定步进由 Driver 负责，暂停完成会等待活动更新提交，单步一次固定逻辑时间。绘制从不可变快照读取，多个视口不创建多个 pump。平台输入带来源，失焦和关闭只取消该来源的持续按键。

应用需要填满不同宽高比的窗口时，可实现 `IApplicationView.ForViewport`，为每个视口返回独立的展示对象。宿主沿用实例视图的 Description，仅在当前视口线程读 `visibleCanvas()`。首帧前返回首选画布，之后返回用当前相机逆变换得到的可见矩形。固定画布居中时，宽窗口的 X 或高窗口的 Y 可以为负数。绘制、指针转换和 `IApplicationTextInput.TextInput` 使用同一份视口布局。应用应只从已发布帧读取模拟状态，不保存窗口到实例中。未实现此方法的视图沿用原对象。

实时应用可在 `ApplicationViewDescription.PreferredFrameRate` 设置每秒 1 到 120 次的目标刷新频率。默认 0 保留平台原有的 33 毫秒调度。显式设置后，每个视口按墙钟独立投递绘制请求，只保留一次待绘制请求，绘制仍在图形线程。耗时长的帧不会堆积，也不会增加模拟步数。挂起、关闭或切换后端时，上一代尚未执行的请求失效。

矢量图层应在内容未变时复用 `CanvasTexture`。动画层重复绘制的小型静态 SVG 由当前后端按完整字节内容复用绘制指令。输入上限为 4 KiB、图形记录估算上限为 64 KiB，每个图层渲染器最多保留 64 项。较大的图形仍按原有约束直接绘制。解析失败的输入不缓存，底层资源随设备释放。

`dotnet run --project samples/Minimal.Player -- samples/motion-lab` 可手动运行；也接受正式数据包。最小宿主无需 Kernel、BoardGame.Core、Runtime、Lua 或 Wasmtime。窗口异步加载并保护关闭代次，先停止 pump，再释放视口和实例；玩法与文案均在示例程序集或内容。

## Player 能力与界面

Player.Hosting 不引用桌游、Runtime 默认组合或示例实现。安装入口显式登记 PlayerContribution，使用 CordiSharp 提供 IPlayerProvider；通用宿主读取有预算上限的入口提示，唯一匹配才创建界面，随后仍由对应正式 GameRuntime.Load 完整校验。入口提示不是可信内容，缺少或冲突的提供者不会尝试另一种解析器。快照格式的识别归对应提供者。

Player.Board 承接原开局、种子、席位、控制方式、热座交接、分屏、授权展示、调试窗口及 CLI 兼容行为。Player 程序是安装组合根，同时提供桌游与实时体验；Minimal.Player 只装配实时能力并使用同一通用宿主，无桌游依赖。界面贡献自身不写入游戏启用列表，也不执行模拟；运行能力仍由 game.start.json 决定。每个窗口的贡献上下文保持到窗口关闭，取消未显示窗口也释放上下文。

## Editor 会话贡献

基础 `sessions` 是 ApplicationSessions，基础 `viewports` 是通用应用视口工厂；两者不要求席位、合法命令或桌游投影。获准目录通过独立运行提供者贡献登记，示例目录由 runtime.motion 登记；play.application 只管理可重建面板，卸载面板不重启模拟。暂停等待提交边界，单步固定 1/60 秒；状态轮询不会吞掉正在等待的用户控制。

原 SessionController 改名 BoardSessionController，由 play.board.sessions 提供 `board.sessions`，桌游视口使用 `board.viewports`。桌游控制、Lua 重载、命令时间轴、身份与流程调试仍消费原 IDebugSession，纯展示面板不会取得额外玩家权限。原扩展使用这些旧类型时须重新构建，并将依赖键改为 board.sessions／board.viewports；Editor.SamplePlugin 及其清单已同步。通用面板不显示桌游指令，不支持的内容保留文件编辑。

Application.Debug 定义通用作者调试契约；嵌入与独立 Player 共享同一应用时钟、暂停及单步逻辑。外部传输只用继承的标准输入输出，校验内容快照和获准目录，不监听网络；收到首个实际图形帧后完成握手。启动消息保留 API 1 的单行 JSON，由标准输入输出管道分块读写 UTF-8。握手上限为 256 MiB，与磁盘快照的读取预算一致。普通控制消息仍使用原来的上限。游戏内容仍由 GameRuntime.Restore 重验，单文件 32 MiB、总计 128 MiB 的限制不变。关闭正常发送 stop 并等待退出，超时才终止自己创建的子进程。运行程序集不引用 Editor 或编辑器专用 CordiSharp 插件。

试玩先应用内存文件草稿并捕获不可变 ProjectView，保存来源版本，不写磁盘。文档代次、取消及迟到结果检查保护新文档；面板资源与会话分开释放。EditorPluginScope.OwnAsync 在 UI 线程开始释放 UI 所有者，再异步等待后台清理，不能阻塞 CordiSharp 全局 pump。

## 作者格式、运行校验与能力发现

`author.core` 提供空的格式、操作及 AuthorRuntimes 注册表；具体提供者通过所属 CordiSharp 作者插件登记。通用 project.validate 只协调文件／配置／依赖／运行层次与来源版本，桌游初始动作、CPU 验证归 BoardAuthorRuntime。ApplicationAuthorRuntime 使用同一获准 ApplicationCatalog，从 ProjectView 文件构建内容并执行一次受控更新；没有唯一匹配提供者时明确拒绝，不尝试桌游解析器。文档目录由每个 AuthorPlugin.Documents 贡献，基础发现不再维护桌游主题映射。

默认 CLI 安装目录包含必需的 author.runtime.board 兼容适配登记，保持既有 format 1 作者 profile 可用；这是获准解析能力，不会给非桌游补装运行插件或创建桌游会话。独立安装目录可以不包含该适配。Motion 作者实现位于 Sample.Motion.Authoring，由 CLI 组合根显式装配，工程 author.profile.json 选择 author.motion；格式读写、校验和固定时间运行均使用相同 ProjectView／IProjectEditMode。非桌游通过独立作者运行提供者生成 format 3 数据包，并由通用预编译发行服务导出自己的 Player 组合。

真实 Editor 基础文档使用空目录；author.module 和 author.runtime.board 分别登记原 module 作者格式及桌游内容校验，runtime.motion 登记实时运行和内容校验。未登记专用作者格式时保留通用文件编辑、验证与试玩，不能自动获得桌游面板。保存通过文档绑定的运行提供者校验内容，仍使用原版本冲突与编辑模式提交。参数为空的旧 DocumentWorkspace／ModuleDocument 创建接口继续作为显式兼容 API 保留默认桌游目录，生产 Editor 不使用该默认。

桌游实体／原型、媒介、席位和布局面板要求格式显式声明 `IGameAuthorFormat.Capabilities` 中的 `board.author-model`。通用结构化格式不自动取得桌游模型面板；原 module 提供者声明此能力，state 与非桌游格式按自身模型提供支持。格式子上下文绑定文档代次，切换同格式文档也重建；草稿、选择和 Undo 仍由 documents 持有。

联机客户端的 `OnlinePlayerSession.Projection` 与 `OnlineReplica` 提供 `ISeatProjection`，返回独立复制；身份回放不恢复权威。客户端交互通过仅绑定当前租约的 `IBoardInteractionTarget` 与相同 `board.interaction` 插件解析意图，网络序号和恢复继续由连接门串行管理。观战不装配交互根；这些客户端根不包含模拟更新器。

## 普通导出提供者

默认桌游示例、CLI／GUI 新建模板显式选择 `board.render`；其余规则、CPU、资源插件按示例实际需要保留。渲染元数据放在 BoardGame.Core，真实绘制在 BoardGame.Presentation，实例无界面 update 会排除视口插件。图形入口绑定已安装实现，缺声明或版本不匹配明确拒绝。旧内容只在作者显式运行 `scripts/migrate-board-presentation.py --project <目录>` 后改变身份；旧录制继续配套旧入口／快照使用，详见兼容矩阵。

AuthorExports 是 CordiSharp 所属注册表；无 UI 的 PackageExporter／PlayerExporter 分别提供 project.pack／player.export，Editor 相同 ID 的独立插件登记相同描述和命令。author.export 在 Editor 只持有通用面板与协调服务，面板按提供者元数据生成参数，不按产物类型分支。旧 CLI author.export 是显式组合引用；两个新插件无需相互依赖。

导出选项保存在工作区 ViewState，属于作者视图设置，不进入游戏文件或运行指纹；启停面板／提供者不会清掉配置或文件草稿。缺失所选提供者显示不可用，不自动选择另一种产物。导出捕获 ProjectView 与运行提供者，切换文档取消并忽略迟到通知；取消不发布最终路径。活动提供者不能手动停用，强制关闭则取消并等待完成后释放注册及资源。

普通发行使用 PrecompiledPlayer 校验完整清单、托管依赖和 Windows GUI 入口，再由内容适配器打包。桌游和非桌游使用不同的明确预编译安装组合；非桌游不要求桌游状态、Lua worker 或桌游程序集。

## 贡献与替换入口

可运行的最小实现见 [MotionPlugins.cs](../samples/Sample.Motion/MotionPlugins.cs) 及其 [显式启动配置](../samples/motion-lab/game.start.json)。`motion.definition` 只准备内容；`motion.loop` 声明 update/advance 并在提交动作中发布快照；`motion.view` 提供 `IApplicationView`，由通用视口桥接到 render。资源插件是没有帧回调的纯接口贡献。该示例的状态、输入和目标全部在 Sample.Motion 中，小核心不判断这些语义。

直接贡献回调时，`RuntimePluginDefinition.Execution.Contributions` 必须声明与 `scope.Update(id, callback)` 或 `scope.Render(id, callback)` 一致的名称和阶段。渲染声明 Graphical／Viewport，更新保留 Instance；纯接口只声明 Provides／Requires 并调用 Provide，无需空回调。需要次序时使用 `Before`／`After` 的 `plugin/contribution` 完整键，不用服务依赖顺序代替执行次序。可运行的最小组合与失败示例在 [Application.Tests](../tests/Application.Tests/Program.cs)。

替换实现时，在受信任宿主目录登记新的稳定 ID、版本与契约，启动配置显式选择它，并移除冲突的唯一能力提供者。桌游替换规则仍经 authority 提交；替换展示仍只取得绑定席位投影，不能借 Requires 提升权限。依赖声明改变必须停止并重新装配实例，不能在活动帧中改图。默认 Player 的预编译安装仍绑定 board.render；其他绘制实现须由维护者显式制作匹配的宿主组合，不能仅修改游戏 JSON 就安装代码。

默认桌游配置见 [quick-cards](../samples/quick-cards/game.start.json)，无 Lua／WASM 桌游见 [state-minimal](../samples/state-minimal/game.start.json)。开发使用 .NET 10 SDK；普通作者操作和玩家使用预编译产物。Windows x64 支持普通 WindowsDX 和固定 MonoGame DesktopGL 后端；可选 NativeAOT 导出要求作者安装构建工具链，玩家不需系统 .NET。外部 .NET 插件须显式导入并验证精确实现，原生路径另需兼容声明、严格编译和目标运行验证；Lua 当前不支持原生发行。准确矩阵、工具链与证据见 [原生发布说明](native-publication.md)，这些能力沿用本协议的实例、更新、绘制和释放边界。
