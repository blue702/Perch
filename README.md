# Perch · 外设电量

一个安静的任务栏小工具，用来看一眼键盘、鼠标和手柄还剩多少电；同时保留托盘图标，两种入口都能打开完整面板。

![Perch 面板预览](docs/preview.png)

![任务栏常驻电量条](docs/taskbar-strip.png)

## 支持设备与兼容性

### 已实际验证

| 设备 | 读取方式 | 电量精度 |
| --- | --- | --- |
| **VGN V98 Pro**（VID `320F`；PID `5055` 有线 / `5088` 2.4G 接收器） | 键盘接收器的 HID 电量查询 | 1% |
| **Delux M900 Pro**（VID `1D57` / PID `FA65`，8K 接收器） | 接收器主动推送的 HID 电量报文 | 1% |
| **Xbox Series X\|S 无线控制器**（蓝牙 LE / USB） | Windows PnP 连接状态与蓝牙电量属性，XInput 补充 | 蓝牙 PnP 1%；XInput 为档位近似 |

当前验证组合：**VGN V98 Pro + Delux M900 Pro + Xbox Series X|S 无线控制器**。

### 理论兼容设备

以下型号与当前协议族一致，但未在 Perch 中逐台验证。同一 VID/PID 也可能因固件、接收器版本或设备批次而不响应。

#### VGN / VXE / Evision 键盘（`320F:5055` / `320F:5088`）

| 型号 | 说明 |
| --- | --- |
| VGN V98 Pro V2 | 同一接收器协议族 |
| VGN S99 | 同一接收器协议族 |
| VGN N75 Pro | 同一接收器协议族 |
| VXE75 / VXE75 V2 | 同一接收器协议族；VXE75 有第三方项目确认 |
| VXE V87 | 同一接收器协议族 |
| ATK V75X | 同协议族的其他品牌键盘 |
| Feker Alice80 等 “Wireless Gaming Keyboard” | 同一 Evision 接收器，需实际测试 |

注意：`320F:5088` 不是万能 ID。公开资料中 RAINY 75 PRO、AJAZZ AK966 也使用该接收器，但不会响应已知的 VGN 电量查询，因此不能算支持。

VGN 的鼠标不走这套键盘协议（例如 Dragonfly 系列使用 `3554` / `391D` 等接收器），当前版本不支持。

#### Delux / `1D57:FA65` 接收器

| 型号 | 说明 |
| --- | --- |
| **Delux M900 Pro** | 当前验证型号 |
| Inphic IN10 / IN10R MAX | 同一 `FA65` 接收器；Perch 会显示为「Delux 鼠标」 |
| Attack Shark X8 PRO | 同一 `FA65` 8K 接收器；若报文一致，理论上可读 |

当前代码不校验鼠标型号，只按接收器和五字节报文过滤，所以同一接收器上的其他鼠标也可能工作；但 **其他 Delux 型号、其他接收器或更换为 Nordic 接收器的新批次不保证支持**。

#### Xbox 控制器

| 型号 | 说明 |
| --- | --- |
| **Xbox Series X\|S 无线控制器** | 当前验证型号；蓝牙 LE PnP 可读精确电量 |
| Xbox One S 无线控制器（1708） | 蓝牙 PnP 理论支持 |
| Xbox Elite Wireless Controller Series 2 | 蓝牙 / XInput 理论支持，精度取决于 PnP |
| Xbox One 初代控制器（1537/1697） | 通常通过 USB 或 Xbox 无线适配器走 XInput，只有档位电量 |
| Xbox 360 无线控制器 | 通过 Xbox 360 无线接收器走 XInput，只有档位电量 |
| 第三方 XInput 手柄 | 可能被识别为「Xbox 手柄」，电量取决于设备是否暴露 XInput 电量 |

Xbox 的精确电量来自蓝牙 LE PnP 属性；XInput 只能提供空 / 低 / 中 / 满四档。没有电池的有线手柄只能判断连接，不能给出可靠百分比。

DualSense、DualShock、Switch Pro 等非 XInput 原生手柄不在当前支持范围内。

完整面板采用 Windows 11 浅色卡片风格：柔和渐变背景、白色圆角卡片、深色文字与 Fluent 控件；任务栏电量条采用极简样式：默认无底色、悬停时轻微底色、单色线性图标、极细分隔线，并跟随 Windows 明暗主题切换颜色。

电量按三档显示，面板、任务栏电量条和托盘图标保持一致：

- **≥ 60%**：绿色
- **20% – 59%**：黄色
- **< 20%**：红色

