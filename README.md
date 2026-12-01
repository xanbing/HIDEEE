# HIDEEE

HIDEEE 是一款轻量的 Windows 免安装工具。勾选一个或多个窗口后，可用独立的全局快捷键隐藏和恢复这些窗口。隐藏时，对应的任务栏按钮也会消失。

## 使用

1. 从 [GitHub Releases](../../releases/latest) 下载 `HIDEEE.exe`，双击运行。
2. 勾选要隐藏的窗口。刚打开的窗口如果还没出现在列表里，点击「刷新列表」。
3. 按 **Alt+Q** 隐藏，按 **Alt+P** 恢复。在界面中可分别修改两个快捷键，点击「应用」保存。

点击「本工具收起到托盘」可以收起 HIDEEE 自己的配置窗口。双击 HIDEEE 的托盘图标可以重新打开界面。正常退出时，HIDEEE 会恢复已隐藏的窗口和图标。

系统托盘图标按进程隐藏和恢复。同一进程的多个窗口可能共用一个托盘图标。托盘功能已在 Windows 10 22H2 验证，兼容性取决于 Windows 版本和应用。

## 从源码构建

构建需要 Windows 和系统自带的 .NET Framework 4.x C# 编译器。在仓库目录运行下面的命令。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

生成的程序在 `dist\HIDEEE.exe`。

## English

HIDEEE is a portable Windows utility. Select the windows you want to hide, then use **Alt+Q** to hide them and their taskbar buttons or **Alt+P** to bring them back. Both global shortcuts can be configured independently. Notification-area icons are handled per process, with tray support verified on Windows 10 22H2. Download the executable from [GitHub Releases](../../releases/latest).

## License

[MIT](LICENSE)
