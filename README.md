# HIDEEE

HIDEEE 是一款轻量的 Windows 免安装工具，可以分别用全局快捷键控制选中的窗口、对应的任务栏按钮和选中的托盘图标。

## 使用

1. 从 [GitHub Releases](../../releases/latest) 下载 `HIDEEE.exe`，双击运行。
2. 在「目标窗口」中勾选要隐藏的窗口。默认按 **Alt+Q** 隐藏，按 **Alt+P** 恢复。
3. 在「托盘图标」中按图案和名称逐个勾选图标。默认按 **Ctrl+1** 隐藏，按 **Ctrl+2** 恢复。
4. 点击「刷新列表」查看新出现的窗口或图标。四项快捷键都可以修改，点击「应用」保存。

「托盘图标」页上方会显示 HIDEEE 自己的图标，可以用它旁边的按钮手动隐藏或显示。点击「本工具收起到托盘」会确保该图标可用。双击 HIDEEE 的托盘图标或从其菜单选择「打开 HIDEEE」可重新打开主窗口。正常退出时，HIDEEE 会恢复已隐藏的目标窗口和图标。

托盘选项对应当前图标实例，应用重建图标后可能需要重新勾选。其他应用的托盘图标隐藏功能已在 Windows 10 22H2 验证，兼容性取决于 Windows 版本和应用。

## 从源码构建

构建需要 Windows 和系统自带的 .NET Framework 4.x C# 编译器。在仓库目录运行下面的命令。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

生成的程序在 `dist\HIDEEE.exe`。

## English

HIDEEE is a portable Windows utility. Use **Alt+Q / Alt+P** to hide and restore selected windows and their taskbar buttons, and **Ctrl+1 / Ctrl+2** for selected notification-area icons. All four shortcuts are configurable. The tray list shows each icon alongside its name and has a separate manual control for HIDEEE's own icon. Use the app's own button to tuck it into the notification area and its tray menu to reopen it. External tray support has been verified on Windows 10 22H2. Download the executable from [GitHub Releases](../../releases/latest).

## License

[MIT](LICENSE)
