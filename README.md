# VolumeStep1

**Windows 音量 1% 步进 + 猫羽雫风格音量浮层**
A tiny Windows tray-less tool: intercept the media volume keys and move the volume by **1 %** per press, with a custom rounded OSD card instead of the system volume bar.

C# / WinForms · 单文件源码 · 无第三方依赖 · 多显示器自动适配

**下载即用 / Download**: [Releases](https://github.com/lilonghui123/VolumeStep1/releases/latest)（VolumeStep1.exe + watchdog.vbs，免编译）/ prebuilt binaries, no build needed

---

## 中文

### 这个工具解决什么问题

ROG Azoth X（夜魔 X）等键盘的旋钮，在“音量调整”档位上是由键盘固件直接发送系统的标准音量键（HID Consumer: Volume Increment / Decrement）。Windows 对这两个键固定一次 2 %，奥创（Armoury Crate）里没有步长设置，所以只能在 Windows 侧拦截按键，自己改步长。

本程序拦截 `VK_VOLUME_UP` / `VK_VOLUME_DOWN`，读到当前音量后 ±1 % 写回，并用自绘浮层替代系统音量条。

### 效果

- 每按一次旋钮/音量键：**1 %**（可改成任意步长）
- 屏幕左上角弹出奶白圆角卡片：左侧圆形头像、右上大号百分比、下方渐变音量条、署名小字
- 淡入停留后淡出，**不抢焦点、鼠标穿透、不进任务栏**
- 接了几块屏就同时弹几张卡（每块屏左上角一张，一起淡入淡出）
- 音量到 0 % / 100 % 时也吞掉按键，不会再触发系统那条 2 % 音量条

### 使用

```bat
VolumeStep1.exe                  :: 1% 步进 + 浮层（默认）
VolumeStep1.exe --step 2         :: 恢复系统原来的 2%
VolumeStep1.exe --noosd          :: 只要 1% 步进，不显示浮层
VolumeStep1.exe --log vol.log    :: 把每次调整写进日志，便于排查
```

无窗口、无托盘图标，运行即在后台生效。想临时关掉：任务管理器结束 `VolumeStep1.exe`，音量键立刻回到系统默认 2 %。

### 开机自启与自愈（可选）

`watchdog.vbs` 是配套守护脚本：以隐藏窗口运行，每 5 秒确认 `VolumeStep1.exe` 是否还活着，不在就立刻拉起，并把启停写进 `watchdog.log`。

```bat
wscript.exe watchdog.vbs
```

把它放进「启动」文件夹（`shell:startup`）的快捷方式即可开机自启；也可以注册一个每 5 分钟重复的计划任务，防止守护本身被“清理后台”类工具杀掉。

### 换头像

把正方形图片存成 `avatar.png`（建议 ≥ 256 px）放在 exe 同目录，重启进程生效。头像不随仓库分发，请自备有权使用的图片。

### 编译

无需安装任何 SDK，用 Windows 自带的 .NET Framework 编译器：

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:VolumeStep1.exe VolumeStep1.cs
```

### 说明

- 只处理音量加/减两个键；静音键（旋钮垂直按下）仍交给系统
- 音量读写走 Core Audio（`IAudioEndpointVolume`），与系统音量面板一致
- 换分辨率或插拔显示器后，重启程序即可重新适配浮层位置

---

## English

### Why

The knob on keyboards like the ROG Azoth X sends the standard HID consumer volume keys, and Windows always moves the volume by 2 % per press — there is no step-size setting in Armoury Crate. The only place to change it is on the Windows side, by intercepting the keys.

This tool swallows `VK_VOLUME_UP` / `VK_VOLUME_DOWN`, reads the current volume and writes it back with a **1 %** step, and draws its own OSD card instead of the system volume bar.

### Features

- **1 % per press** (configurable), and the system's own 2 % OSD never appears again
- Rounded cream card at the top-left of each screen: circular avatar, big percentage, gradient level bar, small caption
- Fades in/out, never steals focus, click-through, no taskbar entry
- One card per monitor, all fading in and out together
- Keys are still swallowed at 0 % / 100 %, so the system volume bar cannot pop up

### Usage

```bat
VolumeStep1.exe                  :: 1% step + OSD (default)
VolumeStep1.exe --step 2         :: back to the system's 2%
VolumeStep1.exe --noosd          :: 1% step without the card
VolumeStep1.exe --log vol.log    :: log every adjustment
```

No window, no tray icon. To turn it off temporarily, end `VolumeStep1.exe` in Task Manager and the keys return to the system default.

### Auto-start and self-healing (optional)

`watchdog.vbs` runs hidden, checks every 5 seconds whether `VolumeStep1.exe` is alive and restarts it immediately if not, logging to `watchdog.log`. Point a shortcut in your Startup folder (`shell:startup`) at it, or use a repeating scheduled task so it also survives background-cleaner tools.

### Avatar

Drop a square `avatar.png` (≥ 256 px) next to the exe and restart. No artwork is bundled — use an image you are allowed to use.

### Build

No SDK required, just the .NET Framework compiler that ships with Windows:

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:VolumeStep1.exe VolumeStep1.cs
```

### Notes

- Only the volume up/down keys are handled; the mute key still goes to Windows
- Volume is read/written through Core Audio (`IAudioEndpointVolume`), matching the system slider
- After changing resolution or plugging monitors, restart the app to rebuild the OSD windows

---

## 预览 / Preview

![音量浮层预览](docs/preview.png)
