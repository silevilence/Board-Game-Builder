# 应用视口的矢量图层与网格

这些能力属于可选图形后端。注册、更新、提交与视口释放沿用 [应用循环](application-loop.md)。游戏定义、插件清单和原有 `IDraw2D` 接口保持原格式。

## 接入

`CanvasTexture.Font` 可指定 `new CanvasFont(regularBytes, boldBytes)`。使用已声明的内容字节，单个字库上限 32 MiB。省略粗体则复用常规字形。实例会复制字节，应在多层和连续帧间共享。字体授权与随附说明由资源提供者负责。

`CanvasTexture.SystemFamily` 可优先指定系统字体族名。找不到该族或缺少本次文字所需字形时，整段回退至该纹理的 `Font`，未指定时用后端默认字体。`Measure` 和 `Text` 按同一规则选择。此选项不改变静态 SVG 的绘制。两种配置均可省略。

一张纹理上需要混排时，可检查回调内的画布是否实现 `ICanvasTextRuns`。给 `Measure` 和 `Text` 的首参数传同一个 `new CanvasTextStyle(font, systemFamily)`，仅本次调用使用指定字库。省略系统字体族时直接用指定的内容字库，内容字体为 null 时使用设备默认回退。后续普通文字仍使用纹理配置。每台设备分开缓存最近四组内容字体与四组系统字体族，按最近使用顺序淘汰。文本或配置发生变化应提交新纹理。

在 `IApplicationView.Draw` 的回调内检查 `drawing is IDrawLayers`，按顺序调用 `Layer`、`Scene` 或原有绘制方法。仅实现 `IDraw2D` 的后端仍可工作。若应用必须使用图层，缺失时应明确报告所需能力。

- `Layer(DrawRect, CanvasTexture)` 在逻辑画布的目标矩形绘制带透明度的矢量图层。`CanvasTexture` 宽高分别为 1～4096 像素。原点在左上，Y 轴向下，文字以行顶对齐，旋转使用度。`Save`、`Restore` 用于限定变换与裁切。
- `Scene(DrawRect, MeshScene)` 把一个独立三维场景投影到目标矩形。各场景拥有独立的深度清理。画布缩放、平移或裁切时，投影保持在原始矩形。调用顺序决定二维覆盖关系。
- `MeshPart` 复制三角形列表，每个顶点给出模型空间位置、法线、UV。一个部件支持 1～65535 个三角形。矩阵按 `System.Numerics` 行向量约定依次使用 World、View、Projection。提交时先画不透明物体，再按从远到近的顺序画半透明物体。后者只读深度，透明排序由应用负责。
- `IVectorCanvas.Image` 接受解码尺寸不超过 8192×8192 的栅格图，或不超过 2 MB 的简单静态 SVG。`contain` 为真时等比居中适配。SVG 可使用 viewBox、直系的 path、rect、circle、ellipse、line、text 和实色填充或描边。先展平分组、变换与样式。禁止 DTD，不访问外部资源。不能将此接口视为完整浏览器 SVG 渲染器。

图层和网格在设备上按对象身份缓存。内容不变时复用对象，改变相机无需重建网格或贴图。绘制委托只能访问只读快照，设备重建或切换用途可能再次执行。`IDrawLayers`、`IVectorCanvas` 和设备对象均不得离开有效回调或转移至其他线程。上传时临时使用预乘颜色缓冲区，网格贴图生成多级纹理。视口销毁时释放其设备资源。

