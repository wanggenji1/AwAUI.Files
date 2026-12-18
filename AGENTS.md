# AwAUI.Files 开发约定

## 每轮修改后的固定验证闭环（强制）

每次修改任何代码或标记后，**必须按顺序完整执行**以下三步，全部通过才算完成：

```bat
awaui check <改动的 .awaui / CSS 文件或目录>
dotnet build AwAUI.Files.slnx --no-incremental
dotnet test AwAUI.Files.slnx --no-build
```

- `awaui check` 是第一步：它在构建期直接对 `.awaui` 标记、属性名、CSS 给出**精确到行号**的诊断，退出码 1 表示有错。这一步比 `dotnet build` 快得多，能在 Roslyn 生成代码之前就抓出标记错误，形成最短的自动修复闭环。**禁止跳过这一步，也不要再用 build 的 C# 报错去反推标记问题。**
- Windows 下若 `awaui` 命令找不到，先把它加入 PATH：`set PATH=%USERPROFILE%\.dotnet\tools;%PATH%`。
- CLI 包为 `AwAUI.Cli`（命令名 `awaui`），本项目使用 `0.2.19`，与各 AwAUI NuGet 包版本一致。
- 构建前若 `AwAUI.Files.Desktop.exe` 正在运行会锁 DLL，先 `taskkill /f /im AwAUI.Files.Desktop.exe`。

## 架构与 API 约束（遵循 AwAUI 官方 14 条反幻觉规则）

- 分层：`Core`（纯 BCL，无 UI/平台依赖）→ `UI`（共享 `.awaui`，不引桌面后端）→ `Desktop`（Windows 宿主与平台后端）。多平台后续只加宿主工程。
- 标记：只用 6 个内建元素 `div` / `text` / `span` / `img` / `svg` / `input`；内建元素用小写 `class`，C#/`.awaui` 组件用 PascalCase `Class`。
- 图标：`<Icon Document="@LucideIcons.Xxx" Size="16px" />`，不存在 `LucideIcon` 组件。
- 状态：用 `State<T>`；集合更新用不可变写法 `.Update(list => [...])`，不要 `.Value.Add(...)`。
- `@foreach` 必须带 `@key`。
- 平台能力走 `Root?.Input.Clipboard` / `Root?.Launcher` / `Root?.StorageProvider` 等可空抽象，不在共享 UI 里直接调具体平台 API。
- `.awaui` 标记层不支持 `drag*` / `drop` 事件（AW4012）；拖放需走窗口级 `IWindowDragDropEvents`。

## 参考文档

- `docs/awaui/`：本地化的官方文档（`00-rules.txt`、`01-quickstart.txt`、`02-csharp.txt`、`03-fluent.txt`、`04-platforms.txt`、`05-visuals.txt`、`state.md`、`build-with-ai.md`）。
