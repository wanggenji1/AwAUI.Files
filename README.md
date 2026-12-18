# AwAUI.Files

使用 [AwAUI](https://awaui.com) 创建的文件管理器。界面设计参考了 Files、Arke 以及 Windows 资源管理器的交互与视觉语言，代码为本项目独立实现。

首个版本交付 Windows 桌面宿主，架构按多平台预留。

## 特性

- **浏览**：多标签页、面包屑导航、地址栏前往、列表 / 网格 / 卡片三种视图、列宽对齐、文件夹优先的自然排序；收藏夹、此电脑（真实驱动器与容量）、回收站、暂存站、网络位置。
- **文件操作**：复制 / 剪切 / 粘贴 / 删除 / 重命名（F2）、新建、多选、拖放、批量重命名、压缩与解压；替换采用备份回滚，操作中断不会留下损坏副本。
- **搜索**：持久索引 + 内存查询，逐字输入即时响应；支持当前文件夹 / 子文件夹 / 整台电脑三种范围，类型 / 大小 / 日期筛选、文件内容搜索、搜索历史。
- **效率**：命令面板（`Ctrl+Shift+P`）、前往文件夹（`Ctrl+G`）、快速预览（`Ctrl+P`）、快捷键编辑器、撤销 / 重做、重复文件查找、时间线视图。
- **查看详情**：属性面板（含创建 / 访问时间、SHA-256 按需计算、只读 / 隐藏属性写回）、图片与文本预览、文件夹大小统计。
- **外观**：深浅主题、强调色、界面缩放、列表密度、双语（简体中文 / English）均可配置并持久化。
- **系统集成**：开机启动、托盘、后台运行、Win+E 接管、开始菜单、Shell 原生图标与 SVN / Git 角标。

## 技术架构

分层清晰，UI 与平台解耦：

```
src/
  AwAUI.Files.Core/       纯 BCL 核心：文件模型、目录扫描、索引、搜索、格式化（UI 无关）
  AwAUI.Files.UI/         共享 .awaui 标记与样式，不引用任何平台后端
  AwAUI.Files.Desktop/    Windows 宿主：平台后端注册、Shell 集成、Fluent 主题、窗口
  AwAUI.Files.Core.Tests/ Core 单元测试
AwAUI.Files.slnx
```

- `Core` 不引用 AwAUI 或任何 UI 框架，可在后台线程 / 任意平台调用。
- `UI` 只引用 `AwAUI` 及其控件包，禁止引用 `AwAUI.Desktop*`。
- `Desktop` 是唯一的平台宿主，承担平台检测、窗口创建与平台服务注入。后续 Android / iOS / HarmonyOS / Browser 宿主按同样方式新增，界面层无需改动。
- 依赖版本统一在 `Directory.Build.props`（`net11.0`）。

## 构建与运行

```bat
dotnet build AwAUI.Files.slnx --no-incremental
dotnet run --project src/AwAUI.Files.Desktop
```

默认使用软件渲染，启动快、内存占用低。需要 GPU 加速时可在设置页开启「使用 GPU 加速」，或用命令行参数：

```bat
dotnet run --project src/AwAUI.Files.Desktop -- --gpu
```

其它命令行参数：

- `--no-icons`：不使用 Shell 原生图标（极限省内存场景，回退内置矢量图标）。
- `--bench-search [关键词]`：在程序内跑全盘搜索基准并输出报告，不启动界面。

## 数据

设置与搜索历史保存在 `%APPDATA%\AwAUI.Files\settings.json`，搜索索引缓存保存在 `%LOCALAPPDATA%\AwAUI.Files\index\`。

## 测试

```bat
dotnet test AwAUI.Files.slnx --no-build
```

## 许可证

本项目为独立实现，仅使用 AwAUI 作为 UI 框架。