WindowsDX 为矢量图层和网格纹理选择与 [Skia 平台像素顺序](https://learn.microsoft.com/en-us/dotnet/api/skiasharp.skimageinfo.platformcolortype?view=skiasharp-3.119)相配的上传格式。平台为 BGRA 时，对应 [MonoGame 的 Bgra32](https://docs.monogame.net/api/Microsoft.Xna.Framework.Graphics.SurfaceFormat.html)。配套 DesktopGL 对该格式没有支持，保留 RGBA 和 Color。两端仍使用预乘透明度，调用方统一传 `DrawColor`。两个真实设备测试会检查奇数宽度的半透明叠色，以及非对称红蓝值的网格采样。

## 输入与窗口

在 `ApplicationViewDescription.Input` 组合所需的 `ViewInputOptions`。未设置时保留视口原有的相机缩放、平移和基本键盘操作。

| 选项 | 行为 |
| --- | --- |
| `Wheel` | 将滚轮转换成 `wheel-up`、`wheel-down`，附带画布坐标 |
| `SecondaryButton` | 右键按下与松开传入应用，拖动期间仍接收 `move` |
| `Keyboard` | 增加字母、数字、常用标点、功能键和导航键。独立应用窗口激活后可直接使用键盘 |
| `FixedCanvas` | 自适应画布水平和垂直居中，禁止宿主用鼠标平移或缩放 |

`StartAtCanvasSize` 可请求独立应用窗口按逻辑画布初始化，并限制在当前屏幕工作区内。应用处理 `cancel` 时应清理拖动、按键与临时选择。初次按下和松开分别通过 `key-down`、`key-up` 传递，键名为小写字符串。

## 可选精细按键

应用在 `ApplicationViewDescription.Input` 同时选择 `Keyboard | DetailedKeys` 后，仍从 `ViewportInput` 接收 `key-down` 和 `key-up`。按下时的 `Shift`、`Control`、`Alt` 在配对松开时保持不变。单独按修饰键不生成操作。视口取消或失焦后丢弃持有状态，应用应按来源释放自己的操作。旧应用未选择此选项时仍合并数字键并过滤 Ctrl、Alt 组合。

- 字母用小写英文，主键盘数字用 `0` 至 `9`，功能键用 `f1` 至 `f24`。支持 `insert`、常用 OEM 标点键（按美式布局未按 Shift 时的符号命名，包括等号）及 `oem-102`。文字仍使用系统提交的实际字符。
- 小键盘上报 `num-0` 至 `num-9`、`num-enter`、`num-multiply`、`num-add`、`num-subtract`、`num-decimal`、`num-divide`。数字锁关闭后，系统送达的导航键仍按导航键处理。
- 中键与侧键为 `mouse-middle`、`mouse-x1`、`mouse-x2`。启用时中键交给应用，左键和右键仍走指针契约。
- 系统保留键组合不保证送达。Alt+F4、Alt+空格、Alt+Tab、Alt+Esc 留给系统。输入法组合与已启用的粘贴优先。应用应区分编辑和快捷键上下文，避免同时消费普通字符和提交事件。

## 视口文本输入

在使用 `Keyboard` 的应用视图上实现 `IApplicationTextInput`。宿主从已发布的展示状态读取 `TextInput`。没有编辑目标时返回 `null`，此时该子窗口只用物理按键。开始编辑时返回 `new TextInputRequest(id, caret)`，其中 `caret` 是逻辑画布上的光标矩形。目标改变时递增 `id`，同一目标内光标移动保持它不变。第三个参数 `AcceptPaste` 默认关闭，开启后只在视口获焦、没有组合且收到粘贴操作时读取最多 64 KiB 的 Unicode 剪贴板。

| 输入事件 | 数据与消费 |
| --- | --- |
| `text-edit` | `Text` 为当前组合预览，可为空。替换临时预览 |
| `text-commit` | `Text` 为一批新确认的文字，同样的文字可重复提交 |
| `text-end` | 组合结束或取消，清除临时预览 |
| `key-down`、`key-up` | `Shift` 表示修饰键。普通字符由确认事件交付，组合期间不把候选数字、方向和确认等按键同时作为命令 |
| `focus-lost` | 视口离开可输入状态。另有独立的 `cancel` 用于释放按键或指针，捕获取消和缩放也可能发送。不要依赖这两个事件的先后顺序 |

用 `ViewportInput.Source` 区分视口，用 `TextSession` 核对目标。游戏通过更新队列消费确认文字，识别过期会话。一个输入法可能分批交付同一句，按内容去重会吞字。编辑选择、退格、过滤与文本布局由应用负责。

在 Windows 上，同一线程的多个窗口可能共用[默认输入上下文](https://learn.microsoft.com/windows/win32/intl/input-context)。单靠恢复默认关联，在隔离桌面的新线程中也可能取不到上下文。每个支持文字的原生视口在所属线程调用 [ImmCreateContext](https://learn.microsoft.com/windows/win32/api/imm/nf-imm-immcreatecontext) 创建自己的上下文。编辑时关联，离开编辑或失焦时取消组合并解除关联，下一次编辑继续使用。拆除视口时恢复原来借用的关联，只[销毁自己创建的上下文](https://learn.microsoft.com/windows/win32/api/imm/nf-imm-immdestroycontext)。若系统无法创建，则尝试借用原关联或默认上下文。宿主不替用户切换输入语言。

当请求键盘的视口直接占用整个窗口内容时，切换全屏可能把焦点临时交给所属窗口。收到 [WM_KILLFOCUS](https://learn.microsoft.com/windows/win32/inputdev/wm-killfocus) 时立即结束组合并清除按键。仅当接收者是该窗口时，延后一个界面调度检查。所属窗口仍活动、焦点仍停在它上面且内容未切换，才将键盘交回视口。恢复成功后继续原输入会话，否则通知失焦。切出到其他程序和编辑器中的嵌入视口仍立即报告失焦。

Windows 使用独立子窗口上的 [IMM 上下文关联](https://learn.microsoft.com/en-us/windows/win32/api/imm/nf-imm-immassociatecontext)，仅在编辑期间关联。视口按缩放和平移变换候选位置，自绘预编辑时按 [WM_IME_SETCONTEXT](https://learn.microsoft.com/en-us/windows/win32/intl/wm-ime-setcontext) 隐藏系统组合字符串，保留系统候选。主动处理 [WM_IME_COMPOSITION](https://learn.microsoft.com/en-us/windows/win32/intl/wm-ime-composition) 的确认结果，避免将同一结果再送入默认过程。

下方两套图形测试共用 `TextInputChecks`。2026-12-27 在 Windows x64 通过两个实际视口的消息注入，覆盖禁用文本、组合和选词键、重复汉字、扩展面字符、切换目标、失焦恢复和来源隔离。WindowsDX 与 DesktopGL 关闭后设备、后端与原生窗口均为零。这些检查没有操作真人输入法词库或系统剪贴板，具体候选窗口仍需在目标输入法复验。

## 从源码调试

调试版编辑器可通过进程环境变量 `BGB_DEBUG_PLAYER` 指定独立调试 Player 的完整可执行文件路径。未配置或使用相对路径时沿用原工具包与开发目录查找顺序。与运行插件一起调试时，用既有的 `BGB_RUNTIME_PLUGIN_STORE` 指向本次调试安装的插件目录。路径属于宿主配置，不写入游戏包。启动外部调试需要用 `-p:EnableEditorDebug=true` 编译的 Player。编辑器应用试玩支持当前工作区草稿，重新开始试玩才会加载新快照。

## 回归

在 Windows x64 使用已经构建的固定版本 MonoGame 依赖。从引擎仓库根目录运行

```powershell
dotnet build BoardGameBuilder.slnx -c Debug
pwsh -NoProfile -File scripts/check-boundaries.ps1
dotnet run --no-build -c Debug --project tests/Rendering.Tests
dotnet run --no-build -c Debug --project tests/Rendering.WindowsDX.Tests -- .scratch/application-loop/windows-layers.json --offscreen
dotnet run --no-build -c Debug --project tests/Rendering.DesktopGL.Tests -- .scratch/application-loop/gl-layers.json --offscreen
```

两套后端共享 `tests/Rendering.Graphics/LayerChecks.cs`。检查裁切、静态 SVG 等比适配、深度遮挡、后续精灵批次、重复绘制缓存、默认与自定义输入、设备重建和回调过期。检查报告须显示成功，关闭后设备、后端及原生窗口数量均为零。
