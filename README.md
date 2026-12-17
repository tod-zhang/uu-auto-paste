# UUAutoPaste — UU远程语音输入自动粘贴助手

一个极轻量的 Windows 系统托盘工具，专门解决 **Windows 控制端通过网易 UU远程控制 Mac（或 Windows）** 时，使用 **微信输入法 / 豆包输入法** 等语音输入法识别结果已同步到剪贴板、却需要手动按 `Ctrl + V` 才能粘贴上屏的问题。

## 核心功能

- **自动延迟粘贴**：监听系统剪贴板变化，等待剪贴板同步完成后（默认 `250 ms`），自动通过底层硬件扫描码发送 `Ctrl + V` 上屏。
- **仅在 UU远程窗口激活时生效**：只有当前前台窗口是 UU远程（`GameViewer.exe`）时才会触发，完全不影响日常在其他 Windows 软件中的复制粘贴。
- **防误粘贴与防死循环**：
  - 自动忽略由 `GameViewer` 自身写入的剪贴板变化（避免在 Mac 里按复制同步回 Windows 时误触发粘贴）。
  - 自动忽略用户刚按下 `Ctrl + C` / `Ctrl + X` 后 1.5 秒内的剪贴板变化。
  - 1.5 秒内相同文本去重，避免重复粘贴。
- **高分屏（High-DPI）清晰渲染**：内置 `PerMonitorV2` 清单，在 125% / 150% / 200% 缩放屏幕下字体与托盘图标保持锐利。
- **零外部依赖**：纯 Windows `.NET Framework 4.x` + Win32 API 单文件绿色程序，无需安装额外运行库。

## 使用前提

1. **开启 UU远程剪贴板同步**。
2. 如果你是 **Windows 控制 Mac**：在 UU远程设置中开启 **「Windows 与 macOS 按键映射」**，确保在 Windows 上手动按 `Ctrl + V` 能粘贴到 Mac。

## 使用方法

1. 从 Releases 下载压缩包并解压，双击运行 `UUAutoPaste.exe`。
2. 任务栏右下角（或折叠托盘 `^` 内）会出现绿色 **`UU`** 圆形图标。
3. 在 UU远程窗口的输入框中点出光标，使用微信输入法 / 豆包输入法进行语音输入，说完后文字会自动粘贴上屏。

### 托盘右键菜单

- **状态：已开启 / 已暂停**：一键临时暂停或恢复自动粘贴（暂停时图标变灰）。
- **同步等待延迟**：可在 `150 ms` / `250 ms`（推荐）/ `400 ms` / `600 ms` 间切换。如果跨网环境偶尔贴出上一条旧剪贴板内容，调大到 `400 ms` 或 `600 ms` 即可。
- **严格模式**：仅允许已知输入法进程（微信输入法、豆包输入法等）写入的剪贴板触发。
- **查看实时日志**（或直接双击托盘图标）：查看每次剪贴板变化的来源进程、延迟和粘贴状态，方便排查。
- **开机自启动**：一键开关随 Windows 启动。

## 从源码编译

Windows 10 / 11 自带 `.NET Framework 4.x` 编译器（`csc.exe`），无需安装 Visual Studio：

```powershell
# 编译可执行文件 UUAutoPaste.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 编译并打包发布压缩包到 dist\
powershell -ExecutionPolicy Bypass -File .\package.ps1
```

## License

[MIT](./LICENSE)
