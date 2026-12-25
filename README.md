# Desk HUD · 桌面小仪表盘

一个常驻桌面的无边框小窗：**鼠标电量、CPU、内存、GPU、显存、网络、延迟、待办**，合成一块不抢焦点的小面板。

C# / .NET Framework 4.x，零第三方依赖，`csc` 直接编译；内置深/浅主题、极简模式、全屏自动极简、低功耗与指标循环录制。

![深色主题](screenshots/dark.png)

## 电量与延迟检测

ATK 373B 有线 1312 优先于无线 12CD。插拔后自动重读，USB 无有效回复时不沿用接收器读数。
右键可选自动、内地或海外。自动模式依次尝试 223.5.5.5、119.29.29.29、1.1.1.1，记住可用节点，每 60 次成功后重新选择。旧配置 1.1.1.1 视为自动。
优先 ICMP，受限或超时时回退 TCP 443。悬停可查看来源。代理可能使 TCP 只反映本地握手。
运行 DeskHud.exe --diagnose 后可在 hud.log 检查实际回包与延迟。

## 功能

- **时钟**：大字号时间 + 日期 / 星期
- **鼠标电量**：ATK / VXE 2.4G 接收器的厂商 HID 协议（usage page `0xFF05`，Report ID `0x08`，请求 `7D 72 02 00 01 07 01`，电量 = 回复第 7 字节）；收不到回复时保留上次读数并转灰
- **CPU**：`GetSystemTimes` 差值，带 30 秒趋势
- **内存**：`GlobalMemoryStatusEx`，显示占用率与已用 / 总量
- **GPU**：NVML（驱动自带 `nvml.dll`）读利用率、温度、整卡功耗；支持的机型显示风扇转速
- **显存**：NVML 读已用 / 总量，单独一行
- **网络**：`GetIfTable` 计数差分，上下行速率 + 60 秒 sparkline
- **待办**：读本机 `todos.json`，列出 `status=open` 的前 3 条，按截止日排序
- **阈值提醒**：电量 ≤ 20% 闪红、内存 ≥ 90% 变红、GPU ≥ 85°C 变红
- **主题 / 极简**：深色、浅色；极简模式只留时钟、电量、GPU、显存、延迟
- **全屏自动极简**：全屏游戏 / 视频时自动收缩，离开后恢复（有防抖，不会闪缩）
- **低功耗**：空闲 ≥ 30 秒或全屏时降低刷新、暂停动画，数值仍然实时
- **指标录制**：每 5 秒写一行 CSV，按小时分段，只保留最近 72 小时（类似行车记录仪循环覆盖）

## 运行

直接双击 `DeskHud.exe`（仓库里附带的是用同一份源码编译的版本）。

如果 Windows 弹出「打开文件 – 安全警告」，改用 `launch.vbs`：
WScript 走 `CreateProcess`，不经过 Explorer 的 `ShellExecute`，不会触发提示。

**开机自启**：右键菜单里的「开机自启」会尝试写入 `HKCU\...\Run`；低权限环境写不进去时，会提示你改用任务计划程序或启动文件夹。

## 构建

需要 Windows 自带的 .NET Framework 4.x（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`）：

```bat
build.cmd
```

源码在 `src/`，无 NuGet、无第三方 DLL。含中文源码已用 `/codepage:65001` 编译。

## 配置

首次运行会在 exe 旁边生成 `hud-config.json`：

| 字段 | 说明 |
| --- | --- |
| `x` / `y` | 窗口位置（拖到屏幕边缘会自动吸附并记住） |
| `opacity` | 透明度，默认 0.96 |
| `theme` | `dark` / `light` |
| `compact` | 是否手动极简 |
| `focusMode` | 是否启用全屏自动极简 |
| `metricsLog` / `metricsHours` / `metricsIntervalSec` | 指标录制开关、保留小时数、采样间隔 |
| `todosPath` | 待办 JSON 的路径，默认 exe 同目录的 `todos.json` |
| `batteryLevel` / `batteryAt` | 上次读到的鼠标电量与时间（重启后先显示上次值） |

## 待办文件

`todos.json` 的格式如下（可直接复制 `todos.example.json` 改）：

```json
{
  "items": [
    { "title": "提交报告", "due": "2026-12-01", "dueText": "12-01", "source": "manual", "status": "open", "num": 1 },
    { "title": "已经做完的事", "due": "2026-11-20", "dueText": "11-20", "source": "manual", "status": "done", "num": 2 }
  ]
}
```

只显示 `status=open` 的条目；没有截止日的条目排在后面。文件不存在时面板显示「暂无未完成待办」，不报错。
这个格式与本项目作者的邮件日报工具兼容——如果不用邮件日报，手写这个 JSON 即可。

## 指标日志

`logs\metrics\metrics-YYYYMMDD-HH.csv`，按小时分段，每段自带表头：

```
ts,cpu,mem,memGb,gpu,vram,gtemp,gpow,netIn,netOut,ping,pingOk,bat
```

`ping` 超时记 `-1`，`bat` 未知记 `-1`。用 Excel 直接打开即可。默认保留最近 72 个文件，换段时自动删最旧的。

## 自检命令

| 命令 | 作用 |
| --- | --- |
| `DeskHud.exe --selftest` | 把 CPU / 内存 / GPU / 网络 / 电量实测结果写进 `hud.log` |
| `DeskHud.exe --preview out.png --scale 1.5 [--theme light] [--compact] [--warn]` | 不显示窗口，渲染静态预览 |
| `DeskHud.exe --capture out.png` | 启动真实窗口，4.5 秒后截取自身区域并退出 |
| `DeskHud.exe --wininfo` | 打印当前前台窗口的 class / title / 矩形（排查全屏检测） |
| `DeskHud.exe --snaptest` | 验证贴边吸附的计算 |
| `DeskHud.exe --pingtest` / `--icmptest` | 验证延迟探测 |

## 已知限制

- **GPU / 显存只支持 NVIDIA**（NVML）；没有 N 卡时两行显示 `--`。
- **鼠标电量只支持 ATK / VXE 的 2.4G 接收器**（VID `0x373B`）；其他设备会显示 `--`，因为用的是厂商私有 HID 协议。
- **延迟优先走 ICMP**；如果进程是低权限（沙盒 / 受限帐户），Windows 会拒绝 ICMP，程序自动退化为 TCP 443 握手计时，数值会比 `ping.exe` 略高。
- 全屏检测按「前台窗口矩形是否覆盖整个显示器」判断，已排除桌面、任务栏、锁屏、最大化窗口与 UWP 外壳；个别游戏的重叠窗口可能误判，可用 `--wininfo` 排查。
- 低权限进程不能注册托盘图标、不能写 `HKCU\...\Run`，所以本程序用悬浮窗而不是托盘。
- 指标日志与配置都是纯文本；没有网络请求（延迟探测除外），没有遥测。

## 截图

| 深色 | 浅色 |
| --- | --- |
| ![深色](screenshots/dark.png) | ![浅色](screenshots/light.png) |

| 极简 | 阈值告警 |
| --- | --- |
| ![极简](screenshots/compact.png) | ![告警](screenshots/warning.png) |

## 许可

MIT，见 [LICENSE](LICENSE)。

