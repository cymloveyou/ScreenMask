using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenMask
{
    static class KeyUtil
    {
        public static bool IsCapturable(int vk)
        {
            if (vk >= 0x41 && vk <= 0x5A) return true; // A-Z
            if (vk >= 0x30 && vk <= 0x39) return true; // 0-9
            if (vk >= 0x70 && vk <= 0x87) return true; // F1-F24
            if (vk == 0x10 || vk == 0x11 || vk == 0x12) return true; // Shift / Ctrl / Alt
            if (vk == 0x20) return true; // Space
            return false;
        }

        public static string Name(int vk)
        {
            if (vk >= 0x41 && vk <= 0x5A) return ((char)('A' + (vk - 0x41))).ToString();
            if (vk >= 0x30 && vk <= 0x39) return ((char)('0' + (vk - 0x30))).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            if (vk >= 0x60 && vk <= 0x69) return "小键盘" + (vk - 0x60);
            switch (vk)
            {
                case 0x10: return "Shift";
                case 0x11: return "Ctrl";
                case 0x12: return "Alt";
                case 0x20: return "空格";
                case 0x0D: return "Enter";
                case 0x09: return "Tab";
                case 0x1B: return "Esc";
                case 0x08: return "退格";
            }
            try { return ((Keys)vk).ToString(); } catch { return "VK" + vk; }
        }

        public static string Combo(int[] keys)
        {
            string[] parts = new string[keys.Length];
            for (int i = 0; i < keys.Length; i++) parts[i] = Name(keys[i]);
            return string.Join(" + ", parts);
        }

        // 低级钩子给的是左右修饰键(0xA0-0xA5)，归一到通用值，方便和设置里保存的 0x10/0x11/0x12 对上
        public static int NormalizeHookVk(int vk)
        {
            if (vk == 0xA0 || vk == 0xA1) return 0x10;
            if (vk == 0xA2 || vk == 0xA3) return 0x11;
            if (vk == 0xA4 || vk == 0xA5) return 0x12;
            return vk;
        }
    }

    class AppConfig
    {
        public int[] Keys = new int[] { 0x43, 0x4B }; // C + K
        public string Password = "888888";

        public static string ConfigFile
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenMask");
                return Path.Combine(dir, "config.txt");
            }
        }

        public static AppConfig Load()
        {
            AppConfig c = new AppConfig();
            try
            {
                if (!File.Exists(ConfigFile)) return c;
                foreach (string line in File.ReadAllLines(ConfigFile, Encoding.UTF8))
                {
                    int idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    string k = line.Substring(0, idx).Trim();
                    string v = line.Substring(idx + 1).Trim();
                    if (k == "keys")
                    {
                        List<int> list = new List<int>();
                        foreach (string s in v.Split(','))
                        {
                            int vk;
                            if (int.TryParse(s.Trim(), out vk) && KeyUtil.IsCapturable(vk) && !list.Contains(vk)) list.Add(vk);
                        }
                        if (list.Count >= 1 && list.Count <= 3) c.Keys = list.ToArray();
                    }
                    else if (k == "pwd")
                    {
                        string p = v.ToLowerInvariant();
                        if (p.Length >= 1 && p.Length <= 32) c.Password = p;
                    }
                }
            }
            catch { }
            return c;
        }

        public void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(ConfigFile);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("keys=" + string.Join(",", Array.ConvertAll(Keys, delegate(int x) { return x.ToString(); })));
                sb.AppendLine("pwd=" + Password.ToLowerInvariant());
                File.WriteAllText(ConfigFile, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool noBlock = false;
            bool noExclude = false;
            bool restoreOnly = false;
            bool lockNow = false;
            int autoSeconds = 0;

            foreach (string a in args)
            {
                if (a == "--no-block") noBlock = true;
                else if (a == "--no-capture-exclude") noExclude = true;
                else if (a == "--restore") restoreOnly = true;
                else if (a == "--lock-now") lockNow = true;
                else if (a.StartsWith("--test-seconds="))
                {
                    int.TryParse(a.Substring("--test-seconds=".Length), out autoSeconds);
                }
            }

            if (restoreOnly)
            {
                PolicyManager.RestoreFromBackup();
                return;
            }

            AppDomain.CurrentDomain.ProcessExit += delegate { PolicyManager.RestoreFromBackup(); };
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs te)
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ScreenMask.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  ThreadException: " + te.Exception.ToString() + "\r\n", Encoding.UTF8);
                }
                catch { }
            };

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            AppConfig cfg = AppConfig.Load();
            bool skipDialog = noBlock || lockNow || autoSeconds > 0;
            MaskForm createdMask = null;
            if (!skipDialog)
            {
                // 点“现在锁屏”时：先在设置窗口还盖着屏幕的状态下创建并显示遮罩，再关掉设置窗口，
                // 避免“设置窗口关掉→遮罩出现”之间桌面裸露一帧造成闪屏
                using (SettingsForm sf = new SettingsForm(cfg, delegate(AppConfig c)
                {
                    return new MaskForm(noBlock, noExclude, autoSeconds, c);
                }))
                {
                    if (sf.ShowDialog() != DialogResult.OK) return;
                    cfg = sf.Result;
                    cfg.Save();
                    createdMask = sf.CreatedMask;
                }
            }

            MaskForm form = createdMask != null ? createdMask : new MaskForm(noBlock, noExclude, autoSeconds, cfg);
            using (form)
            {
                Application.Run(form);
            }
            PolicyManager.RestoreFromBackup();
        }
    }

    // 授权测试（预检）：在还没有锁屏、键鼠还能用的时候，把锁屏时要做的高风险动作先做一遍，
    // 让杀毒软件/防火墙把授权弹窗提前弹出来，用户点“允许/信任”后再锁屏。
    static class Preflight
    {
        public static string Run(out bool allOk)
        {
            allOk = true;
            StringBuilder sb = new StringBuilder();
            try
            {
                // 1) 低级键鼠钩子：装一个透传钩子（不拦截任何输入），验证能否安装后立即卸掉
                Native.LowLevelProc passProc = delegate(int nCode, IntPtr wParam, IntPtr lParam)
                {
                    return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                };
                IntPtr mod = Native.GetModuleHandle(null);
                IntPtr hKb = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, passProc, mod, 0);
                int eKb = Marshal.GetLastWin32Error();
                if (hKb != IntPtr.Zero) Native.UnhookWindowsHookEx(hKb);
                IntPtr hMs = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, passProc, mod, 0);
                int eMs = Marshal.GetLastWin32Error();
                if (hMs != IntPtr.Zero) Native.UnhookWindowsHookEx(hMs);
                if (hKb != IntPtr.Zero && hMs != IntPtr.Zero)
                {
                    sb.AppendLine("✓ 键鼠钩子：安装成功（已立即卸掉，测试期间不影响键鼠）");
                }
                else
                {
                    allOk = false;
                    sb.AppendLine("✗ 键鼠钩子：安装失败（键盘 err=" + eKb + "，鼠标 err=" + eMs + "），可能被安全软件拦截");
                }

                // 2) 毛玻璃背景：锁屏时随机生成云雾噪声（不截屏），这里试生成一次验证 GDI+ 绘图可用
                try
                {
                    FrostedGlass.Generate(SystemInformation.VirtualScreen);
                    sb.AppendLine("✓ 毛玻璃背景：生成成功");
                }
                catch (Exception ex)
                {
                    allOk = false;
                    sb.AppendLine("✗ 毛玻璃背景：生成失败（" + ex.Message + "）");
                }

                // 3) 注册表策略：写入 5 个策略后立即按备份还原（火绒最常见弹授权的就是这一步）
                string err;
                bool applied = PolicyManager.Apply(out err);
                bool restored = PolicyManager.RestoreFromBackup();
                if (applied && restored)
                {
                    sb.AppendLine("✓ 注册表策略：写入并已还原（5 项）");
                }
                else if (applied && !restored)
                {
                    allOk = false;
                    sb.AppendLine("✗ 注册表策略：写入成功但还原失败，请手动运行 ScreenMask.exe --restore");
                }
                else
                {
                    allOk = false;
                    sb.AppendLine("✗ 注册表策略：写入失败（可能被安全软件拦截，请点“允许”后重试）");
                }
            }
            catch (Exception ex)
            {
                allOk = false;
                sb.AppendLine("✗ 测试过程异常：" + ex.Message);
            }

            try
            {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ScreenMask.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  Preflight allOk=" + allOk + "\r\n"
                    + sb.ToString(), Encoding.UTF8);
            }
            catch { }
            return sb.ToString().TrimEnd();
        }
    }

    static class UiDraw
    {
        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // 圆角输入框容器（内部放无边框 TextBox）
    class RoundBox : Panel
    {
        public int Radius = 10;
        public Color FillColor = Color.White;
        public Color BorderColor = Color.FromArgb(223, 228, 237);

        public RoundBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        public void SetColors(Color fill, Color border)
        {
            FillColor = fill;
            BorderColor = border;
            Invalidate();
            Update();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath p = UiDraw.Rounded(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(FillColor)) g.FillPath(b, p);
                using (Pen pen = new Pen(BorderColor, 1.2f)) g.DrawPath(pen, p);
            }
        }
    }

    // 圆角扁平按钮（带悬停/按下配色）
    class RoundButton : Button
    {
        public int Radius = 10;
        public Color NormalColor = Color.White;
        public Color HoverColor = Color.White;
        public Color PressColor = Color.White;
        public Color TextColor = Color.Black;
        private bool _hover;
        private bool _down;

        public RoundButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei", 10f);
            MouseEnter += delegate { _hover = true; Invalidate(); };
            MouseLeave += delegate { _hover = false; _down = false; Invalidate(); };
            MouseDown += delegate { _down = true; Invalidate(); };
            MouseUp += delegate { _down = false; Invalidate(); };
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            Color c = !Enabled ? Color.FromArgb(203, 211, 224) : (_down ? PressColor : (_hover ? HoverColor : NormalColor));
            using (GraphicsPath p = UiDraw.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Radius))
            using (SolidBrush b = new SolidBrush(c))
            {
                g.FillPath(b, p);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height),
                Enabled ? TextColor : Color.FromArgb(248, 249, 252),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    class SettingsForm : Form
    {
        private const int CardX = 20, CardY = 76, CardW = 420, CardH = 424;
        private static readonly Color BoxFill = Color.FromArgb(245, 247, 251);
        private static readonly Color BoxBorder = Color.FromArgb(223, 229, 239);
        private static readonly Color Accent = Color.FromArgb(46, 107, 230);

        private RoundBox _keyBox;
        private RoundBox _pwdBox;
        private RoundBox _statusBox;
        private TextBox _txtKeys;
        private TextBox _txtPwd;
        private RoundButton _btnStart;
        private RoundButton _btnDefault;
        private RoundButton _btnPreflight;
        private Button _btnEye;
        private Label _lblPreflight;
        private bool _preflightBusy;
        private readonly HashSet<int> _held = new HashSet<int>();
        private int[] _keys;
        private bool _capturing;
        private readonly Func<AppConfig, MaskForm> _maskFactory;

        public AppConfig Result;
        public MaskForm CreatedMask;

        public SettingsForm(AppConfig cfg, Func<AppConfig, MaskForm> maskFactory)
        {
            _maskFactory = maskFactory;
            _keys = (int[])cfg.Keys.Clone();

            Text = "ScreenMask · 屏幕遮罩锁";
            ClientSize = new Size(460, 520);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei", 9.5f);
            BackColor = Color.FromArgb(243, 245, 249);
            KeyPreview = true;
            DoubleBuffered = true;

            // 解锁按键
            Label l1 = new Label();
            l1.Text = "解锁按键";
            l1.Font = new Font("Microsoft YaHei", 10.5f, FontStyle.Bold);
            l1.ForeColor = Color.FromArgb(31, 41, 55);
            l1.BackColor = Color.White;
            l1.SetBounds(44, 96, 120, 22);
            Controls.Add(l1);

            Label l1h = new Label();
            l1h.Text = "点击后按下想用的按键（最多 3 个）";
            l1h.Font = new Font("Microsoft YaHei", 8.5f);
            l1h.ForeColor = Color.FromArgb(148, 158, 174);
            l1h.BackColor = Color.White;
            l1h.TextAlign = ContentAlignment.MiddleRight;
            l1h.SetBounds(170, 96, 246, 22);
            Controls.Add(l1h);

            _keyBox = new RoundBox();
            _keyBox.Radius = 10;
            _keyBox.FillColor = BoxFill;
            _keyBox.BorderColor = BoxBorder;
            _keyBox.SetBounds(44, 120, 372, 48);
            Controls.Add(_keyBox);

            _txtKeys = new TextBox();
            _txtKeys.BorderStyle = BorderStyle.None;
            _txtKeys.ReadOnly = true;
            _txtKeys.TabStop = false;
            _txtKeys.BackColor = BoxFill;
            _txtKeys.ForeColor = Color.FromArgb(17, 24, 39);
            _txtKeys.TextAlign = HorizontalAlignment.Center;
            _txtKeys.Font = new Font("Microsoft YaHei", 13.5f, FontStyle.Bold);
            _txtKeys.Cursor = Cursors.Hand;
            _txtKeys.SetBounds(14, 10, 344, 28);
            _keyBox.Controls.Add(_txtKeys);

            // 解锁密码
            Label l2 = new Label();
            l2.Text = "解锁密码";
            l2.Font = new Font("Microsoft YaHei", 10.5f, FontStyle.Bold);
            l2.ForeColor = Color.FromArgb(31, 41, 55);
            l2.BackColor = Color.White;
            l2.SetBounds(44, 186, 120, 22);
            Controls.Add(l2);

            Label l2h = new Label();
            l2h.Text = "数字 / 字母，最长 32 位";
            l2h.Font = new Font("Microsoft YaHei", 8.5f);
            l2h.ForeColor = Color.FromArgb(148, 158, 174);
            l2h.BackColor = Color.White;
            l2h.TextAlign = ContentAlignment.MiddleRight;
            l2h.SetBounds(230, 186, 186, 22);
            Controls.Add(l2h);

            _pwdBox = new RoundBox();
            _pwdBox.Radius = 10;
            _pwdBox.FillColor = BoxFill;
            _pwdBox.BorderColor = BoxBorder;
            _pwdBox.SetBounds(44, 210, 372, 48);
            Controls.Add(_pwdBox);

            _txtPwd = new TextBox();
            _txtPwd.BorderStyle = BorderStyle.None;
            _txtPwd.PasswordChar = '●';
            _txtPwd.MaxLength = 32;
            _txtPwd.BackColor = BoxFill;
            _txtPwd.ForeColor = Color.FromArgb(17, 24, 39);
            _txtPwd.Font = new Font("Microsoft YaHei", 13f);
            _txtPwd.SetBounds(14, 10, 306, 28);
            _txtPwd.Text = cfg.Password;
            _txtPwd.Enter += delegate { _pwdBox.SetColors(BoxFill, Accent); };
            _txtPwd.Leave += delegate { _pwdBox.SetColors(BoxFill, BoxBorder); };
            _txtPwd.KeyPress += delegate(object s, KeyPressEventArgs ke)
            {
                if (!char.IsControl(ke.KeyChar) && !char.IsLetterOrDigit(ke.KeyChar)) ke.Handled = true;
            };
            _pwdBox.Controls.Add(_txtPwd);

            _btnEye = new Button();
            _btnEye.Text = "👁";
            _btnEye.Font = new Font("Segoe UI Emoji", 11.5f);
            _btnEye.FlatStyle = FlatStyle.Flat;
            _btnEye.FlatAppearance.BorderSize = 0;
            _btnEye.FlatAppearance.MouseOverBackColor = Color.FromArgb(232, 238, 248);
            _btnEye.FlatAppearance.MouseDownBackColor = Color.FromArgb(224, 232, 245);
            _btnEye.BackColor = BoxFill;
            _btnEye.ForeColor = Color.FromArgb(107, 114, 128);
            _btnEye.TabStop = false;
            _btnEye.Cursor = Cursors.Hand;
            _btnEye.SetBounds(324, 4, 44, 40);
            _btnEye.Click += delegate
            {
                if (_txtPwd.PasswordChar == '\0')
                {
                    _txtPwd.PasswordChar = '●';
                    _btnEye.Text = "👁";
                }
                else
                {
                    _txtPwd.PasswordChar = '\0';
                    _btnEye.Text = "🙈";
                }
            };
            _pwdBox.Controls.Add(_btnEye);

            // 次级按钮
            _btnDefault = new RoundButton();
            _btnDefault.Text = "恢复默认";
            _btnDefault.Font = new Font("Microsoft YaHei", 9.5f);
            _btnDefault.Radius = 10;
            _btnDefault.NormalColor = Color.FromArgb(238, 242, 249);
            _btnDefault.HoverColor = Color.FromArgb(227, 234, 245);
            _btnDefault.PressColor = Color.FromArgb(215, 224, 239);
            _btnDefault.TextColor = Color.FromArgb(55, 65, 81);
            _btnDefault.SetBounds(44, 274, 180, 40);
            _btnDefault.Click += delegate
            {
                _capturing = false;
                _held.Clear();
                _keys = new int[] { 0x43, 0x4B };
                EndCapture();
                UpdateKeyText();
            };
            Controls.Add(_btnDefault);

            _btnPreflight = new RoundButton();
            _btnPreflight.Text = "授权测试";
            _btnPreflight.Font = new Font("Microsoft YaHei", 9.5f);
            _btnPreflight.Radius = 10;
            _btnPreflight.NormalColor = Color.FromArgb(232, 240, 254);
            _btnPreflight.HoverColor = Color.FromArgb(220, 232, 253);
            _btnPreflight.PressColor = Color.FromArgb(205, 220, 251);
            _btnPreflight.TextColor = Color.FromArgb(37, 99, 235);
            _btnPreflight.SetBounds(236, 274, 180, 40);
            _btnPreflight.Click += delegate { RunPreflight(); };
            Controls.Add(_btnPreflight);

            // 状态框
            _statusBox = new RoundBox();
            _statusBox.Radius = 10;
            _statusBox.FillColor = Color.FromArgb(248, 250, 252);
            _statusBox.BorderColor = Color.FromArgb(230, 235, 243);
            _statusBox.SetBounds(44, 326, 372, 84);
            Controls.Add(_statusBox);

            _lblPreflight = new Label();
            _lblPreflight.AutoSize = false;
            _lblPreflight.BackColor = Color.FromArgb(248, 250, 252);
            _lblPreflight.Font = new Font("Microsoft YaHei", 8.5f);
            _lblPreflight.ForeColor = Color.FromArgb(130, 140, 156);
            _lblPreflight.TextAlign = ContentAlignment.TopLeft;
            _lblPreflight.SetBounds(12, 8, 348, 68);
            _lblPreflight.Text = "尚未测试";
            _statusBox.Controls.Add(_lblPreflight);

            // 主按钮
            _btnStart = new RoundButton();
            _btnStart.Text = "现在锁屏";
            _btnStart.Font = new Font("Microsoft YaHei", 14f, FontStyle.Bold);
            _btnStart.Radius = 12;
            _btnStart.NormalColor = Color.FromArgb(46, 107, 230);
            _btnStart.HoverColor = Color.FromArgb(66, 124, 240);
            _btnStart.PressColor = Color.FromArgb(37, 90, 200);
            _btnStart.TextColor = Color.White;
            _btnStart.SetBounds(44, 424, 372, 52);
            _btnStart.Click += delegate { OnStartClick(); };
            Controls.Add(_btnStart);

            AcceptButton = _btnStart;

            _txtKeys.Enter += delegate { BeginCapture(); };
            _txtKeys.MouseDown += delegate { BeginCapture(); HideKeyCaret(); };
            _txtKeys.Leave += delegate { EndCapture(); };
            _txtKeys.KeyDown += OnCaptureKeyDown;
            _txtKeys.KeyUp += OnCaptureKeyUp;

            UpdateKeyText();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            // 顶部深色标题栏
            using (LinearGradientBrush hb = new LinearGradientBrush(new Rectangle(0, 0, Width, 112),
                Color.FromArgb(25, 33, 51), Color.FromArgb(41, 57, 88), LinearGradientMode.Vertical))
            {
                g.FillRectangle(hb, 0, 0, Width, 112);
            }
            using (Font tf = new Font("Microsoft YaHei", 19f, FontStyle.Bold))
            using (SolidBrush tb = new SolidBrush(Color.White))
            {
                g.DrawString("ScreenMask", tf, tb, 27, 14);
            }
            using (Font sf2 = new Font("Microsoft YaHei", 9.5f))
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(178, 192, 214)))
            {
                g.DrawString("屏幕遮罩锁", sf2, sb, 29, 52);
            }

            // 白色卡片 + 轻阴影
            using (GraphicsPath sp = UiDraw.Rounded(new RectangleF(CardX, CardY + 4, CardW, CardH), 18))
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(20, 31, 45, 78)))
            {
                g.FillPath(sh, sp);
            }
            using (GraphicsPath cp = UiDraw.Rounded(new RectangleF(CardX, CardY, CardW, CardH), 18))
            {
                using (SolidBrush cb = new SolidBrush(Color.White)) g.FillPath(cb, cp);
                using (Pen pen = new Pen(Color.FromArgb(226, 232, 242), 1f)) g.DrawPath(pen, cp);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_capturing)
            {
                int vk = (int)(keyData & Keys.KeyCode);
                AddHeld(vk);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void BeginCapture()
        {
            _capturing = true;
            _held.Clear();
            _txtKeys.BackColor = Color.FromArgb(255, 247, 227);
            _txtKeys.ForeColor = Color.FromArgb(180, 83, 9);
            _keyBox.SetColors(Color.FromArgb(255, 247, 227), Color.FromArgb(240, 160, 32));
            _txtKeys.Text = "请按下想用的按键…";
            HideKeyCaret();
        }

        private void HideKeyCaret()
        {
            try { if (_txtKeys.IsHandleCreated) Native.HideCaret(_txtKeys.Handle); } catch { }
        }

        private void EndCapture()
        {
            if (!_capturing) return;
            _capturing = false;
            _held.Clear();
            _txtKeys.BackColor = BoxFill;
            _txtKeys.ForeColor = Color.FromArgb(17, 24, 39);
            _keyBox.SetColors(BoxFill, BoxBorder);
            UpdateKeyText();
        }

        private void OnCaptureKeyDown(object sender, KeyEventArgs e)
        {
            if (!_capturing) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            HideKeyCaret();
            AddHeld((int)e.KeyCode);
        }

        private void OnCaptureKeyUp(object sender, KeyEventArgs e)
        {
            if (!_capturing) return;
            _held.Remove((int)e.KeyCode);
            e.Handled = true;
        }

        private void AddHeld(int vk)
        {
            if (!_capturing) return;
            if (!KeyUtil.IsCapturable(vk)) return;
            if (_held.Count >= 3) return;
            if (_held.Add(vk))
            {
                List<int> list = new List<int>(_held);
                list.Sort();
                _keys = list.ToArray();
                UpdateKeyText();
                HideKeyCaret();
            }
        }

        private void UpdateKeyText()
        {
            if (_capturing && _held.Count == 0)
            {
                _txtKeys.Text = "请按下想用的按键…";
            }
            else
            {
                _txtKeys.Text = KeyUtil.Combo(_keys);
            }
        }

        private void OnStartClick()
        {
            EndCapture();
            string pwd = _txtPwd.Text.Trim().ToLowerInvariant();
            if (_keys == null || _keys.Length == 0)
            {
                MessageBox.Show(this, "请先设置解锁按键（点一下按键框再按想用的键）", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (pwd.Length == 0)
            {
                MessageBox.Show(this, "请设置解锁密码（数字或字母）", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _txtPwd.Focus();
                return;
            }
            AppConfig result = new AppConfig();
            result.Keys = (int[])_keys.Clone();
            result.Password = pwd;
            Result = result;
            if (_maskFactory != null)
            {
                // 先显示遮罩再关设置窗口，避免中间露出桌面一帧
                try
                {
                    MaskForm m = _maskFactory(result);
                    m.Show();
                    m.Refresh();
                    CreatedMask = m;
                }
                catch
                {
                    CreatedMask = null;
                }
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        private void RunPreflight()
        {
            if (_preflightBusy) return;
            _preflightBusy = true;
            _btnPreflight.Enabled = false;
            _btnStart.Enabled = false;
            _lblPreflight.ForeColor = Color.FromArgb(37, 99, 235);
            _lblPreflight.Text = "正在测试…若有杀毒/防火墙弹窗，请点“允许 / 信任”。";
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = false;
                string report;
                try { report = Preflight.Run(out ok); }
                catch (Exception ex) { report = "✗ 测试异常：" + ex.Message; ok = false; }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        _preflightBusy = false;
                        _btnPreflight.Enabled = true;
                        _btnStart.Enabled = true;
                        _lblPreflight.ForeColor = ok ? Color.FromArgb(22, 130, 75) : Color.FromArgb(200, 60, 20);
                        _lblPreflight.Text = report + (ok ? "\n全部通过" : "\n有项目失败，请允许授权后重试");
                    }));
                }
                catch { }
            });
        }
    }

    static class PolicyManager
    {
        private const string PolicyKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Policies\System";

        // 注意顺序：DisableTaskMgr 在这台机器上写入耗时可达数秒，放到最后，其余几个瞬时生效
        // 对应 Ctrl+Alt+Del 安全界面上的选项：锁定 / 注销 / 切换用户 / 更改密码 / 任务管理器
        private static readonly string[] Names = new string[] {
            "DisableLockWorkstation",
            "NoLogoff",
            "HideFastUserSwitching",
            "DisableChangePassword",
            "DisableTaskMgr"
        };

        public static string BackupFile
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenMask");
                return Path.Combine(dir, "policies_backup.txt");
            }
        }

        public static bool Apply(out string error)
        {
            error = null;
            try
            {
                // 清理上次异常退出留下的备份（先恢复原值，再重新备份）
                if (File.Exists(BackupFile))
                {
                    RestoreFromBackupInternal();
                }

                List<string> lines = new List<string>();
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PolicyKeyPath, false))
                {
                    foreach (string name in Names)
                    {
                        if (key == null)
                        {
                            lines.Add(name + "|A|");
                            continue;
                        }
                        object val = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        if (val == null)
                        {
                            lines.Add(name + "|A|");
                        }
                        else
                        {
                            RegistryValueKind kind = key.GetValueKind(name);
                            if (kind == RegistryValueKind.DWord)
                                lines.Add(name + "|D|" + ((int)val).ToString());
                            else if (kind == RegistryValueKind.QWord)
                                lines.Add(name + "|Q|" + ((long)val).ToString());
                            else if (kind == RegistryValueKind.String || kind == RegistryValueKind.ExpandString)
                                lines.Add(name + "|S|" + Convert.ToBase64String(Encoding.UTF8.GetBytes(Convert.ToString(val))));
                            else
                                lines.Add(name + "|A|");
                        }
                    }
                }

                string dir = Path.GetDirectoryName(BackupFile);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllLines(BackupFile, lines.ToArray(), Encoding.UTF8);

                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(PolicyKeyPath))
                {
                    foreach (string name in Names)
                    {
                        key.SetValue(name, 1, RegistryValueKind.DWord);
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.ToString();
                return false;
            }
        }

        public static bool RestoreFromBackup()
        {
            try { return RestoreFromBackupInternal(); }
            catch { return false; }
        }

        private static bool RestoreFromBackupInternal()
        {
            if (!File.Exists(BackupFile)) return false;
            string[] lines = File.ReadAllLines(BackupFile, Encoding.UTF8);
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PolicyKeyPath, true))
            {
                if (key != null)
                {
                    foreach (string line in lines)
                    {
                        string[] p = line.Split(new char[] { '|' }, 3);
                        if (p.Length < 3) continue;
                        string name = p[0];
                        string code = p[1];
                        string data = p[2];
                        if (code == "A")
                        {
                            key.DeleteValue(name, false);
                        }
                        else if (code == "D")
                        {
                            int v;
                            if (int.TryParse(data, out v)) key.SetValue(name, v, RegistryValueKind.DWord);
                        }
                        else if (code == "Q")
                        {
                            long v;
                            if (long.TryParse(data, out v)) key.SetValue(name, v, RegistryValueKind.QWord);
                        }
                        else if (code == "S")
                        {
                            key.SetValue(name, Encoding.UTF8.GetString(Convert.FromBase64String(data)), RegistryValueKind.String);
                        }
                    }
                }
            }
            File.Delete(BackupFile);
            return true;
        }
    }

    static class Native
    {
        public const int WH_KEYBOARD_LL = 13;
        public const int WH_MOUSE_LL = 14;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SYSKEYDOWN = 0x0104;
        public const int WM_SYSKEYUP = 0x0105;

        public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        public const uint ES_CONTINUOUS = 0x80000000;
        public const uint ES_SYSTEM_REQUIRED = 0x00000001;
        public const uint ES_DISPLAY_REQUIRED = 0x00000002;

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        public delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern bool HideCaret(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint SetThreadExecutionState(uint esFlags);

        public delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwEventTime);

        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        public static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
        public const uint EVENT_OBJECT_SHOW = 0x8002;
        public const uint EVENT_OBJECT_REORDER = 0x8004;
        public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    }

    // 毛玻璃背景：完全不截屏，用固定种子生成一张固定的低分辨率云雾噪声（同一张图每次锁屏都一样），
    // 模糊后双三次放大铺满全屏并缓存；因为根本没有屏幕像素，凑近也看不到任何字迹
    static class FrostedGlass
    {
        private static readonly object Sync = new object();
        private static Bitmap _cached; // 进程内复用，调用方不要 Dispose

        public static Bitmap Generate(Rectangle vs)
        {
            lock (Sync)
            {
                if (_cached != null && _cached.Width == vs.Width && _cached.Height == vs.Height)
                {
                    return _cached;
                }
                Bitmap bmp = Build(vs);
                _cached = bmp;
                return bmp;
            }
        }

        private static Bitmap Build(Rectangle vs)
        {
            int rw = Math.Max(1, vs.Width), rh = Math.Max(1, vs.Height);

            // 1) 低分辨率格子（约 64 像素一格）= 大团云雾（粗网格双线性插值）+ 细碎噪声
            int sw = Math.Max(8, rw / 64);
            int sh = Math.Max(8, rh / 64);
            Random rnd = new Random(20261230); // 固定种子：图案固定不变

            int cw = Math.Max(2, sw / 4 + 1);
            int ch = Math.Max(2, sh / 4 + 1);
            double[] coarse = new double[cw * ch];
            for (int i = 0; i < coarse.Length; i++) coarse[i] = rnd.NextDouble() * 2.0 - 1.0;

            int[] small = new int[sw * sh];
            for (int y = 0; y < sh; y++)
            {
                double fy = (double)y / (sh - 1) * (ch - 1);
                int cy0 = (int)Math.Floor(fy);
                if (cy0 > ch - 2) cy0 = ch - 2;
                double ty = fy - cy0;
                for (int x = 0; x < sw; x++)
                {
                    double fx = (double)x / (sw - 1) * (cw - 1);
                    int cx0 = (int)Math.Floor(fx);
                    if (cx0 > cw - 2) cx0 = cw - 2;
                    double tx = fx - cx0;
                    double v00 = coarse[cy0 * cw + cx0], v10 = coarse[cy0 * cw + cx0 + 1];
                    double v01 = coarse[(cy0 + 1) * cw + cx0], v11 = coarse[(cy0 + 1) * cw + cx0 + 1];
                    double big = (v00 * (1 - tx) + v10 * tx) * (1 - ty) + (v01 * (1 - tx) + v11 * tx) * ty;
                    double fine = rnd.NextDouble() * 2.0 - 1.0;
                    double t = big * 0.75 + fine * 0.35;
                    if (t < -1.0) t = -1.0; else if (t > 1.0) t = 1.0;

                    // 深灰蓝云雾：亮度约 50~145，平均约 93
                    int r = Clamp255((int)Math.Round(88 + 38 * t));
                    int g = Clamp255((int)Math.Round(92 + 40 * t));
                    int b = Clamp255((int)Math.Round(100 + 44 * t));
                    small[y * sw + x] = unchecked((int)(0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | (uint)b));
                }
            }

            // 2) 两遍 3x3 均值（反正放大后本来就很糊）
            small = Blur3(small, sw, sh, 2);

            // 3) 双三次放大铺满全屏
            using (Bitmap sb = new Bitmap(sw, sh, PixelFormat.Format32bppArgb))
            {
                BitmapData sbd = sb.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(small, 0, sbd.Scan0, small.Length);
                sb.UnlockBits(sbd);

                Bitmap big = new Bitmap(rw, rh, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(big))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.DrawImage(sb, new Rectangle(0, 0, rw, rh), 0, 0, sw, sh, GraphicsUnit.Pixel);
                }
                return big;
            }
        }

        private static int Clamp255(int v)
        {
            return v < 0 ? 0 : (v > 255 ? 255 : v);
        }

        private static int[] Blur3(int[] p, int w, int h, int passes)
        {
            int[] a = p;
            int[] b = new int[p.Length];
            for (int k = 0; k < passes; k++)
            {
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int r = 0, g = 0, bl = 0, c = 0;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int yy = y + dy;
                            if (yy < 0 || yy >= h) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int xx = x + dx;
                                if (xx < 0 || xx >= w) continue;
                                int v = a[yy * w + xx];
                                r += (v >> 16) & 0xFF;
                                g += (v >> 8) & 0xFF;
                                bl += v & 0xFF;
                                c++;
                            }
                        }
                        b[y * w + x] = unchecked((int)(0xFF000000u | ((uint)(r / c) << 16) | ((uint)(g / c) << 8) | (uint)(bl / c)));
                    }
                }
                int[] t = a;
                a = b;
                b = t;
            }
            return a;
        }
    }

    class MaskForm : Form
    {
        private const int VK_RETURN = 0x0D;
        private const int VK_ESC = 0x1B;
        private const int VK_BACK = 0x08;

        private readonly bool _noBlock;
        private readonly bool _noExclude;
        private readonly int _autoSeconds;
        private readonly int[] _unlockKeys;
        private readonly string _password;
        private readonly string _comboText;
        private readonly string[] _keyNames;

        private readonly Font _titleFont = new Font("Microsoft YaHei", 46f, FontStyle.Bold);
        private readonly Font _subFont = new Font("Microsoft YaHei", 17f, FontStyle.Regular);
        private readonly Font _keyFont = new Font("Microsoft YaHei", 15f, FontStyle.Bold);
        private readonly Font _promptFont = new Font("Microsoft YaHei", 17f, FontStyle.Bold);
        private readonly Font _pwdHintFont = new Font("Microsoft YaHei", 16f, FontStyle.Regular);
        private readonly Font _msgFont = new Font("Microsoft YaHei", 12.5f, FontStyle.Regular);
        private readonly Font _hintKeyFont = new Font("Microsoft YaHei", 10.5f, FontStyle.Bold);
        private readonly Font _hintFont = new Font("Microsoft YaHei", 11f, FontStyle.Regular);

        private readonly HashSet<int> _down = new HashSet<int>();
        private bool _pwdMode;
        private bool _unlocked;
        private bool _pwdError;
        private string _input = "";

        private IntPtr _kbHook = IntPtr.Zero;
        private IntPtr _mouseHook = IntPtr.Zero;
        private Native.LowLevelProc _kbProc;
        private Native.LowLevelProc _mouseProc;
        private System.Windows.Forms.Timer _timer;
        private System.Windows.Forms.Timer _autoTimer;

        private Native.WinEventDelegate _winEventProc;
        private IntPtr _hookForeground = IntPtr.Zero;
        private IntPtr _hookShow = IntPtr.Zero;
        private IntPtr _hookMinEnd = IntPtr.Zero;
        private IntPtr _hookReorder = IntPtr.Zero;
        private int _lastRaiseTick;
        private bool _lastCaretOn;

        private ManualResetEvent _policyDone;
        private bool _policyOk;

        private bool _cleaned;
        private string _logFile;
        private bool _logInTemp;

        public MaskForm(bool noBlock, bool noExclude, int autoSeconds, AppConfig cfg)
        {
            _noBlock = noBlock;
            _noExclude = noExclude;
            _autoSeconds = autoSeconds;
            _unlockKeys = (int[])cfg.Keys.Clone();
            _password = cfg.Password.ToLowerInvariant();
            _comboText = KeyUtil.Combo(_unlockKeys);
            _keyNames = new string[_unlockKeys.Length];
            for (int i = 0; i < _unlockKeys.Length; i++) _keyNames[i] = KeyUtil.Name(_unlockKeys[i]);

            Text = "ScreenMask";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Bounds = SystemInformation.VirtualScreen;
            BackColor = Color.Black;
            Opacity = 1.0;
            KeyPreview = false;

            // 双缓冲 + 自绘：避免子控件/背景图重绘时闪现底色或桌面（导致锁屏瞬间屏幕闪）
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            UpdateStyles();

            // 毛玻璃：在窗口显示之前随机生成一张云雾噪声背景（不截屏）；失败则退回纯黑不透明
            try
            {
                _backdrop = FrostedGlass.Generate(Bounds);
                BackColor = Color.FromArgb(12, 14, 20);
            }
            catch (Exception ex)
            {
                _backdrop = null;
                Log("FrostedGlass generate failed: " + ex.ToString());
            }
        }

        private Bitmap _backdrop;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                return cp;
            }
        }

        private void Log(string msg)
        {
            try
            {
                if (_logFile == null)
                {
                    _logFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ScreenMask.log");
                }
                try
                {
                    File.AppendAllText(_logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + "\r\n", Encoding.UTF8);
                }
                catch
                {
                    if (!_logInTemp)
                    {
                        _logInTemp = true;
                        _logFile = Path.Combine(Path.GetTempPath(), "ScreenMask.log");
                        File.AppendAllText(_logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + "\r\n", Encoding.UTF8);
                    }
                }
            }
            catch { }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 不擦除背景：整屏内容统一在 OnPaint 里一次性画完（双缓冲），避免闪现底色/桌面
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (_backdrop != null)
            {
                g.DrawImageUnscaled(_backdrop, 0, 0);
            }
            else
            {
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(12, 14, 20))) g.FillRectangle(bg, ClientRectangle);
            }
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(20, 6, 9, 16))) g.FillRectangle(dim, ClientRectangle);

            Rectangle vs = Bounds;
            Rectangle pb = Screen.PrimaryScreen.Bounds;
            int cx = pb.X + pb.Width / 2 - vs.X;
            int cy = pb.Y + pb.Height / 2 - vs.Y;

            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                if (!_pwdMode) PaintIdle(g, cx, cy, sf);
                else PaintPrompt(g, cx, cy, sf);
            }
        }

        private void PaintIdle(Graphics g, int cx, int cy, StringFormat sf)
        {
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(24, 255, 255, 255)))
            using (Pen haloPen = new Pen(Color.FromArgb(46, 255, 255, 255), 1.2f))
            {
                g.FillEllipse(halo, cx - 46, cy - 304, 92, 92);
                g.DrawEllipse(haloPen, cx - 46, cy - 304, 92, 92);
            }
            DrawLockGlyph(g, cx, cy - 252, 1.1f, 245);

            using (SolidBrush sh = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            {
                g.DrawString("屏幕已锁定", _titleFont, sh, new RectangleF(0, cy - 193 + 4, Width, 100), sf);
            }
            using (SolidBrush tb = new SolidBrush(Color.White))
            {
                g.DrawString("屏幕已锁定", _titleFont, tb, new RectangleF(0, cy - 193, Width, 100), sf);
            }

            // 键帽 + “输入密码解锁”
            string tail = "输入密码解锁";
            float tailW = g.MeasureString(tail, _subFont).Width;
            float chipH = 40f;
            float plusW = 26f;
            float[] chipW = new float[_keyNames.Length];
            float total = tailW + 18f;
            for (int i = 0; i < _keyNames.Length; i++)
            {
                chipW[i] = Math.Max(40f, g.MeasureString(_keyNames[i], _keyFont).Width + 22f);
                total += chipW[i];
                if (i > 0) total += plusW;
            }
            float x = cx - total / 2f;
            float lineY = cy - 68f;
            for (int i = 0; i < _keyNames.Length; i++)
            {
                RectangleF cr = new RectangleF(x, lineY - chipH / 2f, chipW[i], chipH);
                using (GraphicsPath p = UiDraw.Rounded(cr, 9f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(238, 255, 255, 255)))
                {
                    g.FillPath(b, p);
                }
                using (SolidBrush kb = new SolidBrush(Color.FromArgb(24, 32, 46)))
                {
                    g.DrawString(_keyNames[i], _keyFont, kb, cr, sf);
                }
                x += chipW[i];
                if (i < _keyNames.Length - 1)
                {
                    using (SolidBrush pb2 = new SolidBrush(Color.FromArgb(190, 220, 227, 240)))
                    {
                        g.DrawString("+", _subFont, pb2, new RectangleF(x, lineY - chipH / 2f, plusW, chipH), sf);
                    }
                    x += plusW;
                }
            }
            using (StringFormat lf = new StringFormat())
            using (SolidBrush tb2 = new SolidBrush(Color.FromArgb(232, 236, 244)))
            {
                lf.Alignment = StringAlignment.Near;
                lf.LineAlignment = StringAlignment.Center;
                g.DrawString(tail, _subFont, tb2, new RectangleF(x + 18f, lineY - chipH / 2f, tailW + 10f, chipH), lf);
            }
        }

        private void PaintPrompt(Graphics g, int cx, int cy, StringFormat sf)
        {
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(96, 5, 8, 14))) g.FillRectangle(dim, ClientRectangle);

            int cardW = 600, cardH = 236;
            RectangleF card = new RectangleF(cx - cardW / 2f, cy - cardH / 2f, cardW, cardH);
            using (GraphicsPath shp = UiDraw.Rounded(new RectangleF(card.X, card.Y + 12, card.Width, card.Height), 22f))
            using (SolidBrush shb = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
            {
                g.FillPath(shb, shp);
            }
            using (GraphicsPath cp = UiDraw.Rounded(card, 22f))
            {
                using (SolidBrush cb = new SolidBrush(Color.FromArgb(235, 22, 27, 37))) g.FillPath(cb, cp);
                using (Pen cpen = new Pen(Color.FromArgb(56, 255, 255, 255), 1.2f)) g.DrawPath(cpen, cp);
            }

            // 标题（小锁图标 + 文字）
            float titleW = g.MeasureString("输入解锁密码", _promptFont).Width;
            float iconCol = 34f;
            float groupW = iconCol + titleW;
            float gx = cx - groupW / 2f;
            float titleTop = card.Y + 30f;
            DrawLockGlyph(g, gx + iconCol / 2f, titleTop + 22f, 0.52f, 235);
            using (StringFormat lf = new StringFormat())
            using (SolidBrush wb = new SolidBrush(Color.White))
            {
                lf.Alignment = StringAlignment.Near;
                lf.LineAlignment = StringAlignment.Center;
                g.DrawString("输入解锁密码", _promptFont, wb, new RectangleF(gx + iconCol, titleTop, titleW + 10f, 44f), lf);
            }

            // 密码槽
            RectangleF pill = new RectangleF(cx - 210, card.Y + 86f, 420, 64);
            using (GraphicsPath pp = UiDraw.Rounded(pill, 16f))
            {
                using (SolidBrush pfb = new SolidBrush(Color.FromArgb(150, 8, 12, 20))) g.FillPath(pfb, pp);
                using (Pen ppen = new Pen(Color.FromArgb(44, 255, 255, 255), 1f)) g.DrawPath(ppen, pp);
            }
            float midY = pill.Y + pill.Height / 2f;
            if (_input.Length == 0)
            {
                using (SolidBrush ph = new SolidBrush(Color.FromArgb(120, 146, 158, 178)))
                {
                    g.DrawString("请输入密码", _pwdHintFont, ph, pill, sf);
                }
            }
            else
            {
                int n = _input.Length;
                float spacing = n <= 16 ? 22f : 340f / n;
                if (spacing < 8f) spacing = 8f;
                float r = n <= 16 ? 6.5f : Math.Max(2.6f, spacing * 0.3f);
                float totalW = (n - 1) * spacing;
                float sx = cx - totalW / 2f;
                using (SolidBrush db = new SolidBrush(Color.White))
                {
                    for (int i = 0; i < n; i++)
                    {
                        g.FillEllipse(db, sx + i * spacing - r, midY - r, r * 2f, r * 2f);
                    }
                    bool blinkOn = ((Environment.TickCount / 530) & 1) == 0;
                    if (blinkOn)
                    {
                        float caretX = sx + totalW + r + 10f;
                        using (GraphicsPath cpath = UiDraw.Rounded(new RectangleF(caretX, midY - 15f, 2.5f, 30f), 1.2f))
                        using (SolidBrush cb2 = new SolidBrush(Color.FromArgb(230, 255, 255, 255)))
                        {
                            g.FillPath(cb2, cpath);
                        }
                    }
                }
            }

            if (_pwdError)
            {
                using (SolidBrush eb = new SolidBrush(Color.FromArgb(255, 138, 128)))
                {
                    g.DrawString("密码错误，请重新输入", _msgFont, eb, new RectangleF(card.X, card.Y + 166f, cardW, 40f), sf);
                }
            }
            else
            {
                DrawHintRow(g, cx, card.Y + 184f);
            }
        }

        private void DrawHintRow(Graphics g, float cx, float cy)
        {
            string k1 = "Enter", t1 = "确认", k2 = "Esc", t2 = "取消";
            float w1 = g.MeasureString(k1, _hintKeyFont).Width + 16f;
            float t1w = g.MeasureString(t1, _hintFont).Width;
            float w2 = g.MeasureString(k2, _hintKeyFont).Width + 16f;
            float t2w = g.MeasureString(t2, _hintFont).Width;
            float chipH = 26f, gap = 7f, sep = 22f;
            float total = w1 + gap + t1w + sep + w2 + gap + t2w;
            float x = cx - total / 2f;
            using (StringFormat cf = new StringFormat())
            using (StringFormat lf = new StringFormat())
            using (SolidBrush chipBg = new SolidBrush(Color.FromArgb(40, 48, 64)))
            using (SolidBrush chipTx = new SolidBrush(Color.FromArgb(226, 232, 242)))
            using (SolidBrush tx = new SolidBrush(Color.FromArgb(156, 168, 187)))
            {
                cf.Alignment = StringAlignment.Center;
                cf.LineAlignment = StringAlignment.Center;
                lf.Alignment = StringAlignment.Near;
                lf.LineAlignment = StringAlignment.Center;
                RectangleF r1 = new RectangleF(x, cy - chipH / 2f, w1, chipH);
                using (GraphicsPath p = UiDraw.Rounded(r1, 6f)) g.FillPath(chipBg, p);
                g.DrawString(k1, _hintKeyFont, chipTx, r1, cf);
                x += w1 + gap;
                g.DrawString(t1, _hintFont, tx, new RectangleF(x, cy - chipH / 2f, t1w + 4f, chipH), lf);
                x += t1w + sep;
                RectangleF r2 = new RectangleF(x, cy - chipH / 2f, w2, chipH);
                using (GraphicsPath p2 = UiDraw.Rounded(r2, 6f)) g.FillPath(chipBg, p2);
                g.DrawString(k2, _hintKeyFont, chipTx, r2, cf);
                x += w2 + gap;
                g.DrawString(t2, _hintFont, tx, new RectangleF(x, cy - chipH / 2f, t2w + 4f, chipH), lf);
            }
        }

        private static void DrawLockGlyph(Graphics g, float cx, float cy, float s, int alpha)
        {
            Color col = Color.FromArgb(alpha, 255, 255, 255);
            float r = 12f * s;
            using (Pen pen = new Pen(col, 5f * s))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, cx - r, cy - 14f * s - r, r * 2f, r * 2f, 180, 180);
            }
            RectangleF body = new RectangleF(cx - 18f * s, cy - 14f * s, 36f * s, 28f * s);
            using (GraphicsPath bp = UiDraw.Rounded(body, 6f * s))
            using (SolidBrush b = new SolidBrush(col))
            {
                g.FillPath(b, bp);
            }
            using (SolidBrush key = new SolidBrush(Color.FromArgb(Math.Min(255, alpha), 28, 34, 48)))
            {
                g.FillEllipse(key, cx - 3.2f * s, cy - 3.5f * s, 6.4f * s, 6.4f * s);
                g.FillRectangle(key, cx - 1.3f * s, cy + 1f * s, 2.6f * s, 7f * s);
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Log("OnLoad bounds=" + Bounds.ToString() + " virtual=" + SystemInformation.VirtualScreen.ToString()
                + " noBlock=" + _noBlock + " noExclude=" + _noExclude + " autoSeconds=" + _autoSeconds
                + " combo=" + _comboText + " frostedBackdrop=" + (_backdrop != null));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!_noExclude)
            {
                bool ok = Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE);
                Log("SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)=" + ok + " lastError=" + Marshal.GetLastWin32Error());
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                Native.SetThreadExecutionState(Native.ES_CONTINUOUS | Native.ES_SYSTEM_REQUIRED | Native.ES_DISPLAY_REQUIRED);

                _timer = new System.Windows.Forms.Timer();
                _timer.Interval = 30;
                _timer.Tick += delegate { KeepOnTop(); };
                _timer.Start();
                InstallWinEvents();

                if (!_noBlock)
                {
                    // 第一步：先装钩子，确保从这一刻起键鼠全部失效
                    InstallHooks();

                    // 第二步：策略写入放到后台线程（DisableTaskMgr 写入可能耗时数秒，不能卡住消息循环）
                    _policyDone = new ManualResetEvent(false);
                    _policyOk = false;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            string err;
                            _policyOk = PolicyManager.Apply(out err);
                            Log("PolicyManager.Apply=" + _policyOk + (err == null ? "" : (" err=" + err)));
                        }
                        catch (Exception ex)
                        {
                            Log("PolicyManager.Apply EX: " + ex.ToString());
                            _policyOk = false;
                        }
                        finally
                        {
                            _policyDone.Set();
                        }
                        if (!_policyOk)
                        {
                            Log("策略写入失败，自动解除遮罩退出");
                            try { BeginInvoke(new Action(DoUnlock)); } catch { }
                        }
                    });
                }

                if (_autoSeconds > 0)
                {
                    _autoTimer = new System.Windows.Forms.Timer();
                    _autoTimer.Interval = _autoSeconds * 1000;
                    _autoTimer.Tick += delegate
                    {
                        _autoTimer.Stop();
                        Log("auto test unlock");
                        DoUnlock();
                    };
                    _autoTimer.Start();
                }
                Log("OnShown done timerEnabled=" + _timer.Enabled + " block=" + (!_noBlock));
            }
            catch (Exception ex)
            {
                Log("OnShown EX: " + ex.ToString());
                DoUnlock();
            }
        }

        private void InstallHooks()
        {
            _kbProc = KeyboardHookProc;
            _mouseProc = MouseHookProc;
            IntPtr mod = Native.GetModuleHandle(null);
            _kbHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _kbProc, mod, 0);
            _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, mod, 0);
            Log("InstallHooks kb=" + _kbHook + " mouse=" + _mouseHook + " lastError=" + Marshal.GetLastWin32Error());
            if (_kbHook == IntPtr.Zero || _mouseHook == IntPtr.Zero)
            {
                Log("钩子安装失败，解除遮罩退出");
                DoUnlock();
            }
        }

        private IntPtr KeyboardHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && !_unlocked)
            {
                int msg = wParam.ToInt32();
                Native.KBDLLHOOKSTRUCT info = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                int vk = KeyUtil.NormalizeHookVk((int)info.vkCode);
                if (msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN)
                {
                    bool repeat = _down.Contains(vk);
                    _down.Add(vk);
                    if (!repeat) HandleKeyDown(vk);
                }
                else if (msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP)
                {
                    _down.Remove(vk);
                }
                return (IntPtr)1;
            }
            return Native.CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        private IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && !_unlocked) return (IntPtr)1;
            return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private bool ComboDown()
        {
            for (int i = 0; i < _unlockKeys.Length; i++)
            {
                if (!_down.Contains(_unlockKeys[i])) return false;
            }
            return true;
        }

        private void HandleKeyDown(int vk)
        {
            if (!_pwdMode)
            {
                if (ComboDown())
                {
                    _pwdMode = true;
                    _input = "";
                    _pwdError = false;
                    Log("pwd mode entered");
                    UpdateUi();
                }
                return;
            }

            if (vk >= 0x30 && vk <= 0x39)
            {
                AppendChar((char)('0' + (vk - 0x30)));
            }
            else if (vk >= 0x60 && vk <= 0x69)
            {
                AppendChar((char)('0' + (vk - 0x60)));
            }
            else if (vk >= 0x41 && vk <= 0x5A)
            {
                AppendChar((char)('a' + (vk - 0x41)));
            }
            else if (vk == VK_BACK)
            {
                if (_input.Length > 0) _input = _input.Substring(0, _input.Length - 1);
                _pwdError = false;
                UpdateUi();
            }
            else if (vk == VK_RETURN)
            {
                CheckPwd();
            }
            else if (vk == VK_ESC)
            {
                _pwdMode = false;
                _input = "";
                _pwdError = false;
                Log("pwd mode cancelled");
                UpdateUi();
            }
        }

        private void AppendChar(char c)
        {
            if (_input.Length < 64) _input += c;
            _pwdError = false;
            UpdateUi();
        }

        private void CheckPwd()
        {
            if (_input == _password)
            {
                Log("password ok");
                DoUnlock();
            }
            else
            {
                Log("password wrong len=" + _input.Length);
                _pwdError = true;
                _input = "";
                UpdateUi();
            }
        }

        private void UpdateUi()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(UpdateUi)); } catch { }
                return;
            }
            Invalidate();
            Update();
        }

        private void InstallWinEvents()
        {
            _winEventProc = WinEventProc;
            uint flags = Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS;
            _hookForeground = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _winEventProc, 0, 0, flags);
            _hookShow = Native.SetWinEventHook(Native.EVENT_OBJECT_SHOW, Native.EVENT_OBJECT_SHOW, IntPtr.Zero, _winEventProc, 0, 0, flags);
            _hookMinEnd = Native.SetWinEventHook(Native.EVENT_SYSTEM_MINIMIZEEND, Native.EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, _winEventProc, 0, 0, flags);
            _hookReorder = Native.SetWinEventHook(Native.EVENT_OBJECT_REORDER, Native.EVENT_OBJECT_REORDER, IntPtr.Zero, _winEventProc, 0, 0, flags);
            Log("InstallWinEvents fg=" + _hookForeground + " show=" + _hookShow + " minEnd=" + _hookMinEnd + " reorder=" + _hookReorder);
        }

        private void WinEventProc(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwEventTime)
        {
            if (_unlocked) return;
            if (eventType == Native.EVENT_OBJECT_SHOW && idObject != 0) return; // 只关心顶层窗口的显示
            RaiseMask();
        }

        private void RaiseMask()
        {
            if (_unlocked || !IsHandleCreated || IsDisposed) return;
            try
            {
                int now = Environment.TickCount;
                if (unchecked(now - _lastRaiseTick) < 15) return;
                _lastRaiseTick = now;
                Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            catch { }
        }

        private void KeepOnTop()
        {
            if (_unlocked || !IsHandleCreated) return;
            RaiseMask();
            if (_pwdMode && _input.Length > 0)
            {
                bool on = ((Environment.TickCount / 530) & 1) == 0;
                if (on != _lastCaretOn)
                {
                    _lastCaretOn = on;
                    Invalidate();
                    Update();
                }
            }
            try
            {
                Native.SetThreadExecutionState(Native.ES_CONTINUOUS | Native.ES_SYSTEM_REQUIRED | Native.ES_DISPLAY_REQUIRED);
            }
            catch { }
        }

        private void DoUnlock()
        {
            if (_unlocked) return;
            _unlocked = true;
            Log("unlocked");
            Cleanup();
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(Close));
                else Close();
            }
            catch { }
        }

        private void Cleanup()
        {
            if (_cleaned) return;
            _cleaned = true;
            // 1. 先撤钩子，立刻恢复输入
            try
            {
                if (_kbHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_kbHook); _kbHook = IntPtr.Zero; }
                if (_mouseHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
            }
            catch { }
            try
            {
                if (_hookForeground != IntPtr.Zero) { Native.UnhookWinEvent(_hookForeground); _hookForeground = IntPtr.Zero; }
                if (_hookShow != IntPtr.Zero) { Native.UnhookWinEvent(_hookShow); _hookShow = IntPtr.Zero; }
                if (_hookMinEnd != IntPtr.Zero) { Native.UnhookWinEvent(_hookMinEnd); _hookMinEnd = IntPtr.Zero; }
                if (_hookReorder != IntPtr.Zero) { Native.UnhookWinEvent(_hookReorder); _hookReorder = IntPtr.Zero; }
            }
            catch { }
            // 2. 等后台策略写入流程结束（期间无论写成功与否），再从备份恢复原值
            try
            {
                if (_policyDone != null) _policyDone.WaitOne(30000);
            }
            catch { }
            bool r = PolicyManager.RestoreFromBackup();
            Log("Cleanup policiesRestored=" + r);
            try { Native.SetThreadExecutionState(Native.ES_CONTINUOUS); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _titleFont.Dispose();
                _subFont.Dispose();
                _keyFont.Dispose();
                _promptFont.Dispose();
                _pwdHintFont.Dispose();
                _msgFont.Dispose();
                _hintKeyFont.Dispose();
                _hintFont.Dispose();
            }
            base.Dispose(disposing);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Cleanup();
            base.OnFormClosing(e);
        }
    }
}