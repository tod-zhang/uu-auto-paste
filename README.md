# UUAutoPaste — UU远程语音助手（Windows + macOS）

一个极轻量的跨平台原生桌面助手（Windows 原生 WinForms / macOS 原生 SwiftUI + AppKit），专门解决以下两个高频痛点：

1. **UU远程语音输入自动粘贴**：在网易 UU远程窗口内使用 **微信输入法 / 豆包输入法** 等语音输入法时，识别结果已同步到剪贴板却需要手动按粘贴键上屏——本工具会自动等待剪贴板同步完成，然后自动发送粘贴快捷键。
2. **鼠标中键按压映射语音键（带游戏自动避让）**：将按压鼠标中键全局映射为右侧修饰键（Windows 支持 `右 Alt` / `右 Ctrl`；macOS 支持 `右 Option ⌥` / `右 Control ⌃` / `右 Command ⌘`），按住说话、松开上屏；**检测到当前前台是游戏时自动临时禁用**，切回桌面、网页、微信或 UU远程时**自动恢复**。

## 核心功能

- **现代高分屏主界面**：左键单击右下角托盘 / 顶部状态栏的绿色 **`UU`** 图标即可唤出主控制面板；关闭窗口自动收起到托盘/状态栏继续后台运行。
- **UU远程自动粘贴**：
  - 仅在 UU远程窗口激活时生效，不影响日常在其他应用中的复制粘贴。
  - 可调节同步等待延迟（`150 / 250 / 400 / 600 ms`），防误粘贴与 1.5 秒重复去重。
  - macOS 版额外支持切换粘贴快捷键（`Cmd + V` / `Ctrl + V`），兼容 Mac 控 Mac 和 Mac 控 Windows。
- **本机截图防覆写保护（Windows）**：自动缓存本机截图（支持剪贴板占用重试、`Bitmap` / `PNG` / `image/png` 多格式恢复与切窗零延迟判断），防止 UU远程同步覆写剪贴板后本机 `Ctrl + V` 无法粘贴图片。
- **鼠标中键映射语音键 + 游戏前台自动避让**：
  - Windows 端使用独立高优先级钩子线程 + 异步有序按键注入队列 + Raw Input 驱动层中键松开兜底 + 键鼠双钩子自愈守护 + 修饰键防卡死自动释放，防止长时间运行、休眠唤醒、游戏切窗或远控拦截导致的钩子失效与卡键。
  - 自动识别 Steam / Epic / WeGame / Riot / 米哈游 / Unity / 虚幻引擎 / App Store 游戏分类 / 全屏及无边框全屏游戏，并排除 UU远程、浏览器、微信、桌面等非游戏应用。
  - 支持在界面中添加**自定义游戏进程名单**。
- **实时运行日志与开机自启动**：配置自动持久化保存，开机自启默认静默最小化到托盘/状态栏。
- **零外部运行库依赖**：Windows 单文件 `.exe`，macOS 通用架构 `.app`（Apple Silicon M 系列 + Intel 双架构）。

---

## 快速开始

前往 [Releases](https://github.com/tod-zhang/uu-auto-paste/releases) 下载对应平台版本：

### Windows 版
1. 下载 `UUAutoPaste-*-win-x64.zip` 解压运行，或直接下载 `UUAutoPaste.exe` 双击启动。
2. 确保 UU远程已开启 **剪贴板同步**；如果是 Windows 控制 Mac，同时开启 **Windows 与 macOS 按键映射**（保证手动 `Ctrl + V` 可粘贴到 Mac）。
3. 左键单击任务栏右下角绿色 **`UU`** 图标即可打开主界面。

### macOS 版（macOS 13+，Apple Silicon & Intel 通用）
1. 下载 `UUAutoPaste-*-macos-universal.zip` 解压得到 `UUAutoPaste.app`，拖入「应用程序」文件夹。
2. 首次打开如遇 macOS 未公证提示，右键点击 `UUAutoPaste.app` 选择「打开」，或在终端执行一次：
   ```bash
   xattr -cr /Applications/UUAutoPaste.app
   ```
3. 打开后点击顶部黄色提示条的 **「前往授权」**，在 **系统设置 → 隐私与安全性 → 辅助功能** 中勾选 `UUAutoPaste`（用于全局鼠标中键映射和自动发送粘贴按键）。
4. 左键单击顶部菜单栏绿色 **`UU`** 图标即可打开主界面。

---

## 从源码编译

### Windows（无需安装 Visual Studio，使用系统自带 `csc.exe`）
```powershell
# 编译 UUAutoPaste.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 编译并打包发布压缩包到 dist\
powershell -ExecutionPolicy Bypass -File .\package.ps1
```

### macOS（需安装 Xcode Command Line Tools：`xcode-select --install`）
```bash
chmod +x mac/build.sh
./mac/build.sh v1.2.0
# 生成 dist/UUAutoPaste.app 和 dist/UUAutoPaste-v1.2.0-macos-universal.zip
```

## License

[MIT](./LICENSE)
