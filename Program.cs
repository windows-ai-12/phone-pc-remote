using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Size = System.Drawing.Size;
using Point = System.Drawing.Point;

namespace RemoteBridge
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayContext());
        }
    }

    /// <summary>托盘常驻 + 状态网站 + 网页遥控</summary>
    internal class TrayContext : ApplicationContext
    {
        private NotifyIcon _tray;
        private HttpServer _server;
        private UiMainForm _form;

        public TrayContext()
        {
            CleanupLegacyPinFile();
            _server = new HttpServer(8899);
            _server.Start();

            _tray = new NotifyIcon();
            _tray.Icon = MakeIcon();
            _tray.Text = "远程助手 Win 端 · 网页遥控已开启";
            _tray.Visible = true;

            var menu = new ContextMenuStrip();
            menu.Items.Add("显示主窗口", null, (s, e) => ShowInfo());
            menu.Items.Add("复制内网地址", null, (s, e) => CopyAddr());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, (s, e) => ExitApp());
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (s, e) => ShowInfo();

            string ip = IpHelper.FirstInternalIp();
            _tray.ShowBalloonTip(6000, "远程助手 Win 端已启动 · 网页遥控已开",
                "地址: " + ip + ":8899\n手机和电脑连同一 WiFi，浏览器打开这个地址就能远控",
                ToolTipIcon.Info);

            _form = new UiMainForm(this);
            _form.Show();   // 启动即显示主窗口（网易UU风格）
            _form.Activate();
        }

        public HttpServer Server { get { return _server; } }

        /// <summary>是否已开启开机自启动（计划任务 RemoteBridge）</summary>
        public bool IsAutoStart()
        {
            try
            {
                using (var p = new Process())
                {
                    p.StartInfo.FileName = "schtasks";
                    p.StartInfo.Arguments = "/query /tn RemoteBridge";
                    p.StartInfo.UseShellExecute = false;
                    p.StartInfo.CreateNoWindow = true;
                    p.StartInfo.RedirectStandardOutput = true;
                    p.Start();
                    p.WaitForExit(3000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        /// <summary>切换开机自启动：开启=登录自动以最高权限运行；关闭=取消</summary>
        public void ToggleAutoStart()
        {
            try
            {
                string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "RemoteBridge.exe");
                if (IsAutoStart())
                {
                    var pr = Process.Start(new ProcessStartInfo("schtasks", "/delete /tn RemoteBridge /f")
                    { UseShellExecute = false, CreateNoWindow = true });
                    if (pr != null) pr.Dispose();
                }
                else
                {
                    // 单层引号：schtasks /tr "C:\...\RemoteBridge.exe"（与命令行直接创建一致）
                    var pr = Process.Start(new ProcessStartInfo("schtasks",
                        "/create /tn RemoteBridge /tr \"" + exe + "\" /sc onlogon /rl highest /f")
                    { UseShellExecute = false, CreateNoWindow = true });
                    if (pr != null) pr.Dispose();
                }
            }
            catch { }
            if (_form != null) _form.RefreshData();
        }

        // 持久化文件统一放到 %APPDATA%\RemoteBridge，避免污染 EXE 所在目录（如桌面）
        private static string DataDir()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RemoteBridge");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }
        /// <summary>启动时清掉历史遗留的旧凭证文件，以后不再产生</summary>
        private static void CleanupLegacyPinFile()
        {
            try
            {
                string f = Path.Combine(DataDir(), "remote_pin.txt");
                if (File.Exists(f)) File.Delete(f);
                string old = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "remote_pin.txt");
                if (File.Exists(old)) File.Delete(old);
            }
            catch { }
        }

        public void ShowInfo()
        {
            if (_form == null) _form = new UiMainForm(this);
            _form.RefreshData();
            if (!_form.Visible) _form.Show();
            _form.Activate();
        }

        public void OpenWeb(string page)
        {
            string ip = IpHelper.FirstInternalIp();
            if (string.IsNullOrEmpty(ip)) return;
            try
            {
                string url = "http://" + ip + ":8899/";
                if (!string.IsNullOrEmpty(page)) url = "http://" + ip + ":8899/" + page;
                var pr = System.Diagnostics.Process.Start(url);
                if (pr != null) pr.Dispose();
            }
            catch { }
        }

        public void CopyAddr()
        {
            string ip = IpHelper.FirstInternalIp();
            if (string.IsNullOrEmpty(ip)) return;
            try
            {
                Clipboard.SetText(ip + ":8899");
                _tray.ShowBalloonTip(1500, "已复制", "内网地址已复制到剪贴板（填到手机 APP）", ToolTipIcon.Info);
            }
            catch { }
        }

        public void CopyText(string text)
        {
            try
            {
                if (string.IsNullOrEmpty(text)) return;
                Clipboard.SetText(text);
                _tray.ShowBalloonTip(1500, "已复制", "内容已复制到剪贴板", ToolTipIcon.Info);
            }
            catch { }
        }

        public void ExitApp()
        {
            if (_form != null) _form.AllowClose();
            _server.Stop();
            _tray.Visible = false;
            _tray.Dispose();
            Application.Exit();
        }

        internal static Icon MakeIcon()
        {
            try
            {
                Icon ex = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ex != null) return ex;
            }
            catch { }
            IntPtr h = IntPtr.Zero;
            using (var bmp = new Bitmap(16, 16))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    using (var br = new SolidBrush(Color.FromArgb(0, 120, 212)))
                        g.FillEllipse(br, 1, 1, 14, 14);
                    using (var br2 = new SolidBrush(Color.White))
                        g.FillEllipse(br2, 5, 5, 6, 6);
                }
                h = bmp.GetHicon();
            }
            // FromHandle 不拥有句柄：Clone 后必须 DestroyIcon 释放原句柄，否则每次启动泄漏一个 HICON
            try
            {
                using (var ic = Icon.FromHandle(h))
                    return (Icon)ic.Clone();
            }
            finally
            {
                if (h != IntPtr.Zero) Native.DestroyIcon(h);
            }
        }
    }

    /// <summary>主窗口（网易UU电脑版风格：浅色极简）</summary>
    internal class UiMainForm : Form
    {
        private readonly TrayContext _ctx;
        private string _ip = "", _ex = "", _cur = "0", _today = "0", _total = "0", _autoText = "", _recent = "";
        private bool _allowClose;
        private readonly Rectangle _btnIpCopy = new Rectangle(226, 24, 60, 28);
        private readonly Rectangle _btnAuto = new Rectangle(226, 80, 60, 28);

        // ===== 缓存 GDI 对象（原每帧 new Font/SolidBrush/StringFormat 不释放，长期运行会 GDI 句柄耗尽） =====
        private readonly Font _fTitle = new Font("Microsoft YaHei UI", 22, FontStyle.Bold);
        private readonly Font _fIp = new Font("Microsoft YaHei UI", 19, FontStyle.Bold);
        private readonly Font _fNum = new Font("Microsoft YaHei UI", 24, FontStyle.Bold);
        private readonly Font _fMid = new Font("Microsoft YaHei UI", 12, FontStyle.Bold);
        private readonly Font _fBtn16 = new Font("Microsoft YaHei UI", 14, FontStyle.Bold);
        private readonly Font _fBtn12 = new Font("Microsoft YaHei UI", 12, FontStyle.Bold);
        private readonly Font _fBtn12r = new Font("Microsoft YaHei UI", 12);
        private readonly Font _fBtn11 = new Font("Microsoft YaHei UI", 11, FontStyle.Bold);
        private readonly Font _fBtn10 = new Font("Microsoft YaHei UI", 9, FontStyle.Bold);
        private readonly Font _fLabel11 = new Font("Microsoft YaHei UI", 10);
        private readonly Font _fLabel10 = new Font("Microsoft YaHei UI", 10);
        // 深色现代配色（与手机网页控制台同一套视觉）
        private readonly SolidBrush _bCard = new SolidBrush(Color.FromArgb(16, 22, 35));
        private readonly SolidBrush _bBorder = new SolidBrush(Color.FromArgb(30, 41, 59));
        private readonly SolidBrush _bWhite = new SolidBrush(Color.FromArgb(241, 245, 249));
        private readonly SolidBrush _bSlate = new SolidBrush(Color.FromArgb(148, 163, 184));
        private readonly SolidBrush _bLabel = new SolidBrush(Color.FromArgb(203, 213, 225));
        private readonly SolidBrush _bMuted = new SolidBrush(Color.FromArgb(100, 116, 139));
        private readonly SolidBrush _bBlue = new SolidBrush(Color.FromArgb(59, 130, 246));
        private readonly SolidBrush _bIndigo = new SolidBrush(Color.FromArgb(99, 102, 241));
        private readonly SolidBrush _bGreen = new SolidBrush(Color.FromArgb(52, 211, 153));
        private readonly SolidBrush _bPill = new SolidBrush(Color.FromArgb(30, 41, 59));
        private readonly StringFormat _sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        private readonly StringFormat _sfLeft = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };
        private readonly System.Windows.Forms.Timer _timer;

        public UiMainForm(TrayContext ctx)
        {
            _ctx = ctx;
            Text = "远程助手 Win 端";
            Icon = TrayContext.MakeIcon();   // 任务栏图标 = 四色窗（与 exe 一致）
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(300, 122);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.FromArgb(11, 15, 20);
            DoubleBuffered = true;

            Shown += (s, e) => { RefreshData(); Native.EnableBlurBehind(Handle); };
            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 3000;
            _timer.Tick += (s, e) => RefreshData();
            _timer.Start();

            FormClosing += (s, e) =>
            {
                if (!_allowClose)
                {
                    e.Cancel = true;
                    Hide();   // 关窗口=最小化到托盘，服务不中断
                }
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _timer.Dispose(); } catch { }
                var fonts = new[] { _fTitle, _fIp, _fNum, _fMid, _fBtn16, _fBtn12, _fBtn12r, _fBtn11, _fBtn10, _fLabel11, _fLabel10 };
                foreach (var f in fonts) try { f.Dispose(); } catch { }
                var brushes = new[] { _bCard, _bBorder, _bWhite, _bSlate, _bLabel, _bMuted, _bBlue, _bIndigo, _bGreen, _bPill };
                foreach (var b in brushes) try { b.Dispose(); } catch { }
                try { _sfCenter.Dispose(); } catch { }
                try { _sfLeft.Dispose(); } catch { }
                try { if (_bgCache != null) { _bgCache.Dispose(); _bgCache = null; } } catch { }
            }
            base.Dispose(disposing);
        }

        public void AllowClose() { _allowClose = true; Close(); }

        public void RefreshData()
        {
            _ip = IpHelper.FirstInternalIp();
            string ex = IpHelper.ExternalIpCached;
            _ex = string.IsNullOrEmpty(ex) ? "" : ex;
            StatsData st = _ctx.Server.Stats;
            _cur = st.Current.ToString();
            _today = st.Today.ToString();
            _total = st.Total.ToString();
            _autoText = _ctx.IsAutoStart() ? "已开启" : "未开启";
            _recent = st.RecentText;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            Point p = e.Location;
            if (_btnIpCopy.Contains(p)) _ctx.CopyText(_ip + ":8899");
            else if (_btnAuto.Contains(p)) _ctx.ToggleAutoStart();
        }


        private static GraphicsPath RoundedRect(Rectangle r, int rad)
        {
            var path = new GraphicsPath();
            int d = rad * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            PaintBackground(g);

            // 内网地址
            g.DrawString("内网地址 · 同一 WiFi 填这个", _fLabel11, _bLabel, 14, 9);
            g.DrawString(string.IsNullOrEmpty(_ip) ? "获取中…" : _ip, _fIp, _bWhite, 14, 26);
            PaintPill(g, _btnIpCopy, "复制", _bBlue);

            // 开机自启动
            g.DrawString("开机自启动", _fLabel11, _bLabel, 14, 63);
            bool onAuto = _autoText == "已开启";
            g.DrawString(_autoText, _fMid, _bCard, 15, 82);
            g.DrawString(_autoText, _fMid, onAuto ? _bGreen : _bWhite, 14, 81);
            PaintPill(g, _btnAuto, "切换", _bSlate);
        }

        /// <summary>胶囊按钮：深色底 + 居中文字</summary>
        private void PaintPill(Graphics g, Rectangle r, string text, SolidBrush fg)
        {
            using (var path = RoundedRect(r, r.Height / 2))
                g.FillPath(_bPill, path);
            g.DrawString(text, _fBtn10, fg, r, _sfCenter);
        }

        private void PaintBackground(Graphics g)
        {
            if (_bgCache == null) _bgCache = MakeBlurredWallpaper();
            if (_bgCache != null)
            {
                double s = Math.Max((double)ClientSize.Width / _bgCache.Width, (double)ClientSize.Height / _bgCache.Height);
                int dw = (int)(_bgCache.Width * s);
                int dh = (int)(_bgCache.Height * s);
                int dx = (ClientSize.Width - dw) / 2;
                int dy = (ClientSize.Height - dh) / 2;
                g.DrawImage(_bgCache, dx, dy, dw, dh);
            }
            else
            {
                using (var lg = new LinearGradientBrush(ClientRectangle, Color.FromArgb(30, 60, 130), Color.FromArgb(10, 20, 45), 45F))
                    g.FillRectangle(lg, ClientRectangle);
            }
            // 半透明深色遮罩，保证文字可读
            using (var ov = new SolidBrush(Color.FromArgb(92, 8, 12, 20)))
                g.FillRectangle(ov, ClientRectangle);
        }
        private static Bitmap _bgCache;

        private static Bitmap MakeBlurredWallpaper()
        {
            Bitmap src = null, small = null, big = null;
            try
            {
                src = new Bitmap(@"C:\Windows\Web\Wallpaper\Windows\img0.jpg");
                int w = 96;
                int h = (int)(src.Height * w / (double)src.Width);
                small = new Bitmap(w, h);
                using (var sg = Graphics.FromImage(small))
                {
                    sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    sg.DrawImage(src, 0, 0, w, h);
                }
                big = new Bitmap(src.Width, src.Height);
                using (var bg = Graphics.FromImage(big))
                {
                    bg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    bg.DrawImage(small, 0, 0, big.Width, big.Height);
                }
                return big;
            }
            catch { try { if (big != null) big.Dispose(); } catch { } return null; }
            finally
            {
                try { if (small != null) small.Dispose(); } catch { }
                try { if (src != null) src.Dispose(); } catch { }
            }
        }

    }

    /// <summary>IP 工具</summary>
    internal static class IpHelper
    {
        private static string _external;
        private static DateTime _externalTime;

        public static string ExternalIpCached
        {
            get
            {
                if (!string.IsNullOrEmpty(_external) && (DateTime.Now - _externalTime).TotalMinutes < 10)
                    return _external;
                return null;
            }
        }

        public static string FirstInternalIp()
        {
            try
            {
                string fallback = null;
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up) continue;
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string desc = (n.Description ?? "") + (n.Name ?? "");
                    // 跳过 VMware/VirtualBox/虚拟网卡（手机连不到）
                    if (desc.IndexOf("VMware", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        desc.IndexOf("VirtualBox", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        desc.IndexOf("Hyper-V", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        desc.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        desc.IndexOf("TAP-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    foreach (UnicastIPAddressInformation u in n.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(u.Address)) continue;
                        string s = u.Address.ToString();
                        if (s.StartsWith("169.254.")) continue;
                        // 有默认网关的物理网卡 = 真实上网网卡，优先返回
                        if (n.GetIPProperties().GatewayAddresses.Count > 0) return s;
                        if (fallback == null) fallback = s;
                    }
                }
                if (fallback != null) return fallback;
            }
            catch { }
            return "127.0.0.1";
        }

        public static void FetchExternalIpAsync()
        {
            Task.Run(() =>
            {
                // 多源轮流试：国外的被墙就换国内直连源；全部失败 30 秒后重试（while 常驻，避免递归开新 Task）
                string[] urls = new string[] {
                    "https://api.ipify.org",
                    "http://ip.42.pl/raw",
                    "https://myip.ipip.net",
                    "https://ddns.oray.com/checkip",
                    "https://4.ipw.cn",
                    "https://ifconfig.me/ip"
                };
                while (true)
                {
                    bool ok = false;
                    foreach (string u in urls)
                    {
                        try
                        {
                            var req = (HttpWebRequest)WebRequest.Create(u);
                            req.Method = "GET";
                            req.Timeout = 8000;
                            req.ReadWriteTimeout = 8000;
                            req.UserAgent = "RemoteBridge/2.0";
                            using (var resp = (HttpWebResponse)req.GetResponse())
                            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                            {
                                string s = sr.ReadToEnd();
                                Match m = Regex.Match(s ?? "", @"\b\d{1,3}(\.\d{1,3}){3}\b");
                                if (m.Success)
                                {
                                    _external = m.Value;
                                    _externalTime = DateTime.Now;
                                    ok = true;
                                    break;
                                }
                            }
                        }
                        catch { }
                    }
                    if (ok) return;
                    Thread.Sleep(30000);
                }
            });
        }
    }

    internal class StatsData
    {
        public int Current;
        public int Today;
        public long Total;
        public string RecentText;
    }

    /// <summary>内置 HTTP 服务：状态网站 + 遥控 API + 网页遥控</summary>
    internal class HttpServer
    {
        private readonly HttpListener _listener = new HttpListener();
        private readonly int _port;
        private CancellationTokenSource _cts;
        private int _active;
        private long _total;
        private readonly ConcurrentDictionary<string, DateTime> _today = new ConcurrentDictionary<string, DateTime>();
        private readonly ConcurrentQueue<string> _recent = new ConcurrentQueue<string>();
        private DateTime _todayDate = DateTime.Today;
        private static readonly Random Rnd = new Random();

        // 专属 APP 凭证：只放行携带同一密钥的 APP，浏览器裸访问被拒绝。
        private const string AppKey = "rb-win-app-7f3a9c2e1b4d6085";
        private static readonly bool RequireAppKey = false;   // 浏览器直接打开即可用，不再强制装 APP；APP 装了也能用

        public HttpServer(int port)
        {
            _port = port;
            _listener.Prefixes.Add("http://+:" + _port + "/");
        }

        public void Start()
        {
            _listener.Start();
            IpHelper.FetchExternalIpAsync();
            StartScreenCache();   // 后台持续截屏缓存最新帧
            _cts = new CancellationTokenSource();
            Task.Run(() => AcceptLoop(_cts.Token));
        }

        public void Stop()
        {
            _scrRunning = false;
            try { if (_cts != null) _cts.Cancel(); } catch { }
            try { _listener.Stop(); } catch { }
        }

        private async Task AcceptLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { break; }
                Handle(ctx);
            }
        }

        private void Handle(HttpListenerContext ctx)
        {
            Interlocked.Increment(ref _active);
            RollDay();
            string ip = "?";
            try { ip = ctx.Request.RemoteEndPoint != null ? (ctx.Request.RemoteEndPoint.Address != null ? ctx.Request.RemoteEndPoint.Address.ToString() : "?") : "?"; } catch { }
            _today.TryAdd(ip, DateTime.Now);
            _recent.Enqueue(DateTime.Now.ToString("HH:mm:ss") + "  " + ip);
            while (_recent.Count > 20) { string drop; _recent.TryDequeue(out drop); }
            Interlocked.Increment(ref _total);

            try
            {
                string path = ctx.Request.Url.AbsolutePath.ToLowerInvariant();
                ctx.Response.AddHeader("Access-Control-Allow-Origin", "*");
                ctx.Response.AddHeader("Cache-Control", "no-store");
                if (RequireAppKey && !HasAppCredential(ctx))
                {
                    try
                    {
                        ctx.Response.StatusCode = 403;
                        if (path.StartsWith("api/"))
                        {
                            byte[] j = Encoding.UTF8.GetBytes("{\"ok\":false,\"msg\":\"app-only\"}");
                            ctx.Response.ContentType = "application/json; charset=utf-8";
                            ctx.Response.OutputStream.Write(j, 0, j.Length);
                        }
                        else
                        {
                            byte[] h = Encoding.UTF8.GetBytes("<!doctype html><html><head><meta charset=\"utf-8\"></head><body style=\"margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;font-family:sans-serif;background:#0B0F14;color:#E5E7EB;padding:24px;text-align:center\"><div><p style=\"font-size:22px;font-weight:700;margin:0 0 14px\">使用app畅享极速远控！</p><a href=\"https://github.com/windows-ai-12/phone-pc-remote/releases\" style=\"display:inline-block;background:linear-gradient(135deg,#3B82F6,#6366F1);color:#fff;text-decoration:none;font-size:15px;font-weight:700;padding:13px 26px;border-radius:12px\">app 下载</a></div></body></html>");
                            ctx.Response.ContentType = "text/html; charset=utf-8";
                            ctx.Response.OutputStream.Write(h, 0, h.Length);
                        }
                    }
                    catch { }
                    try { ctx.Response.Close(); } catch { }
                    return;
                }
                if (path.EndsWith("api/conn"))
                {
                    WriteJson(ctx, "{\"internalIp\":\"" + IpHelper.FirstInternalIp() +
                        "\",\"externalIp\":\"" + (IpHelper.ExternalIpCached ?? "") +
                        "\",\"current\":" + _active +
                        ",\"today\":" + _today.Count +
                        ",\"total\":" + _total + "}");
                }
                else if (path.EndsWith("api/check"))
                {
                    WriteJson(ctx, "{\"ok\":" + (IsAuthed(ctx) ? "true" : "false") + "}");
                }
                else if (path.EndsWith("api/screen"))
                {
                    if (!IsAuthed(ctx)) { ctx.Response.StatusCode = 401; WriteJson(ctx, "{\"ok\":false,\"msg\":\"auth\"}"); }
                    else WriteScreen(ctx);
                }
                else if (path.EndsWith("api/mouse"))
                {
                    if (!IsAuthed(ctx)) { ctx.Response.StatusCode = 401; WriteJson(ctx, "{\"ok\":false,\"msg\":\"auth\"}"); }
                    else { HandleMouse(ctx); WriteJson(ctx, "{\"ok\":true}"); }
                }
                else if (path.EndsWith("api/key"))
                {
                    if (!IsAuthed(ctx)) { ctx.Response.StatusCode = 401; WriteJson(ctx, "{\"ok\":false,\"msg\":\"auth\"}"); }
                    else { HandleKey(ctx); WriteJson(ctx, "{\"ok\":true}"); }
                }
                else if (path.EndsWith("api/launch"))
                {
                    if (!IsAuthed(ctx)) { ctx.Response.StatusCode = 401; WriteJson(ctx, "{\"ok\":false,\"msg\":\"auth\"}"); }
                    else { HandleLaunch(ctx); WriteJson(ctx, "{\"ok\":true}"); }
                }
                else if (path.EndsWith("api/files"))
                {
                    if (!IsAuthed(ctx)) { ctx.Response.StatusCode = 401; WriteJson(ctx, "{\"ok\":false,\"msg\":\"auth\"}"); }
                    else HandleFiles(ctx);
                }
                else if (path.EndsWith("api/download"))
                {
                    if (!IsAuthed(ctx)) { ctx.Response.StatusCode = 401; WriteJson(ctx, "{\"ok\":false,\"msg\":\"auth\"}"); }
                    else HandleDownload(ctx);
                }
                else if (path.EndsWith("api/upload"))
                {
                    if (!IsAuthed(ctx)) { ctx.Response.StatusCode = 401; WriteJson(ctx, "{\"ok\":false,\"msg\":\"auth\"}"); }
                    else { HandleUpload(ctx); WriteJson(ctx, "{\"ok\":true}"); }
                }
                else if (path.EndsWith("remote") || path == "/" || path.Length <= 1)
                {
                    WriteHtml(ctx, BuildRemotePage());
                }
                else
                {
                    // 其余路径一律进控制台，彻底去掉「必须装 app」拦截页
                    WriteHtml(ctx, BuildRemotePage());
                }
                ctx.Response.Close();
            }
            catch { try { ctx.Response.Close(); } catch { } }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        private bool IsAuthed(HttpListenerContext ctx)
        {
            // 同一局域网内直接放行
            return true;
        }

        // 校验是否携带专属 APP 凭证（预埋，RequireAppKey=false 时不生效）
        private bool HasAppCredential(HttpListenerContext ctx)
        {
            try
            {
                string v = ctx.Request.Headers["X-App-Key"];
                if (string.IsNullOrEmpty(v))
                {
                    var c = ctx.Request.Cookies["appkey"];
                    if (c != null) v = c.Value;
                }
                if (string.IsNullOrEmpty(v)) v = ctx.Request.QueryString["appkey"];
                return !string.IsNullOrEmpty(v) && v == AppKey;
            }
            catch { return false; }
        }

        private void WriteJson(HttpListenerContext ctx, string json)
        {
            byte[] b = Encoding.UTF8.GetBytes(json);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            NoCache(ctx);
            ctx.Response.OutputStream.Write(b, 0, b.Length);
        }

        private static void NoCache(HttpListenerContext ctx)
        {
            try
            {
                ctx.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
                ctx.Response.Headers["Pragma"] = "no-cache";
                ctx.Response.Headers["Expires"] = "0";
            }
            catch { }
        }

        private void WriteHtml(HttpListenerContext ctx, string html)
        {
            byte[] b = Encoding.UTF8.GetBytes(html);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "text/html; charset=utf-8";
            NoCache(ctx);
            ctx.Response.OutputStream.Write(b, 0, b.Length);
        }

        /// <summary>后台截屏缓存：线程持续生成最新帧，/api/screen 秒回，操作后立即补帧</summary>
        private volatile byte[] _scrCache;
        private volatile int _scrW, _scrH, _scrOX, _scrOY, _scrIW, _scrIH;
        private Thread _scrThread;
        private volatile bool _scrRunning;
        private volatile int _scrMode = 0;    // 0=流畅 1=标准 2=高清
        private volatile int _scrSeq = 0;     // 画面版本号：有新画面才 +1，手机凭它跳过重复帧
        private volatile int _lastHash = 0;   // 上一帧采样哈希
        private readonly object _capLock = new object();   // 截屏串行化（后台线程与切档共用）
        private Bitmap _fullBmp;              // 兜底路径用的全屏缓冲
        private IntPtr _hdcScreen = IntPtr.Zero, _hdcMem = IntPtr.Zero, _hbmpDib = IntPtr.Zero;
        private IntPtr _hOldSel = IntPtr.Zero, _dibBits = IntPtr.Zero;
        private int _dibW, _dibH;

        private void StartScreenCache()
        {
            if (_scrThread != null && _scrThread.IsAlive) return;
            _scrRunning = true;
            _scrThread = new Thread(() =>
            {
                int idle = 0;   // 连续静止帧数
                while (_scrRunning)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        byte[] f = CaptureFrame();
                        if (f != null) { _scrCache = f; idle = 0; }   // 画面没变就保留旧帧，不重编码
                        else idle++;
                    }
                    catch { }
                    int el = (int)sw.ElapsedMilliseconds;
                    int target = _scrMode == 0 ? 30 : (_scrMode == 1 ? 40 : 50);
                    if (idle > 3) target += 90;   // 长时间静止就放慢采样，别一直吃满 CPU 拖慢整机
                    int slp = target - el;
                    if (slp < 4) slp = 4;
                    try { Thread.Sleep(slp); } catch { }
                }
            }) { IsBackground = true };
            _scrThread.Start();
        }

        /// <summary>建立/复用屏幕 BitBlt 到 DIB 的零拷贝通道（比 GDI+ CopyFromScreen 快且静止时几乎零额外开销）</summary>
        private void EnsureDib(int vw, int vh)
        {
            if (_hbmpDib != IntPtr.Zero && _dibW == vw && _dibH == vh) return;
            ReleaseDib();
            _hdcScreen = Native.GetDC(IntPtr.Zero);
            _hdcMem = Native.CreateCompatibleDC(_hdcScreen);
            var bi = new Native.BITMAPINFOHEADER();
            bi.biSize = 40;
            bi.biWidth = vw;
            bi.biHeight = -vh;      // 负数=自上而下，正好对上屏幕顺序
            bi.biPlanes = 1;
            bi.biBitCount = 32;
            bi.biCompression = 0;
            IntPtr bits;
            _hbmpDib = Native.CreateDIBSection(_hdcMem, ref bi, 0, out bits, IntPtr.Zero, 0);
            if (_hbmpDib != IntPtr.Zero)
            {
                _dibBits = bits;
                _hOldSel = Native.SelectObject(_hdcMem, _hbmpDib);
                _dibW = vw; _dibH = vh;
            }
        }

        private void ReleaseDib()
        {
            try { if (_hOldSel != IntPtr.Zero && _hdcMem != IntPtr.Zero) Native.SelectObject(_hdcMem, _hOldSel); } catch { }
            try { if (_hbmpDib != IntPtr.Zero) Native.DeleteObject(_hbmpDib); } catch { }
            try { if (_hdcMem != IntPtr.Zero) Native.DeleteDC(_hdcMem); } catch { }
            try { if (_hdcScreen != IntPtr.Zero) Native.ReleaseDC(IntPtr.Zero, _hdcScreen); } catch { }
            _hdcScreen = IntPtr.Zero; _hdcMem = IntPtr.Zero; _hbmpDib = IntPtr.Zero;
            _hOldSel = IntPtr.Zero; _dibBits = IntPtr.Zero; _dibW = 0; _dibH = 0;
        }

        /// <summary>直接对 DIB 内存采样算哈希：不复制整屏、不建位图，成本几乎为零</summary>
        private int HashDib(int w, int h)
        {
            int hash = 17;
            int stride = w * 4;
            int sx = Math.Max(1, w / 32), sy = Math.Max(1, h / 18);
            for (int y = sy / 2; y < h; y += sy)
            {
                int row = y * stride;
                for (int x = sx / 2; x < w; x += sx)
                {
                    int v = System.Runtime.InteropServices.Marshal.ReadInt32(_dibBits, row + x * 4);
                    // 丢掉最低 2 位，避免轻微抖动被当成变化
                    hash = hash * 31 + ((v & 0xFC) >> 2) + ((v >> 8) & 0xFC) * 7 + ((v >> 16) & 0xFC) * 13;
                }
            }
            return hash;
        }

        /// <summary>截屏并压缩 JPEG；画面与上一帧相同则返回 null（省带宽、省手机解码）</summary>
        private byte[] CaptureFrame()
        {
            lock (_capLock)
            {
                Rectangle vs = SystemInformation.VirtualScreen;
                int vw = vs.Width, vh = vs.Height;
                int mode = _scrMode;
                int iw = mode == 0 ? 800 : (mode == 1 ? 1120 : Math.Min(vw, 1366));
                long q = mode == 0 ? 55L : (mode == 1 ? 72L : 88L);
                int ih = (int)Math.Round((double)vh * iw / vw);
                if (ih < 2) ih = 2;

                try { EnsureDib(vw, vh); } catch { }

                if (_hbmpDib == IntPtr.Zero) return CaptureFrameFallback(vs, iw, ih, q);

                Native.BitBlt(_hdcMem, 0, 0, vw, vh, _hdcScreen, vs.X, vs.Y, 0x00CC0020);
                int h = HashDib(vw, vh);
                bool sizeChanged = (_scrIW != iw || _scrIH != ih);
                if (_scrCache != null && h == _lastHash && !sizeChanged) return null;   // 一字未变，连缩放都省了
                _lastHash = h;

                using (var full = new Bitmap(vw, vh, vw * 4, System.Drawing.Imaging.PixelFormat.Format32bppRgb, _dibBits))
                using (var thumb = new Bitmap(iw, ih, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (var g3 = Graphics.FromImage(thumb))
                    {
                        g3.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                        g3.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                        g3.DrawImage(full, 0, 0, iw, ih);
                    }
                    byte[] jpg = EncodeJpeg(thumb, q);
                    _scrW = vw; _scrH = vh; _scrOX = vs.X; _scrOY = vs.Y; _scrIW = iw; _scrIH = ih;
                    _scrSeq++;
                    return jpg;
                }
            }
        }

        /// <summary>DIB 通道建不起来时的老路径（GDI+ 抓屏 + 缩放）</summary>
        private byte[] CaptureFrameFallback(Rectangle vs, int iw, int ih, long q)
        {
            int vw = vs.Width, vh = vs.Height;
            if (_fullBmp == null || _fullBmp.Width != vw || _fullBmp.Height != vh)
            {
                if (_fullBmp != null) { try { _fullBmp.Dispose(); } catch { } }
                _fullBmp = new Bitmap(vw, vh, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            }
            using (var thumb = new Bitmap(iw, ih, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(_fullBmp)) g.CopyFromScreen(vs.X, vs.Y, 0, 0, _fullBmp.Size);
                using (var g3 = Graphics.FromImage(thumb))
                {
                    g3.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                    g3.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g3.DrawImage(_fullBmp, 0, 0, iw, ih);
                }
                byte[] ret = EncodeIfChanged(thumb, iw, ih, q);
                _scrW = vw; _scrH = vh; _scrOX = vs.X; _scrOY = vs.Y; _scrIW = iw; _scrIH = ih;
                return ret;
            }
        }

        private static byte[] EncodeJpeg(Bitmap bmp, long q)
        {
            using (var ms = new MemoryStream())
            {
                using (var ep = new EncoderParameters(1))
                {
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q);
                    bmp.Save(ms, GetJpegEncoder(), ep);
                }
                return ms.ToArray();
            }
        }

        /// <summary>画面有变化才编码 JPEG 并 +1 版本号，否则返回 null</summary>
        private byte[] EncodeIfChanged(Bitmap thumb, int iw, int ih, long q)
        {
            int h = QuickHash(thumb);
            if (_scrCache != null && h == _lastHash && _scrIW == iw && _scrIH == ih) return null;
            _lastHash = h;
            var enc = GetJpegEncoder();
            using (var ms = new MemoryStream())
            {
                using (var ep = new EncoderParameters(1))
                {
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q);
                    thumb.Save(ms, enc, ep);
                }
                byte[] ret = ms.ToArray();
                _scrSeq++;
                return ret;
            }
        }

        /// <summary>采样缩略图像素算哈希，判断画面是否变化（比逐像素比快得多）</summary>
        private static int QuickHash(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            System.Drawing.Imaging.BitmapData bd = null;
            try
            {
                bd = bmp.LockBits(new Rectangle(0, 0, w, h),
                    System.Drawing.Imaging.ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                int stride = bd.Stride;
                int bytes = stride * h;
                if (bytes < 0) bytes = -bytes;
                byte[] buf = new byte[bytes];
                System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, buf, 0, bytes);
                int hash = 17;
                int sx = Math.Max(1, w / 32), sy = Math.Max(1, h / 18);
                for (int y = sy / 2; y < h; y += sy)
                {
                    int row = y * stride;
                    for (int x = sx / 2; x < w; x += sx)
                    {
                        int i = row + x * 3;
                        if (i + 2 >= bytes) continue;
                        hash = hash * 31 + buf[i] + buf[i + 1] * 7 + buf[i + 2] * 13;
                    }
                }
                return hash;
            }
            catch { return Environment.TickCount; }
            finally { if (bd != null) { try { bmp.UnlockBits(bd); } catch { } } }
        }

        /// <summary>秒回最新缓存帧；手机带上版本号 s=，画面没更新就回 204 空响应，几乎不耗流量</summary>
        private void WriteScreen(HttpListenerContext ctx)
        {
            string qs = ctx.Request.QueryString["q"];
            if (qs != null)
            {
                int m;
                if (int.TryParse(qs, out m) && m >= 0 && m <= 2 && m != _scrMode)
                {
                    _scrMode = m;
                    _lastHash = 0;     // 换档后强制重出一帧
                    _scrCache = null;  // 丢掉旧档缓存，本次请求同步出新的，切档立即生效
                }
            }
            int since = -1;
            string ss = ctx.Request.QueryString["s"];
            if (ss != null) { int sv; if (int.TryParse(ss, out sv)) since = sv; }

            byte[] jpg = _scrCache;
            if (jpg == null)
            {
                byte[] f = CaptureFrame();
                if (f != null) _scrCache = f;
                jpg = _scrCache;
            }
            NoCache(ctx);
            ctx.Response.AddHeader("X-Seq", _scrSeq.ToString());
            if (jpg == null || (since >= 0 && since == _scrSeq))
            {
                ctx.Response.StatusCode = 204;   // 画面没变化：空响应，手机保留上一张图
                try { ctx.Response.OutputStream.Close(); } catch { }
                return;
            }
            ctx.Response.ContentType = "image/jpeg";
            ctx.Response.AddHeader("X-SW", _scrW.ToString());
            ctx.Response.AddHeader("X-SH", _scrH.ToString());
            ctx.Response.AddHeader("X-OX", _scrOX.ToString());
            ctx.Response.AddHeader("X-OY", _scrOY.ToString());
            ctx.Response.AddHeader("X-IW", _scrIW.ToString());
            ctx.Response.AddHeader("X-IH", _scrIH.ToString());
            ctx.Response.OutputStream.Write(jpg, 0, jpg.Length);
        }

        private static ImageCodecInfo GetJpegEncoder()
        {
            foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                if (c.FormatID == ImageFormat.Jpeg.Guid) return c;
            return null;
        }

        private void HandleMouse(HttpListenerContext ctx)
        {
            var p = ReadJson(ctx);
            try
            {
                int x = GetInt(p, "x", 0);
                int y = GetInt(p, "y", 0);
                string action = GetStr(p, "action", "click");
                int scroll = GetInt(p, "scroll", 0);
                Rectangle vs = SystemInformation.VirtualScreen;
                int sx = vs.X + x, sy = vs.Y + y;
                Native.SetCursorPos(sx, sy);
                // 注意：mouse_event 的 dx/dy 是“相对偏移”，已用 SetCursorPos 定位，这里必须传 0,0 原地触发
                switch (action)
                {
                    case "click":
                        Native.MouseEvent(Native.MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
                        Native.MouseEvent(Native.MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
                        break;
                    case "dbl":
                        Native.MouseEvent(Native.MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
                        Native.MouseEvent(Native.MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
                        Native.MouseEvent(Native.MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
                        Native.MouseEvent(Native.MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
                        break;
                    case "right":
                        Native.MouseEvent(Native.MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, 0);
                        Native.MouseEvent(Native.MOUSEEVENTF_RIGHTUP, 0, 0, 0, 0);
                        break;
                    case "down":
                        Native.MouseEvent(Native.MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
                        break;
                    case "up":
                        Native.MouseEvent(Native.MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
                        break;
                }
                if (scroll != 0)
                    Native.MouseEvent(Native.MOUSEEVENTF_WHEEL, 0, 0, scroll, 0);
            }
            catch { }
        }

        private void HandleKey(HttpListenerContext ctx)
        {
            var p = ReadJson(ctx);
            try
            {
                string text = GetStr(p, "text", "");
                string key = GetStr(p, "key", "");
                string combo = GetStr(p, "combo", "");
                string ch = GetStr(p, "ch", "");
                int ctrl = GetInt(p, "ctrl", 0);
                int alt = GetInt(p, "alt", 0);
                if (!string.IsNullOrEmpty(text))
                {
                    // 剪贴板 + Ctrl+V，支持中文任意文本
                    Clipboard.SetText(text);
                    Native.KeybdEvent(0x11, 0, 0, 0);          // Ctrl down
                    Native.KeybdEvent(0x56, 0, 0, 0);          // V down
                    Native.KeybdEvent(0x56, 0, 2, 0);          // V up
                    Native.KeybdEvent(0x11, 0, 2, 0);          // Ctrl up
                }
                else if (!string.IsNullOrEmpty(ch))
                {
                    // 完整键盘：逐字符键入（大写/符号自动带 Shift，支持 Ctrl/Alt 粘滞组合）
                    char c = ch[0];
                    byte vk; bool shift;
                    if (MapChar(c, out vk, out shift) && vk != 0)
                    {
                        if (ctrl != 0) Native.KeybdEvent(0x11, 0, 0, 0);
                        if (alt != 0) Native.KeybdEvent(0x12, 0, 0, 0);
                        if (shift) Native.KeybdEvent(0x10, 0, 0, 0);
                        Native.KeybdEvent(vk, 0, 0, 0);
                        Native.KeybdEvent(vk, 0, 2, 0);
                        if (shift) Native.KeybdEvent(0x10, 0, 2, 0);
                        if (alt != 0) Native.KeybdEvent(0x12, 0, 2, 0);
                        if (ctrl != 0) Native.KeybdEvent(0x11, 0, 2, 0);
                    }
                }
                else if (!string.IsNullOrEmpty(combo))
                {
                    string[] parts = combo.Split('+');
                    byte[] mods = new byte[3];
                    int mi = 0;
                    byte main = 0;
                    for (int i = 0; i < parts.Length; i++)
                    {
                        string s = parts[i].Trim().ToLower();
                        if (s == "ctrl") mods[mi++] = 0x11;
                        else if (s == "alt") mods[mi++] = 0x12;
                        else if (s == "win") mods[mi++] = 0x5B;
                        else if (s == "shift") mods[mi++] = 0x10;
                        else main = MapKey(s);
                    }
                    for (int i = 0; i < mi; i++) Native.KeybdEvent(mods[i], 0, 0, 0);
                    if (main != 0)
                    {
                        Native.KeybdEvent(main, 0, 0, 0);
                        Native.KeybdEvent(main, 0, 2, 0);
                    }
                    for (int i = mi - 1; i >= 0; i--) Native.KeybdEvent(mods[i], 0, 2, 0);
                }
                else if (!string.IsNullOrEmpty(key))
                {
                    byte vk = MapKey(key);
                    if (vk != 0)
                    {
                        Native.KeybdEvent(vk, 0, 0, 0);
                        Native.KeybdEvent(vk, 0, 2, 0);
                    }
                }
            }
            catch { }
        }

        private static byte MapKey(string key)
        {
            switch (key)
            {
                case "enter": return 0x0D;
                case "back": return 0x08;
                case "tab": return 0x09;
                case "esc": return 0x1B;
                case "space": return 0x20;
                case "del": return 0x2E;
                case "caps": return 0x14;
                case "ins": return 0x2D;
                case "up": return 0x26;
                case "down": return 0x28;
                case "left": return 0x25;
                case "right": return 0x27;
                case "win": return 0x5B;
                case "f1": return 0x70;
                case "f2": return 0x71;
                case "f3": return 0x72;
                case "f4": return 0x73;
                case "f5": return 0x74;
                case "f6": return 0x75;
                case "f7": return 0x76;
                case "f8": return 0x77;
                case "f9": return 0x78;
                case "f10": return 0x79;
                case "f11": return 0x7A;
                case "f12": return 0x7B;
                case "home": return 0x24;
                case "end": return 0x23;
                case "pgup": return 0x21;
                case "pgdn": return 0x22;
            }
            if (key.Length == 1 && key[0] >= 'a' && key[0] <= 'z') return (byte)(0x41 + (key[0] - 'a'));
            if (key.Length == 1 && key[0] >= '0' && key[0] <= '9') return (byte)(0x30 + (key[0] - '0'));
            return 0;
        }

        /// <summary>字符 → 虚拟键码 + 是否需要 Shift（完整键盘逐键输入用）</summary>
        private static bool MapChar(char c, out byte vk, out bool shift)
        {
            shift = false;
            if (c >= 'a' && c <= 'z') { vk = (byte)(0x41 + (c - 'a')); return true; }
            if (c >= 'A' && c <= 'Z') { vk = (byte)(0x41 + (c - 'A')); shift = true; return true; }
            if (c >= '0' && c <= '9') { vk = (byte)(0x30 + (c - '0')); return true; }
            switch (c)
            {
                case ' ': vk = 0x20; return true;
                case '\t': vk = 0x09; return true;
                case '\r': case '\n': vk = 0x0D; return true;
                case '`': vk = 0xC0; return true;
                case '~': vk = 0xC0; shift = true; return true;
                case '-': vk = 0xBD; return true;
                case '_': vk = 0xBD; shift = true; return true;
                case '=': vk = 0xBB; return true;
                case '+': vk = 0xBB; shift = true; return true;
                case '[': vk = 0xDB; return true;
                case '{': vk = 0xDB; shift = true; return true;
                case ']': vk = 0xDD; return true;
                case '}': vk = 0xDD; shift = true; return true;
                case '\\': vk = 0xDC; return true;
                case '|': vk = 0xDC; shift = true; return true;
                case ';': vk = 0xBA; return true;
                case ':': vk = 0xBA; shift = true; return true;
                case '\'': vk = 0xDE; return true;
                case '"': vk = 0xDE; shift = true; return true;
                case ',': vk = 0xBC; return true;
                case '<': vk = 0xBC; shift = true; return true;
                case '.': vk = 0xBE; return true;
                case '>': vk = 0xBE; shift = true; return true;
                case '/': vk = 0xBF; return true;
                case '?': vk = 0xBF; shift = true; return true;
                case '!': vk = 0x31; shift = true; return true;
                case '@': vk = 0x32; shift = true; return true;
                case '#': vk = 0x33; shift = true; return true;
                case '$': vk = 0x34; shift = true; return true;
                case '%': vk = 0x35; shift = true; return true;
                case '^': vk = 0x36; shift = true; return true;
                case '&': vk = 0x37; shift = true; return true;
                case '*': vk = 0x38; shift = true; return true;
                case '(': vk = 0x39; shift = true; return true;
                case ')': vk = 0x30; shift = true; return true;
            }
            vk = 0;
            return false;
        }

        private void HandleLaunch(HttpListenerContext ctx)
        {
            var p = ReadJson(ctx);
            string path = GetStr(p, "path", "");
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var pr = System.Diagnostics.Process.Start(path);
                if (pr != null) pr.Dispose();
            }
            catch { }
        }

        private static Dictionary<string, object> ReadJson(HttpListenerContext ctx)
        {
            var d = new Dictionary<string, object>();
            try
            {
                using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                {
                    string body = r.ReadToEnd();
                    if (string.IsNullOrEmpty(body)) return d;
                    // 简易 JSON 解析：{"k":"v","k2":123}
                    int i = 0;
                    while (i < body.Length)
                    {
                        int ks = body.IndexOf('"', i);
                        if (ks < 0) break;
                        int ke = body.IndexOf('"', ks + 1);
                        if (ke < 0) break;
                        string k = body.Substring(ks + 1, ke - ks - 1);
                        int vs = body.IndexOf(':', ke);
                        if (vs < 0) break;
                        vs++;
                        while (vs < body.Length && (body[vs] == ' ' || body[vs] == '\t' || body[vs] == '\r' || body[vs] == '\n')) vs++;
                        if (vs >= body.Length) break;
                        string v;
                        if (body[vs] == '"')
                        {
                            int ve = body.IndexOf('"', vs + 1);
                            if (ve < 0) break;
                            v = body.Substring(vs + 1, ve - vs - 1);
                            i = ve + 1;
                        }
                        else
                        {
                            int ve = body.IndexOfAny(new char[] { ',', '}' }, vs);
                            if (ve < 0) ve = body.Length;
                            v = body.Substring(vs, ve - vs).Trim();
                            i = ve;
                        }
                        d[k] = v;
                    }
                }
            }
            catch { }
            return d;
        }

        private static string GetStr(Dictionary<string, object> d, string k, string def)
        {
            object o;
            if (d.TryGetValue(k, out o) && o != null) return o.ToString();
            return def;
        }

        private static int GetInt(Dictionary<string, object> d, string k, int def)
        {
            int v;
            if (int.TryParse(GetStr(d, k, ""), out v)) return v;
            return def;
        }

        /// <summary>JSON 字符串转义</summary>
        private static string EscJson(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        /// <summary>远程文件：目录列表</summary>
        private void HandleFiles(HttpListenerContext ctx)
        {
            try
            {
                string p = ctx.Request.QueryString["path"];
                if (string.IsNullOrEmpty(p)) p = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string dir;
                try { dir = Path.GetFullPath(p); }
                catch { WriteJson(ctx, "{\"ok\":false,\"msg\":\"bad path\"}"); return; }
                if (!Directory.Exists(dir)) { WriteJson(ctx, "{\"ok\":false,\"msg\":\"no such dir\"}"); return; }

                var sb = new StringBuilder();
                sb.Append("{\"ok\":true,\"path\":\"").Append(EscJson(dir)).Append("\",\"dirs\":[");
                bool first = true;
                foreach (string d in Directory.GetDirectories(dir))
                {
                    if (!first) sb.Append(",");
                    first = false;
                    sb.Append("{\"n\":\"").Append(EscJson(Path.GetFileName(d))).Append("\"}");
                }
                sb.Append("],\"files\":[");
                first = true;
                foreach (string f in Directory.GetFiles(dir))
                {
                    if (!first) sb.Append(",");
                    first = false;
                    var fi = new FileInfo(f);
                    sb.Append("{\"n\":\"").Append(EscJson(fi.Name)).Append("\",\"s\":").Append(fi.Length)
                      .Append(",\"t\":\"").Append(fi.LastWriteTime.ToString("MM-dd HH:mm")).Append("\"}");
                }
                sb.Append("]}");
                WriteJson(ctx, sb.ToString());
            }
            catch (Exception ex)
            {
                WriteJson(ctx, "{\"ok\":false,\"msg\":\"" + EscJson(ex.Message) + "\"}");
            }
        }

        /// <summary>远程文件：下载（禁止目录，避免读大目录卡死）</summary>
        private void HandleDownload(HttpListenerContext ctx)
        {
            try
            {
                string p = ctx.Request.QueryString["path"];
                if (string.IsNullOrEmpty(p) || !File.Exists(p))
                {
                    ctx.Response.StatusCode = 404;
                    WriteJson(ctx, "{\"ok\":false,\"msg\":\"no file\"}");
                    return;
                }
                string name = Path.GetFileName(p);
                ctx.Response.ContentType = "application/octet-stream";
                ctx.Response.AddHeader("Content-Disposition", "attachment; filename*=UTF-8''" + Uri.EscapeDataString(name));
                using (FileStream fs = File.OpenRead(p))
                {
                    fs.CopyTo(ctx.Response.OutputStream);
                }
                // 响应统一由外层 Handle 关闭，这里不重复 Close
            }
            catch { try { ctx.Response.Close(); } catch { } }
        }

        /// <summary>远程文件：上传（raw body 写入，文件名由参数指定）</summary>
        private void HandleUpload(HttpListenerContext ctx)
        {
            try
            {
                string dir = ctx.Request.QueryString["path"];
                string name = ctx.Request.QueryString["name"];
                if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name))
                {
                    ctx.Response.StatusCode = 400;
                    WriteJson(ctx, "{\"ok\":false,\"msg\":\"params\"}");
                    return;
                }
                string full = Path.Combine(Path.GetFullPath(dir), Path.GetFileName(name));
                using (FileStream fs = File.Create(full))
                {
                    var buf = new byte[65536];
                    var st = ctx.Request.InputStream;
                    int n;
                    while ((n = st.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                }
            }
            catch { }
        }

        private void RollDay()
        {
            if (DateTime.Today != _todayDate)
            {
                _todayDate = DateTime.Today;
                _today.Clear();
            }
        }

        public StatsData Stats
        {
            get
            {
                var sb = new StringBuilder();
                string[] arr = _recent.ToArray();
                for (int i = arr.Length - 1; i >= 0 && i >= arr.Length - 8; i--)
                    sb.AppendLine(arr[i]);
                var d = new StatsData();
                d.Current = _active;
                d.Today = _today.Count;
                d.Total = _total;
                d.RecentText = sb.ToString();
                return d;
            }
        }

        private string BuildHomePage()
        {
            return @"<!DOCTYPE html>
<html lang=""zh-CN"">
<head>
<meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<title>远程助手 Win 端 · 连接状态</title>
<style>
*{margin:0;padding:0;box-sizing:border-box}
body{font-family:'Segoe UI','PingFang SC','Microsoft YaHei',sans-serif;background:linear-gradient(160deg,#0B0F14,#101B2E);color:#E5E7EB;display:flex;min-height:100vh;align-items:center;justify-content:center;padding:16px}
.card{background:rgba(15,23,42,.9);border:1px solid rgba(148,163,184,.16);border-radius:20px;box-shadow:0 10px 34px rgba(0,0,0,.5);padding:30px 32px;width:100%;max-width:440px;backdrop-filter:blur(14px)}
h1{font-size:20px;color:#93C5FD;margin-bottom:18px}
.row{display:flex;justify-content:space-between;padding:11px 0;border-bottom:1px solid rgba(148,163,184,.12);font-size:14px}
.row span{color:#64748B}
.row b{color:#F1F5F9}
.big{font-size:28px;font-weight:700;color:#60A5FA}
.note{margin-top:16px;font-size:12px;color:#64748B;line-height:1.6}
.ctrl{margin-top:22px;display:block;text-align:center;background:linear-gradient(135deg,#3B82F6,#6366F1);color:#fff;text-decoration:none;font-size:15px;font-weight:700;padding:14px 0;border-radius:14px;box-shadow:0 6px 20px rgba(59,130,246,.4)}
</style>
</head>
<body>
<div class=""card"">
<h1>远程助手 Win 端 · 连接状态</h1>
<div class=""row""><span>电脑内网IP</span><b id=""ip"">-</b></div>
<div class=""row""><span>外网IP</span><b id=""ex"">-</b></div>
<div class=""row""><span>当前连接数</span><b class=""big"" id=""cur"">0</b></div>
<div class=""row""><span>今日连接次数</span><b id=""today"">0</b></div>
<div class=""row""><span>累计连接次数</span><b id=""total"">0</b></div>
<a class=""ctrl"" href=""/remote"">进入控制台 · 控制电脑</a>
<p class=""note"">此页面由电脑上的「远程助手 Win 端」程序提供。数据每 3 秒自动刷新。点上面的按钮直接进控制台。</p>
</div>
<script>
function load(){
  fetch('/api/conn').then(function(r){return r.json()}).then(function(d){
    document.getElementById('ip').textContent=d.internalIp||'-';
    document.getElementById('ex').textContent=d.externalIp||'获取失败（需联网）';
    document.getElementById('cur').textContent=d.current;
    document.getElementById('today').textContent=d.today;
    document.getElementById('total').textContent=d.total;
  }).catch(function(){});
}
load();setInterval(load,3000);
</script>
</body>
</html>";
        }

        private string BuildRemotePage()
        {
            return @"<!DOCTYPE html>
<html lang=""zh-CN"">
<head>
<meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no"">
<title>远程助手 · 控制台</title>
<style>
*{margin:0;padding:0;box-sizing:border-box;-webkit-tap-highlight-color:transparent}
body{font-family:'Segoe UI','PingFang SC','Microsoft YaHei',sans-serif;background:#0B0F14;color:#E5E7EB;height:100vh;display:flex;flex-direction:column;overflow:hidden}
.vw{flex:1;position:relative;background:#000;overflow:hidden;touch-action:none;cursor:none}
#view{position:absolute;left:0;top:0;width:100%;height:100%;transform-origin:0 0;will-change:transform;cursor:none;transition:height .18s ease}
body.kbopen #view{height:calc(100% - var(--kbh,300px))}
#view img{width:100%;height:100%;object-fit:contain;display:block;user-select:none;-webkit-user-select:none;cursor:none}
.vcursor{position:absolute;z-index:15;width:28px;height:28px;pointer-events:none;transform:translate(-14px,-14px);filter:drop-shadow(0 2px 6px rgba(0,0,0,.55))}
.vcursor svg{width:100%;height:100%;display:block}
/* 顶部状态胶囊（已按用户要求隐藏，不再显示） */
.topbar{display:none}
.topbar .dot{width:7px;height:7px;border-radius:50%;background:#34D399;box-shadow:0 0 6px #34D399}
.topbar b{color:#0078D4;font-size:13px}
.topbar .fs{margin-left:6px;padding:2px 10px;border-radius:999px;background:#0078D4;color:#fff;font-size:12px;cursor:pointer}
/* 右侧竖排工具栏（默认隐藏，点右边缘“≡”展开） */
.side{position:absolute;right:10px;top:50%;transform:translateY(-50%) translateX(135%);z-index:25;background:linear-gradient(180deg,rgba(30,41,59,.93),rgba(15,23,42,.95));backdrop-filter:blur(20px);-webkit-backdrop-filter:blur(20px);border:1px solid rgba(148,163,184,.14);border-radius:24px;padding:10px;box-shadow:0 20px 50px rgba(0,0,0,.62),inset 0 1px 0 rgba(255,255,255,.07);display:flex;flex-direction:column;gap:10px;transition:transform .2s cubic-bezier(.4,0,.2,1)}
.side.open{transform:translateY(-50%) translateX(0)}
/* 右边缘展开按钮（渐变胶囊） */
.sidebtn{position:absolute;right:10px;top:50%;transform:translateY(-50%);z-index:26;width:34px;height:34px;border-radius:50%;background:linear-gradient(150deg,rgba(59,130,246,.95),rgba(99,102,241,.95));color:#fff;font-size:14px;font-weight:700;display:flex;align-items:center;justify-content:center;cursor:pointer;box-shadow:0 4px 14px rgba(59,130,246,.4),inset 0 1px 0 rgba(255,255,255,.28);transition:right .18s,transform .14s,box-shadow .14s}
.sidebtn:active{transform:translateY(-50%) scale(.94);box-shadow:0 3px 12px rgba(59,130,246,.55)}
.sidebtn.open{right:86px}
.side .grp{display:flex;flex-direction:column;gap:8px}
.side .grp + .grp{padding-top:10px;border-top:1px solid rgba(148,163,184,.12)}
.side button{position:relative;width:58px;padding:10px 2px 8px;border-radius:16px;background:rgba(255,255,255,.045);border:1px solid rgba(148,163,184,.1);font-size:10.5px;letter-spacing:.2px;color:#CBD5E1;display:flex;flex-direction:column;align-items:center;gap:5px;transition:transform .13s,background .13s,color .13s,box-shadow .13s,border-color .13s}
.side button svg{width:21px;height:21px;stroke:currentColor;fill:none;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round;display:block}
.side button:active{transform:scale(.93)}
.side button.on{background:linear-gradient(160deg,#3B82F6,#6366F1);border-color:transparent;color:#fff;box-shadow:0 10px 24px rgba(59,130,246,.5),inset 0 1px 0 rgba(255,255,255,.28)}
/* 键盘面板（底部弹出，深色毛玻璃） */
.kbd{display:none;position:absolute;left:10px;right:74px;bottom:12px;z-index:30;background:rgba(15,23,42,.9);backdrop-filter:blur(18px);-webkit-backdrop-filter:blur(18px);border:1px solid rgba(148,163,184,.16);border-radius:16px;padding:9px;box-shadow:0 12px 40px rgba(0,0,0,.55);gap:6px}
.kbd.show{display:block}
.ptop{display:flex;align-items:center;justify-content:space-between;margin-bottom:7px}
.ptop b{font-size:12px;color:#F1F5F9}
.ptop span{background:rgba(255,255,255,.08);border:1px solid rgba(148,163,184,.22);border-radius:8px;padding:5px 12px;font-size:11px;color:#93C5FD;cursor:pointer;font-weight:600;transition:background .12s}
.ptop span:active{background:rgba(59,130,246,.32)}
.kbd .keys{display:flex;gap:6px;flex-wrap:wrap}
.kbd .keys button{background:rgba(255,255,255,.08);color:#E2E8F0;border:1px solid rgba(148,163,184,.18);border-radius:10px;padding:9px 10px;font-size:12px;flex:1;min-width:52px;transition:background .12s}
.kbd .keys button:active{background:rgba(59,130,246,.38);color:#fff}
/* 完整键盘（仿系统屏幕键盘，深色） */
.kbd .fullkb{margin-top:0;display:flex;flex-direction:column;gap:3px}
.kbd .kbrow{display:flex;gap:3px}
.kbd .kbk{flex:1;min-width:0;background:rgba(255,255,255,.08);color:#E2E8F0;border:1px solid rgba(148,163,184,.16);border-radius:6px;padding:6px 0;font-size:10px;line-height:1;overflow:hidden;transition:background .1s}
.kbd .kbk:active{background:rgba(59,130,246,.42);color:#fff}
.kbd .kbk.mod{background:rgba(59,130,246,.16);color:#93C5FD;border-color:rgba(59,130,246,.32)}
.kbd .kbk.mod.on{background:linear-gradient(135deg,#3B82F6,#6366F1);color:#fff;border-color:transparent;box-shadow:0 2px 10px rgba(59,130,246,.45)}
.kbd .kbk.space{flex:5}
/* 程序面板（深色） */
.launch{display:none;position:absolute;left:10px;right:74px;bottom:12px;background:rgba(15,23,42,.88);border:1px solid rgba(148,163,184,.16);border-radius:20px;padding:14px;z-index:30;box-shadow:0 12px 40px rgba(0,0,0,.55);gap:8px;flex-wrap:wrap;backdrop-filter:blur(18px);-webkit-backdrop-filter:blur(18px)}
.launch.show{display:flex}
.launch button{background:rgba(255,255,255,.08);color:#E2E8F0;border:1px solid rgba(148,163,184,.18);border-radius:11px;padding:12px 14px;font-size:13px;flex:1;min-width:86px;transition:background .12s}
.launch button:active{background:rgba(59,130,246,.38);color:#fff}
.launch input{width:100%;padding:11px;border-radius:11px;border:1px solid rgba(148,163,184,.24);font-size:14px;background:rgba(255,255,255,.07);color:#F1F5F9;margin-top:9px;outline:none}
.launch input::placeholder{color:#64748B}
/* 文件面板（深色） */
.files{display:none;position:absolute;left:10px;right:74px;bottom:12px;background:rgba(15,23,42,.9);border:1px solid rgba(148,163,184,.16);border-radius:20px;padding:14px;z-index:30;box-shadow:0 12px 40px rgba(0,0,0,.55);flex-direction:column;gap:8px;max-height:64%;overflow:hidden;backdrop-filter:blur(18px);-webkit-backdrop-filter:blur(18px)}
.files.show{display:flex}
.files .frow{display:flex;gap:6px;align-items:center}
.files .frow input[type=text]{flex:1;min-width:0;padding:10px;border-radius:10px;border:1px solid rgba(148,163,184,.24);font-size:13px;background:rgba(255,255,255,.07);color:#F1F5F9;outline:none}
.files .fbtn{background:linear-gradient(135deg,#3B82F6,#6366F1);color:#fff;border:none;border-radius:10px;padding:0 17px;font-size:13px;font-weight:700;cursor:pointer;box-shadow:0 3px 12px rgba(59,130,246,.35)}
.files .fbtn2{background:rgba(255,255,255,.08);color:#CBD5E1;border:1px solid rgba(148,163,184,.2);border-radius:10px;padding:0 14px;font-size:12px;cursor:pointer}
.files .flist{overflow-y:auto;border:1px solid rgba(148,163,184,.16);border-radius:11px;background:rgba(255,255,255,.04);flex:1;min-height:150px}
.files .it{display:flex;align-items:center;gap:8px;padding:9px 11px;border-bottom:1px solid rgba(148,163,184,.1);font-size:13px;color:#E2E8F0;cursor:pointer}
.files .it:last-child{border-bottom:none}
.files .it:active{background:rgba(59,130,246,.2)}
.files .it .ic{font-size:16px;flex:none}
.files .it .nm{flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.files .it .sz{color:#64748B;font-size:11px;flex:none}
.files .empty{text-align:center;color:#64748B;font-size:13px;padding:26px 0}
/* 横屏（全屏）时：菜单按钮在左下角，工具栏贴左侧向上展开 */
@media (orientation:landscape){
  .side{right:auto;left:8px;top:auto;bottom:8px;transform:translateY(0) translateX(-160%);padding:8px;border-radius:18px;gap:7px;max-height:calc(100% - 16px);overflow:auto}
  .side.open{transform:translateY(0) translateX(0)}
  .side .grp{gap:7px}
  .side .grp + .grp{padding-top:7px;border-top:1px solid rgba(148,163,184,.12)}
  .side button{width:50px;padding:8px 2px 6px;font-size:10px;gap:4px}
  .side button svg{width:19px;height:19px}
  .sidebtn{top:auto;bottom:10px;left:10px;right:auto;transform:translateY(0);width:32px;height:32px;font-size:13px;border-radius:50%}
  .sidebtn:active{transform:scale(.94)}
  .sidebtn.open{left:84px;right:auto}
  .kbd{right:12px;bottom:10px}
}
/* toast / 诊断（深色风格） */
.toast{position:absolute;top:52px;left:50%;transform:translateX(-50%);background:rgba(30,41,59,.92);border:1px solid rgba(148,163,184,.2);color:#F1F5F9;padding:9px 18px;border-radius:999px;font-size:13px;z-index:40;display:none;white-space:nowrap;box-shadow:0 6px 22px rgba(0,0,0,.4);backdrop-filter:blur(10px)}
#boot{position:fixed;inset:0;z-index:9999;background:#0B0F14;color:#94A3B8;display:flex;align-items:center;justify-content:center;flex-direction:column;gap:12px;font-size:16px;text-align:center;padding:20px}
#boot span{font-size:13px;color:#64748B;line-height:1.8}
.diag{display:none;position:absolute;top:10px;left:50%;transform:translateX(-50%);background:rgba(30,41,59,.9);border:1px solid rgba(251,191,36,.35);color:#FBBF24;font-size:11px;padding:7px 13px;border-radius:10px;z-index:45;max-width:92%;word-break:break-all;box-shadow:0 2px 10px rgba(0,0,0,.3)}
.offline{position:fixed;inset:0;z-index:9998;background:rgba(11,15,20,.92);display:flex;align-items:center;justify-content:center;flex-direction:column;gap:14px;padding:24px;text-align:center}
.offline.hide{display:none}
.offline .oic{font-size:40px}
.offline .ot{font-size:18px;font-weight:700;color:#E5E7EB}
.offline .om{font-size:13px;color:#94A3B8;line-height:1.7;max-width:300px}
.offline .obtn{background:linear-gradient(135deg,#3B82F6,#6366F1);color:#fff;border:none;font-size:15px;font-weight:700;padding:12px 30px;border-radius:12px}
</style>
</head>
<body>
<div class=""vw"" id=""scr"">
  <div id=""view"">
    <img id=""screen"" alt=""screen"">
  </div>
  <div class=""vcursor"" id=""vcursor""><svg viewBox=""0 0 24 24"" fill=""none""><circle cx=""12"" cy=""12"" r=""9"" fill=""rgba(59,130,246,.28)"" stroke=""#3B82F6"" stroke-width=""2.5""/><circle cx=""12"" cy=""12"" r=""2.4"" fill=""#3B82F6""/></svg></div>
  <div class=""sidebtn"" id=""bSide"">≡</div>
  <div class=""side"" id=""side"">
    <div class=""grp"">
      <button id=""bKbd""><svg viewBox=""0 0 24 24""><rect x=""2"" y=""6"" width=""20"" height=""12"" rx=""3""/><path d=""M6 10h.01M10 10h.01M14 10h.01M18 10h.01M7.5 14h9""/></svg>键盘</button>
    </div>
    <div class=""grp"">
      <button id=""bQ0"" class=""on""><svg viewBox=""0 0 24 24""><path d=""M13 2.5L4.5 14H10l-1 7.5L19 10h-5.5l1-7.5z""/></svg>流畅</button>
      <button id=""bQ2""><svg viewBox=""0 0 24 24""><circle cx=""12"" cy=""12"" r=""4""/><path d=""M12 2v2.5M12 19.5V22M2 12h2.5M19.5 12H22M5 5l1.8 1.8M17.2 17.2L19 19M19 5l-1.8 1.8M6.8 17.2L5 19""/></svg>高清</button>
    </div>
    <div class=""grp"">
      <button id=""bFit""><svg viewBox=""0 0 24 24""><path d=""M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5""/></svg>复位</button>
    </div>
  </div>
    <div class=""kbd"" id=""kbd"">
    <div class=""ptop""><b>⌨ 键盘</b><span id=""bCloseKbd"">← 返回</span></div>
    <div class=""fullkb"" id=""fullkb""></div>
  </div>
  <div class=""offline hide"" id=""offline"">
    <div class=""oic"">📡</div>
    <div class=""ot"">连接已断开</div>
    <div class=""om"">电脑可能已关机、休眠或退出了同一 WiFi。请确认电脑开机、程序在运行，且手机和电脑连着同一个路由器后重试。</div>
    <button class=""obtn"" id=""bRetry"">重新连接</button>
  </div>
  <div class=""toast"" id=""toast""></div>
  <div class=""diag"" id=""diag""></div>
</div>
<div id=""boot"">正在加载控制台…<br><span>如果长时间停在这里：①请换用 Edge 或 Chrome 浏览器 ②360/QQ 浏览器请点地址栏右边图标切到「极速模式」 ③或按 Ctrl+F5 强制刷新</span></div>
<script>
/* ---- 兼容层：给旧浏览器补 Promise 和 fetch（基于 XMLHttpRequest，ES5） ---- */
if(!window.Promise){
  window.Promise=(function(){
    function P(fn){
      var state=0, val, cbs=[];
      this.then=function(ok,no){ return new P(function(res,rej){ cbs.push({ok:ok,no:no,res:res,rej:rej}); run(); }); };
      this['catch']=function(no){ return this.then(null,no); };
      function run(){
        if(state===0)return;
        for(var i=0;i<cbs.length;i++){
          var c=cbs[i]; cbs.splice(i,1); i--;
          var f=(state===1)?c.ok:c.no;
          if(typeof f!=='function'){ if(state===1){c.res(val);}else{c.rej(val);} continue; }
          try{ c.res(f(val)); }catch(e){ c.rej(e); }
        }
      }
      function res(x){
        if(state!==0)return;
        if(x && typeof x.then==='function'){ x.then(res, rej); return; }
        state=1; val=x; run();
      }
      function rej(e){ if(state!==0)return; state=2; val=e; run(); }
      try{ fn(res,rej); }catch(e){ rej(e); }
    }
    return P;
  })();
}
if(!window.fetch){
  function FetchResp(x){ this._x=x; this.status=x.status; }
  FetchResp.prototype={
    headers:{ get:function(n){ return this._x.getResponseHeader(n); } },
    text:function(){ var m=this; return new Promise(function(res){ var f=new FileReader(); f.onload=function(){res(f.result);}; f.readAsText(m._x.response); }); },
    json:function(){ var m=this; return new Promise(function(res,rej){ var f=new FileReader(); f.onload=function(){ try{ res(JSON.parse(f.result)); }catch(e){ rej(e); } }; f.onerror=function(){ rej(new Error('read error')); }; f.readAsText(m._x.response); }); },
    blob:function(){ var m=this; return new Promise(function(res){ res(m._x.response); }); }
  };
  window.fetch=function(url,opts){
    opts=opts||{};
    return new Promise(function(res,rej){
      var x=new XMLHttpRequest();
      x.open(opts.method||'GET', url, true);
      try{ x.responseType='blob'; }catch(e){}
      var h=opts.headers||{};
      for(var k in h){ try{ x.setRequestHeader(k,h[k]); }catch(e){} }
      if(opts.method==='POST' && !h['Content-Type']){ try{ x.setRequestHeader('Content-Type','application/x-www-form-urlencoded'); }catch(e){} }
      x.onreadystatechange=function(){
        if(x.readyState===4){
          if(x.status>=200 && x.status<300){ res(new FetchResp(x)); }
          else { rej(new Error('HTTP '+x.status)); }
        }
      };
      x.onerror=function(){ rej(new Error('网络错误')); };
      try{ x.send(opts.body||null); }catch(e){ rej(e); }
    });
  };
}
var authed=false, sw=1920, sh=1080, ox=0, oy=0;
var diag=false, firstSync=true;
var rightTap=false;
var curX=960, curY=540;          // 虚拟鼠标（电脑坐标）
var dispW=0, dispH=0, offX=0, offY=0;
var viewScale=1, viewX=0, viewY=0;   // 画面缩放/平移
var el=function(id){return document.getElementById(id)};

function toast(t){var x=el('toast');x.textContent=t;x.style.display='block';setTimeout(function(){x.style.display='none'},1400);}
function diagMsg(s){el('diag').style.display='block';el('diag').textContent=s;}

function applyView(){
  el('view').style.transform='translate('+viewX+'px,'+viewY+'px) scale('+viewScale+')';
}
function calcDisp(){
  var img=el('screen');
  var r=img.getBoundingClientRect();
  var scale=Math.min(r.width/sw, r.height/sh);
  dispW=sw*scale; dispH=sh*scale;
  offX=(r.width-dispW)/2; offY=(r.height-dispH)/2;
  return r;
}
function showCursor(){
  var r=calcDisp();
  var dx=(curX-ox)/sw*dispW+offX;
  var dy=(curY-oy)/sh*dispH+offY;
  var c=el('vcursor');
  c.style.left=(dx/r.width*100)+'%';
  c.style.top=(dy/r.height*100)+'%';
}
function sendMouse(x,y,action,scroll){
  if(action==='move'){   // 拖动/移动：只保留最新坐标，最短 25ms 发一次，避免请求洪泛卡顿
    mvPending={x:x,y:y};
    if(!mvTimer && !mvBusy) mvTimer=setTimeout(flushMove,25);
    return;
  }
  fetch('/api/mouse',{method:'POST',headers:{'Content-Type':'application/json'},
    body:JSON.stringify({x:x,y:y,action:action,scroll:scroll||0})}).then(function(){poke();}).catch(function(){});
}
var mvPending=null, mvTimer=null, mvBusy=false;
function flushMove(){
  mvTimer=null;
  if(!mvPending)return;
  if(mvBusy){ mvTimer=setTimeout(flushMove,25); return; }
  var p=mvPending; mvPending=null; mvBusy=true;
  fetch('/api/mouse',{method:'POST',headers:{'Content-Type':'application/json'},
    body:JSON.stringify({x:p.x,y:p.y,action:'move',scroll:0})}).then(function(){
      mvBusy=false; if(mvPending && !mvTimer) mvTimer=setTimeout(flushMove,0);
    }).catch(function(){
      mvBusy=false; if(mvPending && !mvTimer) mvTimer=setTimeout(flushMove,0);
    });
}
function sendCombo(c){
  fetch('/api/key',{method:'POST',headers:{'Content-Type':'application/json'},
    body:JSON.stringify({combo:c})}).then(function(){poke();}).catch(function(){});
}
// 绝对换算（getBoundingClientRect 已含缩放平移，自动正确）
function posAt(cx,cy){
  var img=el('screen');
  var r=img.getBoundingClientRect();
  var scale=Math.min(r.width/sw, r.height/sh);
  var dw=sw*scale, dh=sh*scale;
  var oxx=(r.width-dw)/2, oyy=(r.height-dh)/2;
  var px=(cx-r.left-oxx)/dw, py=(cy-r.top-oyy)/dh;
  if(px<0||px>1||py<0||py>1)return null;
  return {x:Math.round(px*sw)+ox, y:Math.round(py*sh)+oy};
}

// ---- 手势：单指（移动光标/拖拽/轻点），双指（缩放/滚动）----
var pressed=false, isDrag=false, moved=0, sx=0, sy=0, downT=0;
var longT=null, longFired=false;
var lastTapT=0, lastTapX=0, lastTapY=0;
var pinch=null;

function down1(x,y){
  if(pressed)return;
  pressed=true; isDrag=false; moved=0; sx=x; sy=y; downT=Date.now(); longFired=false;
  longT=setTimeout(function(){ longT=null; if(pressed && moved<14) longFired=true; },480);
  // 手指落下：鼠标直接移到该点
  var p=posAt(x,y);
  if(p){ curX=p.x; curY=p.y; sendMouse(p.x,p.y,'move',0); showCursor(); }
}
function panView(dx,dy){
  var vw=el('scr').clientWidth, vh=el('scr').clientHeight;
  var mx=vw*(viewScale-1)/2+vw*0.08, my=vh*(viewScale-1)/2+vh*0.08;
  viewX=Math.max(-mx,Math.min(0,viewX+dx));
  viewY=Math.max(-my,Math.min(0,viewY+dy));
  applyView();
}
function move1(x,y){
  if(!pressed)return;
  var dx=x-sx, dy=y-sy;
  sx=x; sy=y;
  moved+=Math.abs(dx)+Math.abs(dy);
  // 放大状态下：单指拖动=平移画面
  if(viewScale>1.02){
    if(moved>6)panView(dx,dy);
    return;
  }
  if(moved>10 && !isDrag){
    if(longT){clearTimeout(longT);longT=null;}
    longFired=false;
    isDrag=true;
    sendMouse(curX-ox,curY-oy,'down',0);
  }
  var p=posAt(x,y);
  if(p){
    curX=p.x; curY=p.y;
    sendMouse(p.x,p.y,'move',0);
    showCursor();
  }
}
function up1(x,y){
  if(!pressed)return;
  if(longT){clearTimeout(longT);longT=null;}
  if(longFired && moved<14){
    var pp=posAt(x,y);
    if(pp)sendMouse(pp.x,pp.y,'right',0);
  } else if(isDrag){
    sendMouse(curX-ox,curY-oy,'up',0);
  } else if(moved<10){
    var now=Date.now();
    var p=posAt(x,y);
    if(p){
      if(now-lastTapT<350 && Math.abs(p.x-lastTapX)<50 && Math.abs(p.y-lastTapY)<50){
        lastTapT=0; sendMouse(p.x,p.y,'dbl',0);
      } else {
        lastTapT=now; lastTapX=p.x; lastTapY=p.y;
        sendMouse(p.x,p.y,rightTap?'right':'click',0);
      }
    }
  }
  pressed=false; isDrag=false; longFired=false; moved=0;
}

var sc=el('scr');
// 面板触摸隔离：点在侧栏/键盘/程序/文件面板（含展开按钮）上时，不当作屏幕操作
function isPanel(t){ return t && t.closest && (t.closest('.side')||t.closest('.sidebtn')||t.closest('.kbd')||t.closest('.launch')||t.closest('.files')||t.closest('.toast')||t.closest('.diag')); }
sc.addEventListener('touchstart',function(e){
  if(!authed)return;
  if(isPanel(e.target))return;
  if(e.touches.length===1){ down1(e.touches[0].clientX, e.touches[0].clientY); }
  else if(e.touches.length===2){
    if(pressed){ if(longT){clearTimeout(longT);longT=null;} if(isDrag)sendMouse(curX-ox,curY-oy,'up',0); pressed=false; isDrag=false; }
    var a=e.touches[0], b=e.touches[1];
    var d=Math.hypot(a.clientX-b.clientX, a.clientY-b.clientY);
    pinch={dist:d, scale:viewScale, midX:(a.clientX+b.clientX)/2, midY:(a.clientY+b.clientY)/2, viewX:viewX, viewY:viewY, mode:'none'};
  }
},{passive:true});
sc.addEventListener('touchmove',function(e){
  if(!authed)return;
  if(isPanel(e.target))return;
  if(e.touches.length===2 && pinch){
    e.preventDefault();
    var a=e.touches[0], b=e.touches[1];
    var d=Math.hypot(a.clientX-b.clientX, a.clientY-b.clientY);
    var midX=(a.clientX+b.clientX)/2, midY=(a.clientY+b.clientY)/2;
    if(pinch.mode==='none'){
      if(Math.abs(d-pinch.dist)>18) pinch.mode='zoom';
      else if(Math.abs(midY-pinch.midY)>18) pinch.mode='scroll';
    }
    if(pinch.mode==='zoom'){
      var ns=Math.max(1, Math.min(4, pinch.scale*d/pinch.dist));
      if(Math.abs(ns-viewScale)>0.01){
        viewScale=ns;
        viewX=pinch.viewX+(midX-pinch.midX);
        viewY=pinch.viewY+(midY-pinch.midY);
        var vw=el('scr').clientWidth, vh=el('scr').clientHeight;
        var mx=vw*(viewScale-1)/2+vw*0.08, my=vh*(viewScale-1)/2+vh*0.08;
        viewX=Math.max(-mx,Math.min(0,viewX));
        viewY=Math.max(-my,Math.min(0,viewY));
        applyView();
      }
    } else if(pinch.mode==='scroll'){
      var dy=midY-pinch.midY;
      if(Math.abs(dy)>25){ sendMouse(0,0,'move',dy>0?-120:120); pinch.midY=midY; }
    }
    return;
  }
  if(e.touches.length!==1 || !pressed)return;
  e.preventDefault();
  move1(e.touches[0].clientX, e.touches[0].clientY);
},{passive:false});
sc.addEventListener('touchend',function(e){
  if(!authed)return;
  if(isPanel(e.target))return;
  if(pinch){
    pinch=null;
    if(pressed){pressed=false; isDrag=false;}
    return;
  }
  if(e.changedTouches.length===1 && e.touches.length===0 && pressed){
    up1(e.changedTouches[0].clientX, e.changedTouches[0].clientY);
  } else {
    if(pressed){ if(longT){clearTimeout(longT);longT=null;} if(isDrag)sendMouse(curX-ox,curY-oy,'up',0); pressed=false; isDrag=false; }
  }
},{passive:true});

// ---- 侧边工具栏 ----
el('bSide').onclick=function(){ var o=el('side').classList.toggle('open'); this.classList.toggle('open',o); };
el('bFit').onclick=function(){viewScale=1;viewX=0;viewY=0;applyView();showCursor();toast('画面已复位');};
/* 键盘：打开时把画面等比让到上半屏，键盘贴在下方不压画面 */
function setKbd(open){
  var k=el('kbd');
  k.classList.toggle('show',open);
  document.body.classList.toggle('kbopen',open);
  if(open){
    var h=k.offsetHeight;
    if(h>40) document.documentElement.style.setProperty('--kbh',(h+16)+'px');
  }
}
el('bKbd').onclick=function(){ setKbd(!el('kbd').classList.contains('show')); };
el('bCloseKbd').onclick=function(){ setKbd(false); };
window.addEventListener('resize',function(){ if(document.body.classList.contains('kbopen')) setKbd(true); });

// ===== 完整键盘（仿系统屏幕键盘：字母/数字/符号/功能键，Shift/Caps/Ctrl/Alt 粘滞） =====
var Q=String.fromCharCode(39), DQ=String.fromCharCode(34);   // 单引号与双引号字符常量（避免转义问题）
var kbDef = [
  ['esc','`','1','2','3','4','5','6','7','8','9','0','-','=','back'],
  ['tab','q','w','e','r','t','y','u','i','o','p','[',']','\\','del'],
  ['caps','a','s','d','f','g','h','j','k','l',';',Q,'enter'],
  ['shift','z','x','c','v','b','n','m',',','.','/','shift'],
  ['ctrl','win','alt','space','alt','ctrl','left','up','down','right']
];
var kbLabel = {esc:'Esc',tab:'Tab',back:'⌫',del:'Del',caps:'Caps',enter:'⏎',shift:'⇧',ctrl:'Ctrl',alt:'Alt',win:'⊞',space:'空格',left:'←',up:'↑',down:'↓',right:'→'};
var shiftOn=false, capsOn=false, ctrlOn=false, altOn=false;
function shiftUp(c){
  var m={'`':'~','1':'!','2':'@','3':'#','4':'$','5':'%','6':'^','7':'&','8':'*','9':'(','0':')','-':'_','=':'+','[':'{',']':'}','\\':'|',';':':',[Q]:DQ,',':'<','.':'>','/':'?'};
  return m[c]||c.toUpperCase();
}
function tapKey(ch,ctrl,alt){
  fetch('/api/key',{method:'POST',headers:{'Content-Type':'application/json'},
    body:JSON.stringify({ch:ch,ctrl:ctrl?1:0,alt:alt?1:0})}).catch(function(){});
}
function kbClick(k){
  if(k==='shift'){ shiftOn=!shiftOn; paintKb(); return; }
  if(k==='caps'){ capsOn=!capsOn; sendKey('','caps'); paintKb(); return; }
  if(k==='ctrl'){ ctrlOn=!ctrlOn; paintKb(); return; }
  if(k==='alt'){ altOn=!altOn; paintKb(); return; }
  if(k==='space'){ tapKey(' ',ctrlOn,altOn); }
  else if(['esc','tab','win','left','up','down','right','back','del','enter'].indexOf(k)>=0){
    sendKey('',k);
  } else {
    var c=k;
    if(shiftOn) c=shiftUp(c);
    else if(capsOn && /^[a-z]$/.test(c)) c=c.toUpperCase();
    tapKey(c,ctrlOn,altOn);
  }
  if(shiftOn){ shiftOn=false; paintKb(); }
  if(ctrlOn){ ctrlOn=false; paintKb(); }
  if(altOn){ altOn=false; paintKb(); }
}
function buildKb(){
  var kb=el('fullkb'), h='';
  kbDef.forEach(function(row){
    h+='<div class=""kbrow"">';
    row.forEach(function(k){
      var cls='kbk'+(('shift caps ctrl alt'.split(' ').indexOf(k)>=0)?' mod':'')+(k==='space'?' space':'');
      h+='<button class=""'+cls+'"" data-k=""'+k+'"">'+(kbLabel[k]||k)+'</button>';
    });
    h+='</div>';
  });
  kb.innerHTML=h;
  kb.querySelectorAll('.kbk').forEach(function(b){
    b.onclick=function(){kbClick(b.getAttribute('data-k'));};
  });
}
function paintKb(){
  var kb=el('fullkb');
  kb.querySelectorAll('.kbk').forEach(function(b){
    var k=b.getAttribute('data-k');
    var on=(k==='shift'&&shiftOn)||(k==='caps'&&capsOn)||(k==='ctrl'&&ctrlOn)||(k==='alt'&&altOn);
    b.classList.toggle('on',on);
  });
}
buildKb();
function sendKey(text,key){
  fetch('/api/key',{method:'POST',headers:{'Content-Type':'application/json'},
    body:JSON.stringify({text:text,key:key||''})}).catch(function(){});
}

// ---- 文件传输界面已移除 ----



/* 统一给同源请求带上 APP 凭证：走请求头，不在 URL 里暴露密钥 */
var __AK='rb-win-app-7f3a9c2e1b4d6085';
var __of=window.fetch;
window.fetch=function(u,o){
  o=o||{};
  if(!o.headers) o.headers={};
  if(!('X-App-Key' in o.headers)){ o.headers['X-App-Key']=__AK; }
  return __of.call(window,u,o);   // 必须传改过的 o，否则单参数 fetch 的头会丢
};

// ---- 断线状态：连续失败判定掉线，弹离线遮罩，不暴露地址/密钥 ----
var offline=false, failStreak=0, FAIL_LIMIT=3, booted=false;
function showOffline(){ if(offline)return; offline=true; el('offline').classList.remove('hide'); }
function hideOffline(){ if(!offline)return; offline=false; failStreak=0; el('offline').classList.add('hide'); }
function markOk(){ failStreak=0; if(offline)hideOffline(); }
function markFail(){ failStreak++; if(failStreak>=FAIL_LIMIT)showOffline(); }

// ---- 启动 ----
function check(){
  fetch('/api/check').then(function(r){return r.json()}).then(function(d){
    if(d.ok){ authed=true; markOk(); if(!booted){ booted=true; start(); } }
    else markFail();
  }).catch(function(){ markFail(); });
}
function start(){
  loadScreen();
}
var scrBusy=false, lastPoke=0, lastSeq=-1, scrTimer=null, scrDelay=40;
var scrMode=0;
/* 画质：流畅/高清两个开关可同时开，至少留一个；两个都开时按实测网速自动选，只提醒不阻拦 */
var qF=true, qH=false, autoUse=0, netLevel=0, nSamp=[], nLastWarn=0, nAutoT=0;
try{
  var _f=localStorage.getItem('qF'), _h=localStorage.getItem('qH');
  if(_f!==null) qF=(_f==='1');
  if(_h!==null) qH=(_h==='1');
  if(!qF && !qH) qF=true;
}catch(e){ qF=true; qH=false; }
scrMode=qH?2:0;
function poke(){   // 操作后立即补一帧（防连发：最短60ms一次）
  var now=Date.now();
  if(now-lastPoke<60)return;
  lastPoke=now;
  loadScreen();
}
function schedule(){ if(scrTimer)clearTimeout(scrTimer); scrTimer=setTimeout(loadScreen, scrDelay); }
function loadScreen(){
  if(scrBusy)return;   // 上一帧没回来就先跳过，不排队堆积
  scrBusy=true;
  var t0=Date.now();
  fetch('/api/screen?q='+scrMode+'&s='+lastSeq+'&_='+t0).then(function(r){
    if(r.status===204){ return null; }   // 画面没变：跳过，省流量也省手机解码
    var sn=parseInt(r.headers.get('X-Seq')||'-1');
    if(sn>=0) lastSeq=sn;
    var swn=parseInt(r.headers.get('X-SW')||'0');
    if(swn>0){
      sw=swn; sh=parseInt(r.headers.get('X-SH')||'1080');
      ox=parseInt(r.headers.get('X-OX')||'0'); oy=parseInt(r.headers.get('X-OY')||'0');
    }
    return r.blob();
  }).then(function(b){
    var cost=Date.now()-t0;
    scrBusy=false; markOk();
    if(b && b.size>0){
      var img=el('screen');
      var nu=URL.createObjectURL(b);
      var old=img._ob;
      img.onload=function(){ if(old){ try{URL.revokeObjectURL(old);}catch(e){} } img.onload=null; };
      img._ob=nu;
      img.src=nu;   // 新图加载完再释放旧图，避免中间闪黑
      if(firstSync){
        firstSync=false;
        curX=ox+sw/2; curY=oy+sh/2;
        sendMouse(curX-ox, curY-oy, 'move', 0);
      }
      showCursor();
      notePerf(cost, b.size);
      scrDelay=Math.max(33, Math.min(120, Math.round(cost*0.8)));   // 网慢自动降频，最低 30fps
    } else {
      scrDelay=70;   // 静止画面：70ms 探一次，够快也不压垮手机
    }
    schedule();
  }).catch(function(){ scrBusy=false; markFail(); scrDelay=250; schedule(); });
}
el('bQ0').onclick=function(){ toggleQual(0); };
el('bQ2').onclick=function(){ toggleQual(2); };
function paintQual(){
  el('bQ0').classList.toggle('on',qF);
  el('bQ2').classList.toggle('on',qH);
}
function saveQual(){
  try{ localStorage.setItem('qF',qF?'1':'0'); localStorage.setItem('qH',qH?'1':'0'); }catch(e){}
}
function toggleQual(which){
  if(which===0){
    if(qF && !qH){ toast('流畅和高清至少开一个'); return; }   // 不允许两个都关
    qF=!qF;
  } else {
    if(qH && !qF){ toast('流畅和高清至少开一个'); return; }
    qH=!qH;
  }
  saveQual(); paintQual(); lastSeq=-1; nSamp=[];
  if(qF && qH){ toast('两档都开：先测一下网速'); probeNet(true); }
  else { scrMode=(qH?2:0); toast(qH?'只用高清':'只用流畅'); loadScreen(); }
}
/* 实测一帧高清的下载耗时与体积，决定双开时默认用哪档 */
function probeNet(notify){
  if(!(qF && qH)) return;
  var t=Date.now();
  fetch('/api/screen?q=2&s=-1&_='+t).then(function(r){
    var ms=Date.now()-t, sz=0;
    try{ sz=parseInt(r.headers.get('Content-Length')||'0',10)||0; }catch(e){}
    return r.blob().then(function(b){ return {ms:ms, size:(sz||b.size||0)}; });
  }).then(function(m){
    var mbps=m.size*8/Math.max(30,m.ms)/1000;
    netLevel=(m.ms<=450 && mbps>=8)?2:0;
    autoUse=netLevel;
    if(notify) toast(netLevel===2?'网速够用：自动用高清':('网速偏慢（约'+mbps.toFixed(1)+'Mbps）：已自动用流畅'));
    applyAuto(true);
  }).catch(function(){
    autoUse=0; netLevel=0;
    if(notify) toast('测速失败：先按流畅用');
    applyAuto(true);
  });
}
function applyAuto(force){
  if(!(qF && qH)) return;
  if(force || scrMode!==autoUse){ scrMode=autoUse; lastSeq=-1; loadScreen(); }
}
/* 用着用着网络跟不上就自动降，好起来再升回去；只提示，不禁止 */
function notePerf(ms,size){
  if(!(qF && qH)) return;
  if(ms>0){ nSamp.push({ms:ms,sz:size||0}); if(nSamp.length>8) nSamp.shift(); }
  if(nSamp.length<5) return;
  var tot=0,i,s=0;
  for(i=0;i<nSamp.length;i++){ tot+=nSamp[i].ms; s+=nSamp[i].sz; }
  var avg=tot/nSamp.length, mbps=s*8/Math.max(50,tot)/1000, now=Date.now();
  if(scrMode===2 && (avg>300 || mbps<6)){
    autoUse=0; netLevel=0; nSamp=[];
    if(now-nLastWarn>20000){ nLastWarn=now; toast('网络跟不上高清，已自动切流畅'); }
    applyAuto(false);
  } else if(scrMode===0 && avg<120 && mbps>10 && now-nAutoT>6000){
    nAutoT=now; autoUse=2; netLevel=2; nSamp=[];
    applyAuto(false);
  }
}
paintQual();
if(qF && qH) probeNet(true);
el('bRetry').onclick=function(){ hideOffline(); check(); };
check();
var _boot=el('boot'); if(_boot){ _boot.style.display='none'; }   // 初始化成功，去掉加载提示
</script>
</body>
</html>";
        }
    }





    /// <summary>Win32 调用</summary>
    internal static class Native
    {
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        public const uint MOUSEEVENTF_WHEEL = 0x0800;

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        public static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("gdi32.dll")]
        public static extern bool SetStretchBltMode(IntPtr hdc, int mode);

        [DllImport("gdi32.dll")]
        public static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr lppt);

        [DllImport("gdi32.dll")]
        public static extern bool StretchBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
                                             IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, int rop);

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int biSize; public int biWidth; public int biHeight;
            public short biPlanes; public short biBitCount; public int biCompression;
            public int biSizeImage; public int biXPelsPerMeter; public int biYPelsPerMeter;
            public int biClrUsed; public int biClrImportant;
        }

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll")]
        public static extern bool BitBlt(IntPtr hdcDest, int x, int y, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, int rop);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, int usage, out IntPtr bits, IntPtr hSection, int offset);

        [StructLayout(LayoutKind.Sequential)]
        public struct AccentPolicy { public int AccentState; public int AccentFlags; public int GradientColor; public int AnimationId; }

        [StructLayout(LayoutKind.Sequential)]
        public struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }

        [DllImport("user32.dll")]
        public static extern bool SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int CX; public int CY; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION { public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat; }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        /// <summary>整窗半透明（桌面会透出来），圆角由 Region 裁掉</summary>
        public static void EnableWindowAlpha(IntPtr hwnd, byte alpha)
        {
            try
            {
                int ex = GetWindowLong(hwnd, -20);                  // GWL_EXSTYLE
                SetWindowLong(hwnd, -20, ex | 0x80000);             // WS_EX_LAYERED
                SetLayeredWindowAttributes(hwnd, 0, alpha, 0x2);    // LWA_ALPHA
            }
            catch { }
        }

        /// <summary>开启窗口毛玻璃虚化（BlurBehind），失败时静默忽略</summary>
        public static void EnableBlurBehind(IntPtr hwnd)
        {
            try
            {
                var accent = new AccentPolicy();
                accent.AccentState = 3;   // ACCENT_ENABLE_BLURBEHIND
                accent.AccentFlags = 2;
                var data = new WindowCompositionAttributeData();
                data.Attribute = 19;      // WCA_ACCENT_POLICY
                data.Data = Marshal.AllocHGlobal(Marshal.SizeOf(accent));
                Marshal.StructureToPtr(accent, data.Data, false);
                data.SizeOfData = Marshal.SizeOf(accent);
                try { SetWindowCompositionAttribute(hwnd, ref data); }
                finally { Marshal.FreeHGlobal(data.Data); }
            }
            catch { }
        }

        public static void MouseEvent(uint flags, int x, int y, int data, int extra)
        {
            mouse_event(flags, x, y, (uint)data, UIntPtr.Zero);
        }

        public static void KeybdEvent(byte vk, byte scan, uint flags, int extra)
        {
            keybd_event(vk, scan, flags, UIntPtr.Zero);
        }

    }
}
