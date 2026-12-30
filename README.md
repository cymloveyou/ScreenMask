# ScreenMask 屏幕遮罩锁

[中文](#中文说明) | [English](#english)

一个 Windows 小工具：手动双击启动后先弹出设置小窗，点“现在锁屏”即显示**毛玻璃遮罩**并锁住键鼠；后台程序和 OBS 录屏照常运行，按自己设定的按键组合 + 密码解锁。

> 适合“人还在电脑前不想让系统锁屏/休眠、但不想被别人碰屏幕和键鼠”的场景（例如公司电脑不让改系统锁屏策略、或系统锁屏会把腾讯会议的音频/视频关掉）。

A tiny Windows utility: double-click to open a small settings window, click **Lock Now** and the screen is covered by an opaque **frosted-glass mask** with keyboard and mouse blocked. Background apps and OBS recording keep working. Unlock with your own key combo + password.

## 截图 / Screenshots

设置小窗（可改解锁按键、密码，密码旁有小眼睛）：

![设置界面](docs/screenshot-settings.png)

锁屏后的毛玻璃遮罩（固定云雾图案生成，不含任何屏幕内容）：

![毛玻璃遮罩](docs/screenshot-mask.png)

输入解锁密码界面（按设置好的按键组合后弹出）：

![密码输入](docs/screenshot-password.png)

---

## 中文说明

### 功能特性

- **启动设置界面**：解锁按键（同时按 1~3 个键，如 `C + K`、`F12`）、解锁密码（字母+数字）、记住上次设置（`%LOCALAPPDATA%\ScreenMask\config.txt`）、密码框小眼睛显示/隐藏。
- **授权测试（首次推荐先点）**：锁屏前点“授权测试”，在无遮罩、键鼠可正常操作的状态下依次试装键鼠钩子（透传不拦截，测完立即卸掉）、试生成一次毛玻璃背景、写入 5 个 HKCU 策略并立即还原；火绒/防火此时弹出的授权窗可直接用鼠标点“允许/信任”，逐项显示 ✓/✗ 结果，避免“锁屏后才弹授权窗、又点不到”的死局。
- **毛玻璃遮罩**：用固定种子生成一张固定的低分辨率云雾噪声（大团云雾 + 细碎噪声）→ 模糊 → 双三次放大铺满全屏并缓存，每次锁屏图案相同；完全不透明且不含任何屏幕像素，屏幕上的文字不可能露出。
- **键鼠封锁**：`WH_KEYBOARD_LL` + `WH_MOUSE_LL` 低级钩子拦截全部按键与鼠标（含 Win、Alt+Tab、Alt+F4、Ctrl+Shift+Esc）；解锁流程（解锁按键、密码字符、退格、Enter、Esc）在钩子内部处理。
- **Ctrl+Alt+Del 后续操作限制**：遮罩期间往 `HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\System` 写入 5 个策略：`DisableLockWorkstation`（锁定）、`NoLogoff`（注销）、`HideFastUserSwitching`（切换用户）、`DisableChangePassword`（更改密码）、`DisableTaskMgr`（任务管理器）；解锁/退出/异常退出自动从备份还原。
- **不影响录屏**：`SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` 让遮罩窗口（含毛玻璃背景）不进屏幕采集，OBS / 截图 / 录屏看到的仍是原桌面。
- **抗其他置顶窗口**：30ms 定时器 + `SetWinEventHook`（前台切换/窗口显示/Z 序变化/最小化结束）即时把遮罩抬回最顶层，防止火绒授权弹窗、会议录制提示等“穿过遮罩”。
- **防息屏/睡眠**：锁屏期间 `SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED)`。
- **安全兜底**：策略修改前备份到 `%LOCALAPPDATA%\ScreenMask\policies_backup.txt`，异常强杀后下次启动或 `--restore` 自动恢复；策略写入失败会自动解除遮罩退出，不会把人锁死。

### 使用方法

1. 从 [Releases](../../releases) 下载 `ScreenMask.exe`（或自行编译），双击运行。
2. 在弹出的“ScreenMask · 屏幕遮罩锁”窗口里：
   - **解锁按键**：用鼠标点一下按键框（浅橙色高亮），然后同时按住想用的键（如 C + K），或单键（如 F12）；最多 3 个键。支持字母、数字、F1–F24、空格、Shift/Ctrl/Alt。点“恢复默认”还原为 `C + K`。
   - **解锁密码**：字母+数字（不区分大小写，最长 32 位）；点右侧小眼睛可切换明文/圆点。
3. （首次使用建议）点 **“授权测试”**：此时还没锁屏、键鼠都能用，如遇杀毒/防火墙弹窗请点“允许/信任”，下方会显示各项 ✓/✗ 结果，全部通过再继续。
4. 点 **“现在锁屏”**：立即保存设置并进入遮罩。
5. 解锁：按解锁按键 → 输入密码 → `Enter`；密码框里按 `Esc` 取消回到遮罩；密码输错会清空提示重输。

建议第一次使用前先确认自己记得住密码；如果异常退出残留了策略，运行 `ScreenMask.exe --restore` 即可恢复。

### 命令行参数

日常使用不需要，仅测试/兜底用：

| 参数 | 作用 |
| --- | --- |
| `--restore` | 仅按备份恢复系统策略后退出 |
| `--lock-now` | 跳过设置界面，用上次保存的按键和密码直接锁屏 |
| `--no-block` | 只显示遮罩，不锁键鼠、不写策略 |
| `--no-capture-exclude` | 不排除屏幕采集（对照测试用） |
| `--test-seconds=N` | N 秒后自动解锁退出 |

### 编译

单文件 C#（C# 5 语法，.NET Framework 4.x，Windows 10/11 自带，无需装 SDK）：

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /optimize+ /codepage:65001 ^
  /out:ScreenMask.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll ScreenMask.cs
```

### 实现要点与实测数据

以下均在 Windows 10/11 x64、1920×1080 单屏环境实测（OBS 本体未直接录屏，用 GDI 截屏 BitBlt 模拟显示器采集，二者读的都是桌面合成结果）：

- 遮罩完全覆盖屏幕；背后全屏白底黑字记事本，遮罩后截图只剩平滑云雾色块、无可读字迹（背景不含屏幕像素）。
- 固定毛玻璃：同一次锁屏在 1.5s 和 4.5s 各截一帧，两张 PNG 的 MD5 完全相同（8D75F1EF1E93915836FC46197B193BC8），平均亮度 89.6、标准差 16.6；开启 WDA 排除后遮罩期间截屏仍是原桌面（与遮罩前一致，即录屏不受影响）。
- 后台程序照常运行（遮罩期间后台任务继续写文件）。
- 置顶抗抢占：模拟每 150ms 抢一次置顶的弹窗，旧版 400ms 定时器时遮罩在最上层 10/53；新版 30ms 定时器 + WinEventHook 64/64 全胜；对每 40ms 抢一次的弹窗仍 48/22 占优。6 秒锁屏期 CPU 约 0.17s。
- 锁屏期间 5 个策略值实测均为 1（含 `DisableChangePassword`）；正常解锁后 5 个值全部清空、备份文件删除。策略生效时任务管理器只弹出“任务管理器已被管理员禁用”（此前实测）。
- 授权测试：点按钮后三项（键鼠钩子安装 / 毛玻璃背景生成 / 注册表策略写入并还原 5 项）全部返回 ✓；连续点击 4 次均正常返回、第 4 次后仍为三项 ✓ +“全部通过”（修复前第 2 次因共享缓存位图被释放报“毛玻璃背景：生成失败（参数无效。）”）；测试后备份文件已删除、5 个策略值已还原、未进入锁屏；接着点“现在锁屏” → 日志 `frostedBackdrop=True`（毛玻璃背景正常）→ C+K → 888888 → 解锁正常、策略还原。
- 界面：小眼睛切换显示 888888 / 恢复圆点；点按键框录制 F12 成功且不出现输入光标；恢复默认回到 C+K；锁屏待机画面、密码圆点槽、错误红字、解锁流程均经截图与脚本确认。
- 切入锁屏无闪屏：遮罩改为双缓冲自绘并先显示遮罩再关设置窗；点“现在锁屏”后连续整屏截帧 12 帧，从完整设置窗直接切到完整毛玻璃遮罩，之后各帧字节完全一致（修复前采样帧在深色底/桌面条纹之间反复变化、伴随裸桌面 100ms+）。

### 已知限制与注意事项

- **Ctrl+Alt+Del 安全桌面**：用户态程序无法拦截 CAD，按下后系统会切到安全桌面；该桌面程序盖不住，按 Esc/取消回来遮罩仍在。程序通过 5 个策略让“锁定/注销/切换用户/更改密码/任务管理器”在遮罩期间不可用（注：程序无法自动模拟真实 CAD 按键；用户实际按键反馈“注销”选项仍会显示，即这些策略对 CAD 安全界面部分选项的隐藏不完全生效；已实测的是 5 个策略值写入/还原）。
- **UAC 安全桌面**：若火绒等弹的是 UAC 那种整屏变暗的确认框，任何用户态程序都盖不住（系统设计）；建议把 `ScreenMask.exe` 加入火绒信任区/白名单，避免弹“是否允许修改注册表”的授权框被遮罩盖住。
- **毛玻璃背景是固定生成的**：由固定种子生成并缓存，每次锁屏都是同一张云雾图案，与屏幕内容无关。
- **配置是明文**：`%LOCALAPPDATA%\ScreenMask\config.txt` 里密码为明文，仅本机使用，请勿外发该文件。
- **硬件手段拦不住**：长按电源键强制关机 / 断电无法阻止。
- 解锁按键不支持 Esc/Enter/Tab/方向键（被密码框流程占用）；密码只支持字母和数字。
- 仅供个人自用/学习；使用前请自行测试，误用导致的数据丢失或工作损失作者不承担责任。

---

## English

A manual screen-mask lock for Windows. Double-click `ScreenMask.exe`, configure your unlock key combo and password in the small settings window, then click **Lock Now** to cover the screen with a frosted-glass mask that blocks keyboard and mouse input. Background programs, OBS screen capture and recordings keep working. Unlock by pressing your key combo, typing the password and hitting `Enter`.

### Features

- **Startup settings window**: set the unlock keys (hold 1–3 keys simultaneously, e.g. `C + K` or single `F12`), set the password (letters + digits, case-insensitive, up to 32 chars), show/hide password with the eye button. Settings are remembered across launches in `%LOCALAPPDATA%\ScreenMask\config.txt`.
- **Preflight authorization test (recommended on first run)**: click **授权测试 (Authorization Test)** before locking. With no mask active and keyboard/mouse fully usable, it tries installing the keyboard/mouse hooks (pass-through, uninstalled immediately), tries generating the frosted backdrop once, and writes then immediately restores the 5 HKCU policies. If antivirus/firewall (e.g. Huorong) pops an authorization dialog, you can simply click Allow/Trust with the mouse. Each item reports ✓/✗ on the dialog, avoiding the deadlock of an AV prompt appearing after the screen is already masked.
- **Frosted-glass mask**: a low-resolution cloud-noise pattern (large smooth clouds + fine random grain) is generated from a fixed seed, blurred, bicubically upscaled to fill the screen and cached — the same image on every lock, fully opaque, and containing no screen pixels at all, so nothing on screen can ever show through.
- **Input blocking**: `WH_KEYBOARD_LL` + `WH_MOUSE_LL` low-level hooks swallow all keyboard and mouse input (including Win, Alt+Tab, Alt+F4, Ctrl+Shift+Esc). Only the unlock flow (unlock keys, password chars, Backspace, Enter, Esc) is handled inside the hook.
- **Post Ctrl+Alt+Del restrictions**: while locked, writes 5 policies under `HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\System` (`DisableLockWorkstation`, `NoLogoff`, `HideFastUserSwitching`, `DisableChangePassword`, `DisableTaskMgr`). Original values are backed up and restored on unlock/exit, also after a crash via `--restore`.
- **Invisible to screen capture**: `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` excludes the mask window (including the frosted backdrop) from screen capture — OBS, screenshots and recordings still see the real desktop.
- **Topmost hardening**: a 30 ms timer plus `SetWinEventHook` (foreground change, window show, Z-order change, minimize-end) keeps the mask above other topmost windows, so popups such as antivirus prompts or meeting-recording notifications do not break through.
- **Prevents display sleep**: `SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED)` while locked.
- **Safe fallback**: policy backup at `%LOCALAPPDATA%\ScreenMask\policies_backup.txt`, auto-restored on next launch if the process was killed; if hooks or policy writes fail the mask unlocks and exits by itself.

### Usage

1. Download `ScreenMask.exe` from [Releases](../../releases) (or build it yourself) and run it.
2. In the **ScreenMask · 屏幕遮罩锁** window:
   - **Unlock keys**: click the key box (it highlights in light amber), then hold the keys you want (e.g. `C + K`), or press a single key (e.g. `F12`). Up to 3 keys; letters, digits, F1–F24, Space, Shift/Ctrl/Alt are supported. Click “恢复默认” to reset to `C + K`.
   - **Password**: letters + digits (case-insensitive, max 32 chars). Click the eye button to toggle plain/obfuscated display.
3. (Recommended on first run) Click **授权测试 (Authorization Test)**: no mask is shown and input stays usable, so you can click Allow/Trust on any antivirus/firewall prompt; ✓/✗ results are shown below.
4. Click **现在锁屏 (Lock Now)**: settings are saved and locking starts.
5. Unlock: press your key combo → type the password → `Enter`. Press `Esc` in the password prompt to return to the mask; a wrong password clears the input.

If the app was killed while locked, run `ScreenMask.exe --restore` to restore the system policies.

### Command-line options (for testing / recovery only)

| Option | Description |
| --- | --- |
| `--restore` | Restore policies from backup and exit |
| `--lock-now` | Skip the settings dialog and lock using the last saved keys/password |
| `--no-block` | Show the mask only; no input hooks, no policy changes |
| `--no-capture-exclude` | Do not exclude the mask from screen capture (for comparison tests) |
| `--test-seconds=N` | Auto-unlock and exit after N seconds |

### Build

Single C# file (C# 5 syntax, .NET Framework 4.x, ships with Windows 10/11, no SDK needed):

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /optimize+ /codepage:65001 ^
  /out:ScreenMask.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll ScreenMask.cs
```