低于 20% 时，面板状态文字也会变为「低电量」。

## 使用

> GitHub 仓库只提交源码；可执行文件作为 GitHub Release 附件发布，不进入 Git 历史。当前开发目录的 `dist\Perch.exe` 可直接运行。

1. 双击 `dist\Perch.exe` 启动。首次启动会打开完整面板。
2. 任务栏通知区域左侧常驻一条**极简电量条**，直接显示在线设备的百分比，不需要展开任何菜单。
3. **单击电量条**：打开/收起完整面板。
4. **右键电量条或托盘图标**：菜单按「位置 / 显示」分组，可调整位置和外观。
   - 移动到屏幕（回到上次在屏幕上的位置）
   - 更多位置：在原菜单内展开左上 / 右上 / 左下 / 右下角（父菜单保持打开）
   - 停靠到任务栏
   - 显示样式：自动（悬停提亮）、淡雅、明亮
   - 任务栏阴影 / 屏幕阴影 / 屏幕背景（默认关闭；屏幕背景为深色半透明遮罩）
   - 全屏时隐藏浮层（默认开启）
   - 开机自动启动 / 退出 Perch
5. 电量条停在任务栏时不能拖动；先用右键菜单「移动到屏幕」或「更多位置」把它移到屏幕，之后可以在屏幕内自由拖动。任务栏上的位置只能通过菜单切换，避免误拖和卡顿。
6. 系统托盘图标也已恢复。左键托盘图标打开/收起面板，右键打开同样的菜单；如果 Windows 11 把它收进了 `^` 溢出区，在 ^ 里可以找到。
7. 面板右下角的 `开机自启` 开关与两个右键菜单中的选项等价，写入当前用户的启动项，不需要管理员权限。
8. 如果 Perch 已在运行，再次双击 exe 会直接唤起面板，不会重复启动第二个实例。

按 `Esc`、点击面板右上角的 `×`，或点击桌面其他位置，都会收起完整面板；任务栏电量条和托盘图标会继续保留。

## 行为说明

- 每 **10 秒**主动查询一次 VGN 键盘和 Xbox 手柄；Delux 鼠标由接收器实时推送（约 2 秒一次）。任务栏电量条与托盘提示随每次快照更新。
- 电量条有两种位置：停靠任务栏（默认，透明样式）或屏幕四角（透明浮层）。停靠时只能通过菜单移出任务栏，移到屏幕后可自由拖动；位置和屏幕样式会保存到 `%LOCALAPPDATA%\Perch\layout.json`，重启后恢复。
- 浮动模式提供三种样式：自动（悬停提亮）/ 淡雅 / 明亮，避免在不同桌面上出现过亮或过灰的观感。
- 任务栏阴影、屏幕阴影和屏幕背景是独立开关，默认关闭；屏幕背景只给浮层加一层深色半透明圆角遮罩，并自动切换为浅色文字，不是全屏遮罩。
- 屏幕浮层默认在全屏应用/视频时自动隐藏，可以在菜单里关闭「全屏时隐藏浮层」；任务栏模式仍然保持全屏隐藏。
- 全屏状态下浮层按显示器物理边缘定位，可以直接贴到最右下角；退出全屏后会回到任务栏上方的工作区。
- 四角位置会按当前设备数量重新计算；手动拖到屏幕边缘的位置恢复时保持贴边，不会向内偏移。
- 离线的设备不会出现在任务栏电量条中；全部设备离线时电量条自动收起，减少占用。
- 判断在线看设备是否有有效上报，而不是只看 USB 接收器是否插着：Delux 鼠标约 10 秒没有上报、VGN 键盘约 20 秒没有成功响应后，会标记为「未连接」。
- 浮动模式下完整面板会从电量条旁边展开，而不是固定跑到屏幕右下角。
- Delux 鼠标休眠或关机后会停止上报，约 10 秒后标记为「未连接」；软件无法区分待机与关机，移动/开机后会自动恢复实时。
- 程序会缓存最近一次电量；重启或离线时先显示上次数值，但状态明确标记「未连接」，不会把缓存当作实时在线。
- 任务栏模式始终在全屏时隐藏；浮层模式只有在「全屏时隐藏浮层」开启时才隐藏。
- 所有数据都来自本机的 HID / PnP 接口，不联网、不上传。
- 运行日志：`%LOCALAPPDATA%\Perch\perch.log`
- 最近电量缓存：`%LOCALAPPDATA%\Perch\last-known.json`

