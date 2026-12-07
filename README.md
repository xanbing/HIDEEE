# HIDEEE

HIDEEE 是一款轻量的 Windows 免安装工具，可以用独立的全局快捷键隐藏和恢复指定窗口、对应的任务栏按钮和单独选中的托盘图标。HIDEEE 的主窗口也会随快捷键隐藏和恢复。

## 使用

1. 从 [GitHub Releases](../../releases/latest) 下载 `HIDEEE.exe`，双击运行。
2. 在「目标窗口」中勾选要隐藏的窗口，在「托盘图标」中逐个勾选要隐藏的图标。点击「刷新列表」查看新出现的窗口或图标。
3. 按 **Alt+Q** 隐藏，按 **Alt+P** 恢复。在界面中可分别修改两个快捷键，点击「应用」保存。

想让 HIDEEE 自己的托盘图标也随快捷键隐藏，可以在「托盘图标」中勾选 **HIDEEE（本工具）**。按恢复快捷键或再次双击运行 `HIDEEE.exe` 可以打开主窗口。正常退出时，HIDEEE 会恢复已隐藏的窗口和图标。

托盘选项对应当前图标实例，应用重建图标后可能需要重新勾选。其他应用的托盘图标隐藏功能已在 Windows 10 22H2 验证，兼容性取决于 Windows 版本和应用。

## 从源码构建

构建需要 Windows 和系统自带的 .NET Framework 4.x C# 编译器。在仓库目录运行下面的命令。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

生成的程序在 `dist\HIDEEE.exe`。

## English

HIDEEE is a portable Windows utility. Use **Alt+Q** to hide selected windows, their taskbar buttons, selected notification-area icons, and the HIDEEE window itself. Use **Alt+P** to bring them back. Both shortcuts are configurable. The tray list lets you select icons individually, including HIDEEE's own. External tray support has been verified on Windows 10 22H2. Download the executable from [GitHub Releases](../../releases/latest).

## License

[MIT](LICENSE)
