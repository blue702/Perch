# 第三方协议资料说明

Perch 在实现设备电量读取时，参考了以下公开项目的协议整理。项目中没有复制这些项目的源代码；设备命令、报文布局等事实性信息用于本项目的独立实现。

1. **JKWTCN/BatteryMonitor** (MIT License)
   - https://github.com/JKWTCN/BatteryMonitor
   - 参考内容：VGN V98 Pro / VXE 系列键盘的 2.4G HID 电量查询命令与响应字段布局。

2. **alexandrewillame/shark-deck**
   - https://github.com/alexandrewillame/shark-deck
   - 参考内容：Beken 8K 接收器（`1D57:FA65`）的 HID 通知集合与电量报文格式。

3. **muedsa/BluetoothLEBatteryMonitor**
   - https://github.com/muedsa/BluetoothLEBatteryMonitor
   - 参考内容：Windows Bluetooth LE 设备属性 `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2` 为电量百分比。

Perch 的界面、设备适配代码和图标均为本项目原创。