### Verified on Windows 10/11 x64, single 1920×1080 display

- Full-screen white notepad text behind the mask cannot show through: the backdrop is a fixed cloud-noise pattern generated from a seed with no screen pixels at all (screenshot checked).
- Fixed frosted backdrop: two screenshots of the same lock (at 1.5 s and 4.5 s) were byte-identical (MD5 8D75F1EF1E93915836FC46197B193BC8), mean brightness 89.6, std-dev 16.6; with WDA exclusion enabled, screenshots taken while locked still show the real desktop, i.e. capture/recording is unaffected.
- Background processes keep running (a background task kept writing to a file while locked).
- Topmost robustness: with a popup re-asserting topmost every 150 ms, the old 400 ms-timer build kept the mask on top 10/53 samples; the current 30 ms timer + WinEventHook build won 64/64; against a 40 ms popup it still won 48/22. CPU usage while locked: ~0.17 s per 6 s.
- With policies active, launching Task Manager only shows the "disabled by administrator" dialog; after normal unlock or `--restore`, all 5 policy values are gone.
- Authorization test: all three checks (hook install, frosted backdrop generation, policy write + restore for 5 items) returned ✓; clicking it 4 times in a row returned ✓ every time with "全部通过" still shown after the 4th click (before the fix the 2nd click failed with "毛玻璃背景：生成失败（参数无效。）" because a shared cached bitmap had been disposed); afterwards the backup file was gone, the 5 policy values were restored and the app stayed unlocked; locking afterwards logged frostedBackdrop=True and C+K / 888888 unlocked normally with policies restored.
- No flash when locking: the mask is now double-buffered custom-painted and shown before the settings window closes. In a 12-frame full-screen capture after clicking Lock Now, frames jump straight from the complete settings window to the complete frosted mask, and all following frames are byte-identical (previously frames alternated between dark background and desktop stripes for ~400 ms, with the raw desktop exposed for 100 ms+).

