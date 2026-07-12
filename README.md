# 窗口置顶助手

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![.NET Framework](https://img.shields.io/badge/.NET-Framework%204.8-blueviolet)](AlwaysOnTopKeeper.csproj)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6)](Program.cs)

一个轻量的 Windows WinForms 小工具。选择任意普通应用窗口后，它会持续把该窗口维持在普通窗口之上，同时不抢占鼠标或键盘焦点。

## 使用

1. 运行 `AlwaysOnTopKeeper.exe`。
2. 在下拉列表中选择目标应用窗口。
3. 点击“置顶选中的窗口”。
4. 点击右上角关闭按钮会将工具隐藏到通知区域；双击托盘图标可重新显示。
5. 在托盘菜单中选择“退出（并取消置顶）”即可干净退出。

## 行为说明

- 工具每秒检查一次目标窗口，因此目标应用重新创建窗口时会尝试自动继续置顶。
- 如果目标应用原先就已置顶，取消本工具的管理时不会更改它原有的置顶状态。
- 如果目标应用以管理员身份运行，Windows 的权限隔离可能阻止普通权限的工具修改它。请也以管理员身份运行本工具。
- 其他置顶窗口、独占全屏应用、UAC 安全桌面等 Windows 特殊场景仍可能显示在目标窗口之上。

## 源码与构建

项目使用 C# WinForms，目标为 .NET Framework 4.8；在 Windows 10/11 上无需额外随程序分发运行时。可直接用 Visual Studio 打开 `AlwaysOnTopKeeper.csproj`，或用 Windows 自带的 .NET Framework 编译器构建：

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /out:AlwaysOnTopKeeper.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll Program.cs
```
