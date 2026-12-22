# 应用视口的矢量图层与网格

这些能力属于可选图形后端。注册、更新、提交与视口释放沿用 [应用循环](application-loop.md)。游戏定义、插件清单和原有 `IDraw2D` 接口保持原格式。

## 接入

在 `IApplicationView.Draw` 的回调内检查 `drawing is IDrawLayers`，按顺序调用 `Layer`、`Scene` 或原有绘制方法。仅实现 `IDraw2D` 的后端仍可工作。若应用必须使用图层，缺失时应明确报告所需能力。

- `Layer(DrawRect, CanvasTexture)` 在逻辑画布的目标矩形绘制带透明度的矢量图层。`CanvasTexture` 宽高分别为 1～4096 像素。原点在左上，Y 轴向下，文字以行顶对齐，旋转使用度。`Save`、`Restore` 用于限定变换与裁切。
- `Scene(DrawRect, MeshScene)` 把一个独立三维场景投影到目标矩形。各场景拥有独立的深度清理。画布缩放、平移或裁切时，投影保持在原始矩形。调用顺序决定二维覆盖关系。
- `MeshPart` 复制三角形列表，每个顶点给出模型空间位置、法线、UV。一个部件支持 1～65535 个三角形。矩阵按 `System.Numerics` 行向量约定依次使用 World、View、Projection。提交时先画不透明物体，再按从远到近的顺序画半透明物体。后者只读深度，透明排序由应用负责。
- `IVectorCanvas.Image` 接受解码尺寸不超过 8192×8192 的栅格图，或不超过 2 MB 的简单静态 SVG。`contain` 为真时等比居中适配。SVG 可使用 viewBox、直系的 path、rect、circle、ellipse、line、text 和实色填充或描边。先展平分组、变换与样式。禁止 DTD，不访问外部资源。不能将此接口视为完整浏览器 SVG 渲染器。

图层和网格在设备上按对象身份缓存。内容不变时复用对象，改变相机无需重建网格或贴图。绘制委托只能访问只读快照，设备重建或切换用途可能再次执行。`IDrawLayers`、`IVectorCanvas` 和设备对象均不得离开有效回调或转移至其他线程。上传时临时使用预乘颜色缓冲区，网格贴图生成多级纹理。视口销毁时释放其设备资源。

## 输入与窗口

在 `ApplicationViewDescription.Input` 组合所需的 `ViewInputOptions`。未设置时保留视口原有的相机缩放、平移和基本键盘操作。

| 选项 | 行为 |
| --- | --- |
| `Wheel` | 将滚轮转换成 `wheel-up`、`wheel-down`，附带画布坐标 |
| `SecondaryButton` | 右键按下与松开传入应用，拖动期间仍接收 `move` |
| `Keyboard` | 增加字母、数字、常用标点、功能键和导航键。独立应用窗口激活后可直接使用键盘 |
| `FixedCanvas` | 自适应画布水平和垂直居中，禁止宿主用鼠标平移或缩放 |

`StartAtCanvasSize` 可请求独立应用窗口按逻辑画布初始化，并限制在当前屏幕工作区内。应用处理 `cancel` 时应清理拖动、按键与临时选择。初次按下和松开分别通过 `key-down`、`key-up` 传递，键名为小写字符串。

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