### Known limitations

- **Ctrl+Alt+Del secure desktop**: user-mode apps cannot intercept CAD. Pressing it switches to the secure desktop where the mask cannot cover; press Esc/Cancel to return. The 5 policies disable Lock/Logoff/Switch User/Change Password/Task Manager while locked. (A real CAD keypress cannot be simulated programmatically; the user reported that the Sign out option still appears on the secure screen, i.e. the policies did not fully hide these CAD options — what was verified is that the 5 policy values are written and restored.)
- **UAC secure desktop**: UAC-style dimmed elevation prompts cannot be covered by any user-mode window. Add `ScreenMask.exe` to your antivirus whitelist to avoid a registry-permission prompt being hidden behind the mask (if policy writes fail, the app unlocks and exits instead of trapping you).
- **The frosted backdrop is fixed**: generated once from a fixed seed and cached, so every lock shows the same cloud pattern independent of screen content.
- **Plain-text config**: the password is stored in plain text in `%LOCALAPPDATA%\ScreenMask\config.txt`; local use only.
- **Physical power-off cannot be blocked** by any software.
- Unlock keys cannot be Esc/Enter/Tab/arrow keys (reserved for the password prompt); passwords are letters and digits only.
- For personal/educational use. Test before relying on it; the author is not liable for data loss or work disruption caused by misuse.

## License

[MIT](LICENSE) © 2026 cymloveyou