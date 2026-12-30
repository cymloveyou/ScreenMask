# ScreenMask 屏幕遮罩锁

一个 Windows 小工具：手动双击启动后先弹出设置小窗，点“现在锁屏”即显示**毛玻璃遮罩**并锁住键鼠；后台程序和 OBS 录屏照常运行，按自己设定的按键组合 + 密码解锁。

> 适合“人还在电脑前不想让系统锁屏/休眠、但不想被别人碰屏幕和键鼠”的场景（例如公司电脑不让改系统锁屏策略、或系统锁屏会把腾讯会议的音频/视频关掉）。

## 截图

设置小窗（可改解锁按键、密码，密码旁有小眼睛）：

![设置界面](docs/screenshot-settings.png)

锁屏后的毛玻璃遮罩（背后全屏文字已被完全糊掉）：

![毛玻璃遮罩](docs/screenshot-mask.png)

## 功能特性

- **启动设置界面**：解锁按键（同时按 1~3 个键，如 `C + K`、`F12`）、解锁密码（字母+数字）、记住上次设置（`%LOCALAPPDATA%\ScreenMask\config.txt`）、密码框小眼睛显示/隐藏。
- **毛玻璃遮罩**：锁屏瞬间截屏 → 30×30 块平均 + 柔化 → 放大回全屏 → 叠深色蒙层，完全不透明，屏幕上的文字完全不可读。
- **键鼠封锁**：`WH_KEYBOARD_LL` + `WH_MOUSE_LL` 低级钩子拦截全部按键与鼠标（含 Win、Alt+Tab、Alt+F4、Ctrl+Shift+Esc）；解锁流程（解锁按键、密码字符、退格、Enter、Esc）在钩子内部处理。
- **Ctrl+Alt+Del 后续操作限制**：遮罩期间往 `HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\System` 写入 4 个策略：`DisableLockWorkstation`、`NoLogoff`、`HideFastUserSwitching`、`DisableTaskMgr`；解锁/退出/异常退出自动从备份还原。
- **不影响录屏**：`SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` 让遮罩窗口（含毛玻璃背景）不进屏幕采集，OBS / 截图 / 录屏看到的仍是原桌面。
- **抗其他置顶窗口**：30ms 定时器 + `SetWinEventHook`（前台切换/窗口显示/Z 序变化/最小化结束）即时把遮罩抬回最顶层，防止火绒授权弹窗、会议录制提示等“穿过遮罩”。
- **防息屏/睡眠**：锁屏期间 `SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED)`。
- **安全兜底**：策略修改前备份到 `%LOCALAPPDATA%\ScreenMask\policies_backup.txt`，异常强杀后下次启动或 `--restore` 自动恢复；策略写入失败会自动解除遮罩退出，不会把人锁死。

## 使用方法

1. 从 [Releases](../../releases) 下载 `ScreenMask.exe`（或自行编译），双击运行。
2. 在弹出的“屏幕遮罩锁 - 设置”窗口里：
   - **解锁按键**：用鼠标点一下按键框（变黄），然后同时按住想用的键（如 C + K），或单键（如 F12）；最多 3 个键。支持字母、数字、F1–F24、空格、Shift/Ctrl/Alt。
   - **解锁密码**：字母+数字（不区分大小写，最长 32 位）；点右侧小眼睛可切换明文/圆点。
3. 点 **“现在锁屏”**：立即保存设置并进入遮罩。
4. 解锁：按解锁按键 → 输入密码 → `Enter`；密码框里按 `Esc` 取消回到遮罩；密码输错会清空提示重输。

建议第一次使用前先确认自己记得住密码；如果异常退出残留了策略，运行 `ScreenMask.exe --restore` 即可恢复。

## 命令行参数

日常使用不需要，仅测试/兜底用：

| 参数 | 作用 |
| --- | --- |
| `--restore` | 仅按备份恢复系统策略后退出 |
| `--lock-now` | 跳过设置界面，用上次保存的按键和密码直接锁屏 |
| `--no-block` | 只显示遮罩，不锁键鼠、不写策略 |
| `--no-capture-exclude` | 不排除屏幕采集（对照测试用） |
| `--test-seconds=N` | N 秒后自动解锁退出 |

## 编译

单文件 C#（C# 5 语法，.NET Framework 4.x，Windows 10/11 自带，无需装 SDK）：

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /optimize+ /codepage:65001 ^
  /out:ScreenMask.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll ScreenMask.cs
```

## 实现要点与实测数据

以下均在 Windows 10/11 x64、1920×1080 单屏环境实测（OBS 本体未直接录屏，用 GDI 截屏 BitBlt 模拟显示器采集，二者读的都是桌面合成结果）：

- 遮罩完全覆盖屏幕；背后全屏白底黑字记事本，遮罩后截图只剩平滑色块、无可读字迹。
- 平均亮度：遮罩前 232.5 → 毛玻璃遮罩 98.5；开启 WDA 排除后遮罩期间截屏仍为 232.5（与遮罩前一致，即录屏不受影响）。
- 后台程序照常运行（遮罩期间后台任务继续写文件）。
- 置顶抗抢占：模拟每 150ms 抢一次置顶的弹窗，旧版 400ms 定时器时遮罩在最上层 10/53；新版 30ms 定时器 + WinEventHook 64/64 全胜；对每 40ms 抢一次的弹窗仍 48/22 占优。6 秒锁屏期 CPU 约 0.17s。
- 策略生效时启动任务管理器只弹出“任务管理器已被管理员禁用”；正常解锁 / `--restore` 后 4 个策略值全部清空。

## 已知限制与注意事项

- **Ctrl+Alt+Del 安全桌面**：用户态程序无法拦截 CAD，按下后系统会切到安全桌面一下；该桌面上程序盖不住，按 Esc/取消回来遮罩仍在。程序通过上面 4 个策略让“锁定/注销/切换用户/任务管理器”在遮罩期间不可用。
- **UAC 安全桌面**：若火绒等弹的是 UAC 那种整屏变暗的确认框，任何用户态程序都盖不住（系统设计）；建议把 `ScreenMask.exe` 加入火绒信任区/白名单，避免弹“是否允许修改注册表”的授权框被遮罩盖住。
- **毛玻璃背景是静态快照**：锁屏瞬间的画面模糊后作为背景，锁屏期间后台画面变化不会实时刷新背景（不影响遮罩用途）。
- **配置是明文**：`%LOCALAPPDATA%\ScreenMask\config.txt` 里密码为明文，仅本机使用，请勿外发该文件。
- **硬件手段拦不住**：长按电源键强制关机 / 断电无法阻止。
- 解锁按键不支持 Esc/Enter/Tab/方向键（被密码框流程占用）；密码只支持字母和数字。
- 仅供个人自用/学习；使用前请自行测试，误用导致的数据丢失或工作损失作者不承担责任。

## License

[MIT](LICENSE) © 2026 cymloveyou
