# Perch · 外设电量

一个安静的任务栏小工具，用来看一眼键盘、鼠标和手柄还剩多少电；同时保留托盘图标，两种入口都能打开完整面板。

![Perch 面板预览](docs/preview.png)

![任务栏常驻电量条](docs/taskbar-strip.png)

## 支持设备

| 设备 | 读取方式 | 电量精度 |
| --- | --- | --- |
| **VGN V98 Pro**（VID `320F`；PID `5055` 有线 / `5088` 2.4G 接收器） | 键盘接收器的 HID 电量查询 | 1% |
| **Delux 2.4G 鼠标**（VID `1D57` / PID `FA65`，8K 接收器） | 接收器主动推送的 HID 电量报文 | 1% |
| **Xbox 无线控制器**（蓝牙 LE） | Windows 缓存的蓝牙设备电量属性 | 1% |

完整面板采用 Windows 11 浅色卡片风格：柔和渐变背景、白色圆角卡片、深色文字与 Fluent 控件；任务栏电量条采用极简样式：无底色、单色线性图标、极细分隔线，并跟随 Windows 明暗主题切换颜色。

电量按三档显示，面板、任务栏电量条和托盘图标保持一致：

- **≥ 60%**：绿色
- **20% – 59%**：橙色
- **< 20%**：红色

低于 20% 时，面板状态文字也会变为「低电量」。

## 使用

> GitHub 仓库只提交源码；`dist\Perch.exe` 是本地构建产物，已被 `.gitignore` 排除。克隆后请先按「从源码构建」生成 exe。当前开发目录中已经有一份可直接运行的 `dist\Perch.exe`。

1. 双击 `dist\Perch.exe` 启动。首次启动会打开完整面板。
2. 任务栏通知区域左侧常驻一条**极简电量条**，直接显示三台设备的百分比，不需要展开任何菜单。
3. **单击电量条**：打开/收起完整面板。
4. **右键电量条**：
   - 打开面板
   - 立即刷新
   - 开机自动启动
   - 退出 Perch
5. 系统托盘图标也已恢复。左键托盘图标打开/收起面板，右键打开同样的菜单；如果 Windows 11 把它收进了 `^` 溢出区，在 ^ 里可以找到并拖回任务栏。
6. 面板右下角的 `开机自启` 开关与两个右键菜单中的选项等价，写入当前用户的启动项，不需要管理员权限。
7. 如果 Perch 已在运行，再次双击 exe 会直接唤起面板，不会重复启动第二个实例。

按 `Esc`、点击面板右上角的 `×`，或点击桌面其他位置，都会收起完整面板；任务栏电量条和托盘图标会继续保留。

## 行为说明

- 每 **10 秒**主动查询一次 VGN 键盘和 Xbox 手柄；Delux 鼠标由接收器实时推送（约 2 秒一次）。任务栏电量条与托盘提示随每次快照更新。
- Delux 鼠标休眠时不会继续推送，面板会保留最近一次数值并标记为「休眠」；移动鼠标后会自动恢复实时。
- 程序会把最近一次电量缓存在本机。重启后即使设备正在休眠，也能先看到上次的值，同时状态会明确标为休眠/离线。
- 全屏游戏/视频等场景会暂时隐藏任务栏电量条，退出全屏后自动恢复；托盘图标不受影响。
- 所有数据都来自本机的 HID / PnP 接口，不联网、不上传。
- 运行日志：`%LOCALAPPDATA%\Perch\perch.log`
- 最近电量缓存：`%LOCALAPPDATA%\Perch\last-known.json`

## 系统要求

- Windows 10 / 11，64 位
- [.NET 7 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/7.0)（当前电脑已安装）
- 一个可用的 2.4G USB 接收器 / 蓝牙适配器

`dist\Perch.exe` 是单文件程序，不需要安装；直接复制到合适位置即可。如果以后移动了 exe 位置，请在面板里关掉再打开一次「开机自启」，让启动项指向新路径。

## 卸载

1. 关闭「开机自启」开关。
2. 右键任务栏电量条或托盘图标，选择「退出 Perch」。
3. 删除 `Perch.exe`。
4. 如需彻底清理，可删除 `%LOCALAPPDATA%\Perch` 文件夹。

## 从源码构建

```powershell
cd Perch
dotnet build
dotnet publish -c Release -o ..\dist
```

项目使用 .NET 7 WPF，无第三方 NuGet 依赖。

## 已知边界

- Windows 11 已移除传统 DeskBand 任务栏插件支持，因此电量条是一个贴合任务栏、紧邻通知区域的常驻浮层，而不是 Explorer 内置控件。它会跟随主屏任务栏，但不会改变任务栏本身的布局。
- HID 协议来自对具体型号的适配。如果换成其他 VGN 键盘、其他接收器或不同协议版本的设备，可能需要扩展 `VgnProvider` / `DeluxProvider`。
- 只有接收器在位且键盘/鼠标处于可通信状态时才能读到新数值；休眠时会显示上次缓存，而不是伪造实时值。
- Xbox 手柄的百分比来自 Windows 的蓝牙电量缓存；不同固件/连接方式下，Windows 更新该数值的节奏可能略慢于游戏内电量。
- 面板目前固定显示这三类设备；增加更多设备需要调整界面布局。

## 参考

设备协议的实现参考了以下公开资料，仅借鉴协议事实，代码为本项目独立实现：

- [JKWTCN/BatteryMonitor](https://github.com/JKWTCN/BatteryMonitor) — VGN / VXE 系列 HID 电量协议（MIT）
- [alexandrewillame/shark-deck](https://github.com/alexandrewillame/shark-deck) — Beken 8K 接收器报文格式说明
- [muedsa/BluetoothLEBatteryMonitor](https://github.com/muedsa/BluetoothLEBatteryMonitor) — Windows 蓝牙设备电量属性键

## 隐私

Perch 不包含遥测、网络请求或账号系统。它只读取本机的 HID 设备、Windows PnP 属性，并在 `%LOCALAPPDATA%\Perch` 写入日志和最近一次电量。