## 系统要求

- Windows 10 / 11，64 位
- [.NET 7 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/7.0)（framework-dependent 发布需要；.NET 7 已结束官方支持，长期建议升级到 .NET 8/9）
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

发布新版本时，推送 `v*` tag（例如 `v1.9.1`）。GitHub Actions 会自动构建 `dist/Perch.exe` 并作为 Release 附件上传；不要把它提交进 Git 仓库。

## 代码结构

- `Perch/App.xaml.cs`：单实例、启动/激活、退出流程
- `Perch/MainWindow.xaml(.cs)`：完整面板、应用控制器、内存回收
- `Perch/TaskbarStripWindow.xaml(.cs)`：任务栏电量条/屏幕浮层、拖动、位置和全屏行为
- `Perch/Services/TrayService.cs`：托盘图标与右键菜单
- `Perch/Services/DeviceMonitor.cs`：后台快照循环和最后已知电量合并
- `Perch/Services/*Provider.cs`：VGN / Delux / Xbox 设备读取
- `Perch/ViewModels/`：面板卡片、电量条项目和状态文本
- `Perch/Services/LayoutStore.cs`、`LastKnownStore.cs`：布局与最近电量持久化

## 资源占用

- 本机在 `--startup` 托盘后台、未打开面板时，空闲 10 秒归还物理页后任务管理器内存约 **5–16 MB**；打开面板时 WPF 渲染资源会回升，关闭后再次降低。
- 启动后、面板关闭后、右键菜单关闭后都会安排一次空闲归还；打开面板或菜单期间不会强制 trim，避免操作时卡顿。
- 托管堆约 9 MB；设备快照和托盘图标更新会去重，旧图标数量有上限，不会随运行时间持续增长。
- 实际数值会随显示器分辨率、DPI、系统主题和 .NET 运行时版本略有差异。

## 已知边界

- Windows 11 已移除传统 DeskBand 任务栏插件支持，因此电量条是一个贴合任务栏、紧邻通知区域的常驻浮层，而不是 Explorer 内置控件。它会跟随主屏任务栏，但不会改变任务栏本身的布局。
- 打开 WiFi/音量/电池等系统快速设置面板时，Explorer 会把任务栏提升到第三方浮层之上，停靠模式下的电量条会被暂时盖住；浮动模式不受此影响。
- 浮动模式通过菜单切换四角位置；当前只保存一个全局位置，多显示器下不会按每台屏幕分别记忆。
- HID 协议来自对具体型号的适配。VGN / VXE / Evision 键盘和 Delux M900 Pro 已适配；其他型号即使 VID/PID 相同，也可能因固件或报文差异而无法读取。
- 只有接收器在位且键盘/鼠标处于可通信状态时才能读到新数值；休眠时会显示上次缓存，而不是伪造实时值。
- Xbox 手柄的百分比来自 Windows 的蓝牙电量缓存；连接状态则优先使用 PnP / XInput。不同固件/连接方式下，Windows 更新电量的节奏可能略慢于游戏内电量。
- 面板目前固定显示这三类设备；增加更多设备需要调整界面布局。

## 参考

设备协议的实现参考了以下公开资料，仅借鉴协议事实，代码为本项目独立实现：

- [JKWTCN/BatteryMonitor](https://github.com/JKWTCN/BatteryMonitor) — VGN / VXE 系列 HID 电量协议（MIT）
- [alexandrewillame/shark-deck](https://github.com/alexandrewillame/shark-deck) — Beken 8K 接收器报文格式说明
- [ferloom/Wireless-Device-Battery-Monitor](https://github.com/ferloom/Wireless-Device-Battery-Monitor) — VGN / Delux / Xbox 兼容设备与协议整理
- [BatteryOnPC 兼容列表](https://batteryonpc.com/compatibility/atk-vxe) — VGN / VXE / ATK 键盘型号
- [Microsoft XInputGetBatteryInformation](https://learn.microsoft.com/zh-cn/gaming/gdk/docs/reference/input/xinputongameinput/functions/xinputgetbatteryinformation?view=gdk-2610) — Xbox 电量档位定义
- [muedsa/BluetoothLEBatteryMonitor](https://github.com/muedsa/BluetoothLEBatteryMonitor) — Windows 蓝牙设备电量属性键

## 隐私

Perch 不包含遥测、网络请求或账号系统。它只读取本机的 HID 设备、Windows PnP 属性，并在 `%LOCALAPPDATA%\Perch` 写入日志和最近一次电量。
