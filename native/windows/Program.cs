using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Pol;

static class Program
{
    [STAThread]
    static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        AppSettings.Current = AppSettings.Load();
        Theme.UseDark(AppSettings.Current.Dark); // palette must be chosen before any control is built
        Application.Run(new MainForm());
    }
}

/// <summary>
/// پل (Windows) — direct file transfer over the local Wi-Fi/hotspot, without internet.
/// Protocol (shared with the Android app):
///   UDP 47821:  "PUL1?"  ->  "PUL1!&lt;tcpPort&gt;|&lt;base64(name)&gt;"
///   TCP 47820:  "HELLO &lt;base64(name)&gt;\n"  ->  "CODE\n"
///               "AUTH &lt;6-digit code&gt;\n"   ->  "OK\n" | "NO\n"
///               then, per file, in either direction:  "FILE &lt;size&gt; &lt;base64(name)&gt;\n" + &lt;size&gt; bytes
/// The 6-digit code is shown on the listening device and typed on the connecting device.
/// </summary>
sealed class MainForm : Form
{
    const int TcpPort = 47820;
    const int UdpPort = 47821;
    const string Discover = "PUL1?";
    const string Reply = "PUL1!";
    // 512 KB per read/write keeps the TCP pipe full while the other side is busy with storage.
    const int BufSize = 512 * 1024;

    readonly Label statusLabel = new();
    readonly Label codeLabel = new();
    readonly Label addrLabel = new();
    readonly RoundButton hostBtn = new();
    readonly RoundButton sendBtn = new();
    readonly TextBox ipBox = new();
    readonly RoundButton manualBtn = new();
    readonly FlowLayoutPanel authFlow = new();
    readonly TextBox codeBox = new();
    readonly RoundButton confirmBtn = new();
    readonly RoundButton pickBtn = new();
    readonly TextBox logBox = new();
    readonly PictureBox qrBox = new();
    readonly Label filesTitle = new();
    readonly FlowLayoutPanel fileBar = new();
    readonly RoundButton refreshBtn = new();
    readonly RoundButton openBtn = new();
    readonly RoundButton folderBtn = new();
    readonly RoundButton resendBtn = new();
    readonly RoundButton deleteBtn = new();
    readonly ListView filesView = new();
    readonly ImageList galleryImages = new() { ImageSize = new Size(104, 104), ColorDepth = ColorDepth.Depth32Bit };
    readonly RoundButton viewBtn = new();
    readonly List<PulFile> currentFiles = new();
    readonly PictureBox previewBox = new();
    readonly TextBox previewText = new();
    readonly CardPanel startCard = new();
    readonly CardPanel sessionCard = new();
    readonly CardPanel filesCard = new();
    readonly CardPanel logCard = new();
    readonly FlowLayoutPanel manualRow = new();
    readonly Panel qrRow = new();
    readonly Label logTitle = new();
    FieldBox ipField;
    FieldBox codeField;
    bool suppressPreview;
    bool galleryMode;
    HeaderPanel header;

    sealed class PulFile
    {
        public string Path;
        public string Name;
        public long Size;
        public DateTime Modified;
        public string ImageKey;
    }

    TcpListener listener;
    UdpClient discovery;
    TcpClient client;
    NetworkStream stream;
    volatile bool hosting;
    volatile bool connected;
    volatile string sessionCode;
    readonly SemaphoreSlim writeLock = new(1, 1);
    readonly string deviceName;

    public MainForm()
    {
        deviceName = Environment.MachineName;
        Text = "پُل — انتقال فایل روی وای‌فای";
        RightToLeft = RightToLeft.Yes; // RTL text flow, but the caption buttons stay on the right like every other Windows app
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        Font = new Font("Segoe UI", 10.5f);
        ClientSize = new Size(720, 940);
        MinimumSize = new Size(700, 640);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Paper;
        BuildUi();
        ApplySettings();
        EnableDrop(this);
        RefreshFiles();
        FormClosing += (s, e) => StopAll();
    }

    static AppSettings Settings => AppSettings.Current;

    void ApplySettings()
    {
        logCard.Visible = Settings.ShowLog;
    }

    void OpenSettings()
    {
        using var dlg = new SettingsDialog(Settings);
        dlg.ShowDialog(this);
        if (dlg.RestartRequested)
        {
            Application.Restart();
            Environment.Exit(0);
            return;
        }
        ApplySettings();
        RefreshFiles();
    }

    /* ------------------------------------------------------------------ UI */

    static readonly Color Ink = Theme.Ink;
    static readonly Color Muted = Theme.Muted;
    static readonly Color Paper = Theme.Paper;
    static readonly Color Cobalt = Theme.Cobalt;

    static void StyleBig(RoundButton b, int width, string text, Color fill, Color hover, Color down, Color fore, Color edge = default)
    {
        b.Text = text;
        b.Width = width;
        b.Height = 48;
        b.BackColor = Theme.Surface;
        b.Fill = fill;
        b.FillHover = hover;
        b.FillDown = down;
        b.ForeColor = fore;
        b.Edge = edge;
        b.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        b.Radius = 12;
        b.Margin = new Padding(0, 0, 0, 8);
    }

    static void StyleSmall(RoundButton b, int width, int height, string text, Color fill, Color hover, Color down, Color fore, Color edge = default)
    {
        b.Text = text;
        b.Width = width;
        b.Height = height;
        b.BackColor = Theme.Surface;
        b.Fill = fill;
        b.FillHover = hover;
        b.FillDown = down;
        b.ForeColor = fore;
        b.Edge = edge;
        b.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        b.Radius = 10;
        b.Margin = new Padding(0);
    }

    void CenterQr()
    {
        qrBox.Left = Math.Max(0, (qrRow.ClientSize.Width - qrBox.Width) / 2);
        qrBox.Top = 0;
    }

    void BuildUi()
    {
        var root = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(20, 18, 20, 24),
            BackColor = Paper,
        };

        const int cardW = 620;
        const int innerW = 588;

        header = new HeaderPanel
        {
            Width = cardW,
            Height = 96,
            Title = "پُل",
            Tagline = "انتقال مستقیم فایل روی وای‌فای یا هات‌اسپات، بدون اینترنت. هر دو دستگاه روی یک شبکه باشند و روی گوشی هم برنامهٔ پل باز باشد.",
            Margin = new Padding(0, 0, 0, 6),
        };
        header.MenuClicked += (s, e) => OpenSettings();
        root.Controls.Add(header);

        /* ---------- live status line (plain text, no card) ---------- */
        statusLabel.Text = "آماده است.";
        statusLabel.AutoSize = false;
        statusLabel.Width = cardW - 8;
        statusLabel.Height = 52;
        statusLabel.TextAlign = ContentAlignment.MiddleRight;
        statusLabel.ForeColor = Ink;
        statusLabel.BackColor = Paper;
        statusLabel.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        statusLabel.Margin = new Padding(4, 0, 4, 10);
        root.Controls.Add(statusLabel);

        /* ---------- actions card ---------- */
        startCard.Width = cardW;
        startCard.Padding = new Padding(16, 16, 16, 10);
        startCard.Margin = new Padding(0, 0, 0, 10);
        root.Controls.Add(startCard);

        StyleBig(hostBtn, innerW, "دریافت فایل در این رایانه", Theme.Cobalt, Theme.CobaltHover, Theme.CobaltDown, Color.White);
        hostBtn.Click += async (s, e) => await StartHostingAsync();
        startCard.Controls.Add(hostBtn);

        StyleBig(sendBtn, innerW, "ارسال فایل به دستگاه دیگر", Theme.Chip, Theme.ChipHover, Theme.ChipDown, Ink, Theme.ChipEdge);
        sendBtn.Click += async (s, e) => await StartSendingAsync();
        startCard.Controls.Add(sendBtn);

        manualRow.FlowDirection = FlowDirection.LeftToRight;
        manualRow.WrapContents = false;
        manualRow.AutoSize = true;
        manualRow.BackColor = Theme.Surface;
        manualRow.Margin = new Padding(0, 2, 0, 4);

        ipBox.RightToLeft = RightToLeft.No;
        ipBox.PlaceholderText = "نشانی دستگاه مقابل، مثلاً 192.168.43.1";
        ipField = new FieldBox(ipBox) { Width = 396, Height = 44, Margin = new Padding(0, 0, 8, 0) };
        manualRow.Controls.Add(ipField);

        StyleSmall(manualBtn, 184, 44, "اتصال با این نشانی", Theme.Chip, Theme.ChipHover, Theme.ChipDown, Ink, Theme.ChipEdge);
        manualBtn.Click += async (s, e) =>
        {
            var ip = LatinDigits(ipBox.Text).Trim();
            if (ip.Length == 0)
            {
                SetStatus("اول نشانی IP دستگاه مقابل را وارد کن.");
                return;
            }
            if (!IPAddress.TryParse(ip, out var addr))
            {
                SetStatus("نشانی IP درست نیست.");
                return;
            }
            await ConnectToAsync(new IPEndPoint(addr, TcpPort));
        };
        manualRow.Controls.Add(manualBtn);
        startCard.Controls.Add(manualRow);

        authFlow.FlowDirection = FlowDirection.LeftToRight;
        authFlow.WrapContents = false;
        authFlow.AutoSize = true;
        authFlow.BackColor = Theme.Surface;
        authFlow.Visible = false;
        authFlow.Margin = new Padding(0, 4, 0, 4);
        codeBox.MaxLength = 6;
        codeBox.TextAlign = HorizontalAlignment.Center;
        codeBox.Font = new Font("Segoe UI", 15f, FontStyle.Bold);
        codeBox.RightToLeft = RightToLeft.No;
        codeBox.PlaceholderText = "کد ۶ رقمی";
        codeField = new FieldBox(codeBox) { Width = 190, Height = 46, Margin = new Padding(0, 0, 8, 0) };
        authFlow.Controls.Add(codeField);
        StyleSmall(confirmBtn, 210, 46, "تأیید کد و اتصال", Theme.Cobalt, Theme.CobaltHover, Theme.CobaltDown, Color.White);
        confirmBtn.Click += async (s, e) => await SendAuthAsync();
        authFlow.Controls.Add(confirmBtn);
        startCard.Controls.Add(authFlow);

        StyleBig(pickBtn, innerW, "انتخاب فایل برای ارسال", Theme.Cobalt, Theme.CobaltHover, Theme.CobaltDown, Color.White);
        pickBtn.Visible = false;
        pickBtn.Click += (s, e) => PickFiles();
        startCard.Controls.Add(pickBtn);

        /* ---------- session card: 6-digit code + QR + own address ---------- */
        sessionCard.Width = cardW;
        sessionCard.Padding = new Padding(16, 16, 16, 12);
        sessionCard.Visible = false;
        root.Controls.Add(sessionCard);

        codeLabel.AutoSize = false;
        codeLabel.Width = innerW;
        codeLabel.Height = 54;
        codeLabel.TextAlign = ContentAlignment.MiddleCenter;
        codeLabel.Font = new Font("Segoe UI", 21f, FontStyle.Bold);
        codeLabel.ForeColor = Ink;
        codeLabel.BackColor = Theme.Surface;
        codeLabel.Visible = false;
        codeLabel.Margin = new Padding(0, 0, 0, 6);
        sessionCard.Controls.Add(codeLabel);

        qrRow.Width = innerW;
        qrRow.Height = 216;
        qrRow.BackColor = Theme.Surface;
        qrRow.RightToLeft = RightToLeft.No; // keep the QR centered regardless of RTL mirroring
        qrRow.Visible = false;
        qrRow.Margin = new Padding(0, 0, 0, 6);
        qrBox.Size = new Size(210, 210);
        qrBox.SizeMode = PictureBoxSizeMode.Zoom;
        qrBox.BackColor = Theme.Surface;
        qrBox.Visible = false;
        qrRow.Controls.Add(qrBox);
        qrRow.Resize += (s, e) => CenterQr();
        sessionCard.Controls.Add(qrRow);

        addrLabel.AutoSize = false;
        addrLabel.Width = innerW;
        addrLabel.Height = 28;
        addrLabel.TextAlign = ContentAlignment.MiddleCenter;
        addrLabel.ForeColor = Theme.Muted;
        addrLabel.BackColor = Theme.Surface;
        addrLabel.Visible = false;
        addrLabel.Margin = new Padding(0, 2, 0, 0);
        sessionCard.Controls.Add(addrLabel);

        /* ---------- received files card ---------- */
        filesCard.Width = cardW;
        filesCard.Padding = new Padding(16, 14, 16, 12);
        root.Controls.Add(filesCard);

        filesTitle.AutoSize = false;
        filesTitle.Width = innerW;
        filesTitle.Height = 26;
        filesTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
        filesTitle.ForeColor = Ink;
        filesTitle.BackColor = Theme.Surface;
        filesTitle.TextAlign = ContentAlignment.MiddleRight;
        filesTitle.Margin = new Padding(0, 0, 0, 8);
        filesTitle.Text = "فایل‌های دریافتی";
        filesCard.Controls.Add(filesTitle);

        fileBar.FlowDirection = FlowDirection.LeftToRight;
        fileBar.WrapContents = false;
        fileBar.AutoSize = true;
        fileBar.BackColor = Theme.Surface;
        fileBar.Margin = new Padding(0, 0, 0, 10);
        AddSmall(fileBar, refreshBtn, "تازه‌سازی", 84, () => RefreshFiles());
        AddSmall(fileBar, openBtn, "باز کردن", 78, () => OpenSelected());
        AddSmall(fileBar, folderBtn, "پوشه", 62, () => OpenFolder());
        AddSmall(fileBar, resendBtn, "ارسال دوباره", 98, () => ResendSelected());
        AddSmall(fileBar, deleteBtn, "حذف", 58, () => DeleteSelected(), true);
        AddSmall(fileBar, viewBtn, "گالری", 78, () => ToggleView());
        filesCard.Controls.Add(fileBar);

        filesView.View = View.Details;
        filesView.FullRowSelect = true;
        filesView.HideSelection = false;
        filesView.MultiSelect = true;
        filesView.Width = innerW;
        filesView.Height = 180;
        filesView.BackColor = Theme.Surface;
        filesView.BorderStyle = BorderStyle.None;
        filesView.Font = new Font("Segoe UI", 10f);
        filesView.ForeColor = Ink;
        filesView.LargeImageList = galleryImages;
        filesView.Columns.Add("نام فایل", 300);
        filesView.Columns.Add("حجم", 100, HorizontalAlignment.Center);
        filesView.Columns.Add("تاریخ", 150, HorizontalAlignment.Center);
        filesView.Margin = new Padding(0, 0, 0, 8);
        filesView.SelectedIndexChanged += (s, e) => { if (!suppressPreview) PreviewSelected(); };
        filesView.DoubleClick += (s, e) => OpenSelected();
        filesCard.Controls.Add(filesView);

        previewBox.Size = new Size(innerW, 160);
        previewBox.SizeMode = PictureBoxSizeMode.Zoom;
        previewBox.BackColor = Theme.LogPaper;
        previewBox.BorderStyle = BorderStyle.FixedSingle;
        previewBox.Visible = false;
        previewBox.Margin = new Padding(0, 0, 0, 8);
        filesCard.Controls.Add(previewBox);

        previewText.Multiline = true;
        previewText.ReadOnly = true;
        previewText.ScrollBars = ScrollBars.Vertical;
        previewText.Width = innerW;
        previewText.Height = 110;
        previewText.BackColor = Theme.LogPaper;
        previewText.ForeColor = Ink;
        previewText.BorderStyle = BorderStyle.None;
        previewText.Font = new Font("Consolas", 10f);
        previewText.Visible = false;
        previewText.Margin = new Padding(0, 0, 0, 8);
        filesCard.Controls.Add(previewText);

        /* ---------- log card ---------- */
        logCard.Width = cardW;
        logCard.Padding = new Padding(16, 12, 16, 12);
        root.Controls.Add(logCard);

        logTitle.AutoSize = false;
        logTitle.Width = innerW;
        logTitle.Height = 20;
        logTitle.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        logTitle.ForeColor = Muted;
        logTitle.BackColor = Theme.Surface;
        logTitle.TextAlign = ContentAlignment.MiddleRight;
        logTitle.Margin = new Padding(0, 0, 0, 6);
        logTitle.Text = "گزارش رویدادها";
        logCard.Controls.Add(logTitle);

        logBox.Multiline = true;
        logBox.ReadOnly = true;
        logBox.Width = innerW;
        logBox.Height = 110;
        logBox.ScrollBars = ScrollBars.Vertical;
        logBox.BackColor = Theme.LogPaper;
        logBox.ForeColor = Ink;
        logBox.BorderStyle = BorderStyle.None;
        logBox.Font = new Font("Segoe UI", 9.5f);
        logBox.Margin = new Padding(0, 0, 0, 0);
        logCard.Controls.Add(logBox);

        Controls.Add(root);
    }

    void AddSmall(FlowLayoutPanel bar, RoundButton b, string text, int width, Action onClick, bool danger = false)
    {
        if (danger)
            StyleSmall(b, width, 34, text, Theme.DangerSoft, Theme.DangerHover, Theme.DangerDown, Theme.Danger, Color.Empty);
        else
            StyleSmall(b, width, 34, text, Theme.Chip, Theme.ChipHover, Theme.ChipDown, Theme.Ink, Theme.ChipEdge);
        b.Radius = 11;
        b.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        b.Margin = new Padding(0, 0, 8, 0);
        b.Click += (s, e) => onClick();
        bar.Controls.Add(b);
    }

    void Ui(Action a)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(a); } catch { }
        }
        else
        {
            a();
        }
    }

    void SetStatus(string s) => Ui(() => statusLabel.Text = s);

    void Log(string s) => Ui(() => logBox.AppendText(s + Environment.NewLine));

    /* ------------------------------------------------------------ helpers */

    static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));

    static string Unb64(string s)
    {
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); }
        catch { return "file"; }
    }

    static string LatinDigits(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c >= '\u06F0' && c <= '\u06F9') b.Append((char)('0' + (c - '\u06F0')));
            else if (c >= '\u0660' && c <= '\u0669') b.Append((char)('0' + (c - '\u0660')));
            else b.Append(c);
        }
        return b.ToString();
    }

    internal static string Fa(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var c in s) b.Append(c >= '0' && c <= '9' ? (char)('۰' + (c - '0')) : c);
        return b.ToString();
    }

    static string Percent(long done, long total)
    {
        if (total <= 0) return "۰٪";
        var p = Math.Min(100, done * 100 / total);
        return Fa(p + "٪");
    }

    static string SafeName(string name)
    {
        var n = name;
        foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        n = n.Trim();
        if (n.Length == 0) n = "file";
        return n.Length > 120 ? n.Substring(n.Length - 120) : n;
    }

    static async Task WriteLineAsync(NetworkStream s, string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        await s.WriteAsync(bytes, 0, bytes.Length);
        await s.FlushAsync();
    }

    static async Task<string> ReadLineAsync(NetworkStream s)
    {
        var one = new byte[1];
        using var ms = new MemoryStream();
        while (true)
        {
            int n = await s.ReadAsync(one, 0, 1);
            if (n == 0) return ms.Length == 0 ? null : Encoding.UTF8.GetString(ms.ToArray());
            if (one[0] == (byte)'\n') break;
            if (one[0] != (byte)'\r') ms.WriteByte(one[0]);
            if (ms.Length > 4096) throw new IOException("line too long");
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /* -------------------------------------------------------------- Hosting */

    async Task StartHostingAsync()
    {
        StopAll();
        sessionCode = RandomNumberGenerator.GetInt32(0, 1000000).ToString("000000");
        hosting = true;
        var addrs = LocalIPv4Lines();
        var qrIp = FirstLocalIPv4();
        SetStatus(addrs.Count > 0
            ? "منتظر دستگاه دیگر روی وای‌فای… روی گوشی «اسکن QR» را بزن و دوربین را روبه‌روی کد پایین بگیر؛ یا نشانی/کد را دستی وارد کن."
            : "منتظر دستگاه دیگر روی وای‌فای… روی گوشی «ارسال فایل» را بزن.");
        Ui(() =>
        {
            sessionCard.Visible = true;
            codeLabel.Visible = true;
            codeLabel.Text = "کد امنیتی: " + Fa(sessionCode);
            addrLabel.Visible = addrs.Count > 0;
            addrLabel.Text = addrs.Count > 0
                ? "نشانی این رایانه: " + string.Join("  یا  ", addrs)
                : "";
            var oldQr = qrBox.Image;
            qrBox.Image = qrIp != null ? QrCode.Render("pol://" + qrIp + ":" + TcpPort, 210) : null;
            qrBox.Visible = qrIp != null;
            qrRow.Visible = qrIp != null;
            CenterQr();
            oldQr?.Dispose();
            pickBtn.Visible = false;
            authFlow.Visible = false;
        });
        Log("پورت‌های TCP 47820 و UDP 47821 باز است. اگر ویندوز پنجرهٔ مجوز اتصال نشان داد، برای هر دو شبکه Allow را بزن؛ برای همیشه: منو ← تنظیمات ← رفع هشدار فایروال.");
        _ = Task.Run(UdpResponderAsync);
        _ = Task.Run(TcpServerAsync);
        await Task.CompletedTask;
    }

    async Task UdpResponderAsync()
    {
        UdpClient udp = null;
        try
        {
            udp = new UdpClient();
            udp.EnableBroadcast = true;
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, UdpPort));
            discovery = udp;
            while (hosting)
            {
                UdpReceiveResult res;
                try
                {
                    res = await udp.ReceiveAsync();
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { break; }
                var msg = Encoding.UTF8.GetString(res.Buffer).Trim();
                if (msg == Discover)
                {
                    var reply = Encoding.UTF8.GetBytes(Reply + TcpPort + "|" + B64(deviceName));
                    try { await udp.SendAsync(reply, reply.Length, res.RemoteEndPoint); } catch { }
                }
            }
        }
        catch (Exception)
        {
            if (!hosting) return;
            var ip = FirstLocalIPv4();
            SetStatus(ip != null
                ? "پیدا کردن خودکار ممکن نشد؛ روی دستگاه مقابل «اتصال با این نشانی» را با " + ip + " بزن."
                : "پیدا کردن خودکار ممکن نشد؛ روی دستگاه مقابل نشانی IP این رایانه را وارد کن.");
        }
    }

    async Task TcpServerAsync()
    {
        try
        {
            var l = new TcpListener(IPAddress.Any, TcpPort);
            l.Start();
            listener = l;
            while (hosting)
            {
                TcpClient tcp;
                try { tcp = await l.AcceptTcpClientAsync(); }
                catch { break; }
                _ = Task.Run(() => HandleIncomingAsync(tcp));
            }
        }
        catch (Exception)
        {
            if (hosting) SetStatus("پورت سرور باز نشد. برنامه را ببند و دوباره باز کن.");
        }
    }

    // 1 MB socket buffers + no Nagle delay keep the pipe full on lossy Wi-Fi, even when
    // Windows receive-window auto-tuning is off (some firewalls/VPN filters disable it).
    const int SockBuf = 1024 * 1024;

    static void TuneSocket(TcpClient tcp)
    {
        try
        {
            tcp.NoDelay = true;
            tcp.SendBufferSize = SockBuf;
            tcp.ReceiveBufferSize = SockBuf;
        }
        catch { }
    }

    async Task HandleIncomingAsync(TcpClient tcp)
    {
        try
        {
            TuneSocket(tcp);
            var s = tcp.GetStream();
            var hello = await ReadLineAsync(s);
            if (hello == null || !hello.StartsWith("HELLO ")) { tcp.Close(); return; }
            var peer = Unb64(hello.Substring(6).Trim());
            await WriteLineAsync(s, "CODE");
            var auth = await ReadLineAsync(s);
            if (auth == null || !auth.StartsWith("AUTH ")) { tcp.Close(); return; }
            if (auth.Substring(5).Trim() != sessionCode)
            {
                await WriteLineAsync(s, "NO");
                tcp.Close();
                SetStatus("کد اشتباه بود. گوشی دوباره تلاش کند.");
                return;
            }
            await WriteLineAsync(s, "OK");
            Attach(tcp, s, peer);
        }
        catch (Exception)
        {
            try { tcp.Close(); } catch { }
        }
    }

    /* -------------------------------------------------------------- Sending */

    async Task StartSendingAsync()
    {
        StopAll();
        SetStatus("در حال جستجوی دستگاه روی وای‌فای…");
        var target = await DiscoverAsync();
        if (target == null)
        {
            SetStatus("دستگاهی پیدا نشد. مطمئن شو روی گوشی «دریافت فایل» را زده، هر دو روی یک وای‌فای هستند و VPN گوشی خاموش است؛ یا نشانی IP گوشی را که روی صفحهٔ آن نوشته شده وارد کن.");
            return;
        }
        await ConnectToAsync(target);
    }

    static List<IPAddress> BroadcastTargets()
    {
        var list = new List<IPAddress>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (ua.IPv4Mask == null) continue;
                    var ip = ua.Address.GetAddressBytes();
                    var mask = ua.IPv4Mask.GetAddressBytes();
                    var b = new byte[4];
                    for (int i = 0; i < 4; i++) b[i] = (byte)(ip[i] | ~mask[i]);
                    list.Add(new IPAddress(b));
                }
            }
        }
        catch { }
        list.Add(IPAddress.Broadcast);
        return list;
    }

    // Private IPv4 addresses this PC can be reached on (Wi-Fi / hotspot / Ethernet).
    // Shown while hosting so the other device can type one in when UDP discovery is
    // blocked by the Windows firewall, the router, or client isolation.
    static List<string> LocalIPv4Lines()
    {
        var lines = new List<string>();
        var seen = new HashSet<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var b = ua.Address.GetAddressBytes();
                    bool isPrivate = b[0] == 10
                        || (b[0] == 192 && b[1] == 168)
                        || (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
                    if (!isPrivate) continue;
                    var ip = ua.Address.ToString();
                    if (!seen.Add(ip)) continue;
                    lines.Add(ip + " (" + ni.Name + ")");
                }
            }
        }
        catch { }
        return lines;
    }

    static string FirstLocalIPv4()
    {
        foreach (var line in LocalIPv4Lines())
        {
            int sp = line.IndexOf(' ');
            return sp > 0 ? line.Substring(0, sp) : line;
        }
        return null;
    }

    async Task<IPEndPoint> DiscoverAsync()
    {
        UdpClient udp = null;
        try
        {
            udp = new UdpClient();
            udp.EnableBroadcast = true;
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            var req = Encoding.UTF8.GetBytes(Discover);
            foreach (var b in BroadcastTargets())
            {
                try { await udp.SendAsync(req, req.Length, new IPEndPoint(b, UdpPort)); } catch { }
            }
            var deadline = DateTime.UtcNow.AddSeconds(3.5);
            while (DateTime.UtcNow < deadline)
            {
                var recv = udp.ReceiveAsync();
                var finished = await Task.WhenAny(recv, Task.Delay(deadline - DateTime.UtcNow));
                if (finished != recv)
                {
                    // Let the pending receive finish or be abandoned with the socket.
                    _ = recv.ContinueWith(t => { _ = t.Exception; }, TaskScheduler.Default);
                    break;
                }
                var res = await recv;
                var msg = Encoding.UTF8.GetString(res.Buffer).Trim();
                if (!msg.StartsWith(Reply)) continue;
                var rest = msg.Substring(Reply.Length);
                int port = TcpPort;
                var bar = rest.IndexOf('|');
                if (bar > 0 && int.TryParse(rest.Substring(0, bar).Trim(), out var p)) port = p;
                return new IPEndPoint(res.RemoteEndPoint.Address, port);
            }
        }
        catch { }
        finally
        {
            try { udp?.Dispose(); } catch { }
        }
        return null;
    }

    async Task ConnectToAsync(IPEndPoint target)
    {
        try
        {
            var tcp = new TcpClient();
            using (var cts = new CancellationTokenSource(6000))
            {
                await tcp.ConnectAsync(target.Address, target.Port, cts.Token);
            }
            TuneSocket(tcp);
            var s = tcp.GetStream();
            await WriteLineAsync(s, "HELLO " + B64(deviceName));
            var code = await ReadLineAsync(s);
            if (code == null || !code.StartsWith("CODE"))
            {
                tcp.Close();
                SetStatus("دستگاه مقابل پاسخ نداد.");
                return;
            }
            client = tcp;
            stream = s;
            SetStatus("دستگاه پیدا شد. کدی که روی صفحهٔ گوشی است را وارد کن.");
            Ui(() =>
            {
                authFlow.Visible = true;
                codeBox.Text = "";
                codeBox.Focus();
            });
        }
        catch (Exception)
        {
            SetStatus("به دستگاه مقابل وصل نشد. مطمئن شو هر دو روی یک وای‌فای هستند، VPN گوشی خاموش است و در ویندوز به Pol اجازهٔ فایروال داده شده (تنظیمات ← رفع هشدار فایروال).");
        }
    }

    async Task SendAuthAsync()
    {
        var s = stream;
        if (s == null || client == null) return;
        var code = LatinDigits(codeBox.Text.Trim());
        if (code.Length != 6 || !int.TryParse(code, out _))
        {
            SetStatus("کد ۶ رقمی را وارد کن.");
            return;
        }
        try
        {
            await writeLock.WaitAsync();
            try
            {
                await WriteLineAsync(s, "AUTH " + code);
                var r = await ReadLineAsync(s);
                if (r == null || !r.StartsWith("OK"))
                {
                    DropPending();
                    SetStatus("کد اشتباه بود. دوباره «ارسال فایل» را بزن.");
                    return;
                }
            }
            finally
            {
                writeLock.Release();
            }
            Attach(client, s, "گوشی");
        }
        catch (Exception)
        {
            DropPending();
            SetStatus("ارتباط برقرار نشد. دوباره «ارسال فایل» را بزن.");
        }
    }

    void DropPending()
    {
        try { client?.Close(); } catch { }
        client = null;
        stream = null;
        Ui(() => authFlow.Visible = false);
    }

    /* ----------------------------------------------------------- Connected */

    void Attach(TcpClient tcp, NetworkStream s, string peer)
    {
        hosting = false;
        connected = true;
        client = tcp;
        stream = s;
        sessionCode = null;
        try { listener?.Stop(); } catch { }
        try { discovery?.Dispose(); } catch { }
        listener = null;
        discovery = null;
        Ui(() =>
        {
            sessionCard.Visible = false;
            codeLabel.Visible = false;
            addrLabel.Visible = false;
            qrBox.Visible = false;
            qrRow.Visible = false;
            authFlow.Visible = false;
            pickBtn.Visible = true;
            statusLabel.Text = "وصل شد به " + peer + ". حالا هر دو طرف می‌توانند فایل بفرستند.";
        });
        Log("اتصال امن برقرار شد.");
        _ = Task.Run(() => ReadLoopAsync(s));
    }

    async Task ReadLoopAsync(NetworkStream s)
    {
        try
        {
            while (true)
            {
                var line = await ReadLineAsync(s);
                if (line == null) break;
                if (!line.StartsWith("FILE ")) continue;
                var parts = line.Split(' ');
                if (parts.Length < 3 || !long.TryParse(parts[1], out var size)) break;
                var name = Unb64(parts[2]);
                if (!await ReceiveFileAsync(s, name, size)) break;
            }
        }
        catch (Exception)
        {
        }
        Disconnect("ارتباط قطع شد. برای اتصال دوباره یکی از دکمه‌ها را بزن.");
    }

    static string ReceivedDir => Settings.EffectiveSaveDir;

    async Task<bool> ReceiveFileAsync(NetworkStream s, string name, long size)
    {
        SetStatus("در حال دریافت " + name + "…");
        var sw = Stopwatch.StartNew();
        try
        {
            var dir = ReceivedDir;
            Directory.CreateDirectory(dir);
            var path = UniquePath(dir, SafeName(name));
            using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var buf = new byte[BufSize];
            long left = size, done = 0, last = 0;
            while (left > 0)
            {
                int want = (int)Math.Min(buf.Length, left);
                int r = await s.ReadAsync(buf, 0, want);
                if (r <= 0) throw new IOException("eof");
                await fs.WriteAsync(buf, 0, r);
                left -= r;
                done += r;
                if (done - last >= 4 * 1024 * 1024)
                {
                    last = done;
                    SetStatus("دریافت " + name + ": " + Percent(done, size) + Speed(done, sw.Elapsed));
                }
            }
            await fs.FlushAsync();
            Log("ذخیره شد: " + path + Speed(size, sw.Elapsed));
            SetStatus("دریافت شد: " + name + Speed(size, sw.Elapsed));
            RefreshFiles();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    static string UniquePath(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        if (!File.Exists(path)) return path;
        var baseName = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (int i = 1; ; i++)
        {
            var candidate = Path.Combine(dir, baseName + " (" + i + ")" + ext);
            if (!File.Exists(candidate)) return candidate;
        }
    }

    void PickFiles()
    {
        using var dlg = new OpenFileDialog { Multiselect = true, Title = "فایل‌ها را انتخاب کن" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var files = dlg.FileNames;
        _ = Task.Run(async () =>
        {
            foreach (var f in files) await SendOneAsync(f);
        });
    }

    async Task SendOneAsync(string path)
    {
        var s = stream;
        if (!connected || s == null)
        {
            SetStatus("اول وصل شو، بعد فایل بفرست.");
            return;
        }
        string name = Path.GetFileName(path);
        long size;
        try { size = new FileInfo(path).Length; }
        catch (Exception) { Log("فایل خوانده نشد: " + name); return; }
        try
        {
            var sw = Stopwatch.StartNew();
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            await writeLock.WaitAsync();
            try
            {
                await WriteLineAsync(s, "FILE " + size + " " + B64(name));
                var buf = new byte[BufSize];
                long sent = 0, last = 0;
                while (sent < size)
                {
                    int want = (int)Math.Min(buf.Length, size - sent);
                    int r = await fs.ReadAsync(buf, 0, want);
                    if (r <= 0) break;
                    await s.WriteAsync(buf, 0, r);
                    sent += r;
                    if (sent - last >= 4 * 1024 * 1024 || sent == size)
                    {
                        last = sent;
                        SetStatus("ارسال " + name + ": " + Percent(sent, size) + Speed(sent, sw.Elapsed));
                    }
                }
                await s.FlushAsync();
            }
            finally
            {
                writeLock.Release();
            }
            Log("ارسال شد: " + name + Speed(size, sw.Elapsed));
            SetStatus("ارسال شد: " + name + Speed(size, sw.Elapsed));
        }
        catch (Exception)
        {
            Log("ارسال ناموفق: " + name);
            Disconnect("ارتباط قطع شد.");
        }
    }

    /* ---------------------------------------------------------- File manager */

    static string Speed(long bytes, TimeSpan elapsed)
    {
        if (elapsed.TotalSeconds < 0.25) return "";
        return " (" + Fa((bytes / 1048576.0 / elapsed.TotalSeconds).ToString("0.0")) + " مگابایت/ثانیه)";
    }

    static string FormatSize(long bytes)
    {
        if (bytes < 1024) return Fa(bytes.ToString()) + " بایت";
        if (bytes < 1024 * 1024) return Fa((bytes / 1024.0).ToString("0.#")) + " کیلوبایت";
        if (bytes < 1024L * 1024 * 1024) return Fa((bytes / 1048576.0).ToString("0.#")) + " مگابایت";
        return Fa((bytes / 1073741824.0).ToString("0.##")) + " گیگابایت";
    }

    static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".ico", ".tif", ".tiff" };
    static readonly string[] TextExt = { ".txt", ".md", ".csv", ".log", ".json", ".xml", ".html", ".htm", ".css", ".js", ".ini", ".yml", ".yaml", ".cs", ".java", ".py", ".bat", ".cmd", ".conf", ".srt", ".vtt" };

    static string ThumbKey(PulFile f) => "k" + f.Path.GetHashCode().ToString("x8") + "_" + f.Modified.Ticks.ToString("x");

    void ClearGalleryImages()
    {
        foreach (Image img in galleryImages.Images) img?.Dispose();
        galleryImages.Images.Clear();
    }

    void RefreshFiles()
    {
        // The configured save folder plus the pre-rename Downloads\Pul folder, so older files stay visible.
        var dirs = new List<string>();
        try { dirs.Add(ReceivedDir); } catch { }
        try
        {
            if (!string.Equals(AppSettings.LegacySaveDir, ReceivedDir, StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(AppSettings.LegacySaveDir))
                dirs.Add(AppSettings.LegacySaveDir);
        }
        catch { }

        var list = new List<PulFile>();
        foreach (var d in dirs)
        {
            try
            {
                var dir = new DirectoryInfo(d);
                if (!dir.Exists) continue;
                foreach (var f in dir.GetFiles())
                    list.Add(new PulFile { Path = f.FullName, Name = f.Name, Size = f.Length, Modified = f.LastWriteTime });
            }
            catch { }
        }
        list.Sort((a, b) => b.Modified.CompareTo(a.Modified));

        Ui(() =>
        {
            string selected = null;
            if (filesView.SelectedItems.Count > 0) selected = ((PulFile)filesView.SelectedItems[0].Tag).Path;
            suppressPreview = true;
            filesView.BeginUpdate();
            filesView.Items.Clear();
            ClearGalleryImages();
            currentFiles.Clear();
            foreach (var f in list)
            {
                f.ImageKey = ThumbKey(f);
                currentFiles.Add(f);
                var item = new ListViewItem(f.Name);
                item.SubItems.Add(FormatSize(f.Size));
                item.SubItems.Add(Fa(f.Modified.ToString("yyyy/MM/dd HH:mm")));
                item.Tag = f;
                item.ImageKey = f.ImageKey;
                filesView.Items.Add(item);
            }
            filesView.EndUpdate();
            if (selected != null)
            {
                foreach (ListViewItem it in filesView.Items)
                {
                    if (((PulFile)it.Tag).Path == selected) { it.Selected = true; break; }
                }
            }
            suppressPreview = false;
            filesTitle.Text = list.Count > 0
                ? "فایل‌های دریافتی (" + Fa(list.Count.ToString()) + ")"
                : "هنوز فایلی دریافت نشده است؛ فایل را روی پنجره بکش تا ارسال شود";
            PreviewSelected();
        });
        LoadThumbnails(list);
    }

    // Builds the gallery tiles (real thumbnails for pictures, a labelled file tile otherwise)
    // off the UI thread, then hands each finished bitmap to the image list and its row.
    void LoadThumbnails(List<PulFile> list)
    {
        if (list.Count == 0) return;
        foreach (var f in list)
        {
            var file = f;
            Task.Run(() =>
            {
                Bitmap tile = null;
                try { tile = MakeTile(file.Path, file.Name); } catch { }
                if (tile == null) return;
                Ui(() =>
                {
                    if (IsDisposed || !currentFiles.Contains(file)) { tile.Dispose(); return; }
                    try
                    {
                        if (!galleryImages.Images.ContainsKey(file.ImageKey))
                            galleryImages.Images.Add(file.ImageKey, tile);
                    }
                    catch { tile.Dispose(); }
                });
            });
        }
    }

    static RectangleF FitRect(float w, float h, float maxW, float maxH)
    {
        if (w <= 0 || h <= 0) return new RectangleF(0, 0, maxW, maxH);
        float s = Math.Min(maxW / w, maxH / h);
        float dw = w * s, dh = h * s;
        return new RectangleF((maxW - dw) / 2f, (maxH - dh) / 2f, dw, dh);
    }

    static Bitmap MakeTile(string path, string name)
    {
        const int T = 104;
        var bmp = new Bitmap(T, T);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(Color.Transparent);

        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (Array.IndexOf(ImageExt, ext) >= 0)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var img = Image.FromStream(fs);
                var r = FitRect(img.Width, img.Height, T - 4, T - 4);
                using var attr = new System.Drawing.Imaging.ImageAttributes();
                attr.SetWrapMode(WrapMode.TileFlipXY); // no halos around scaled photos on the tile
                g.DrawImage(img, Rectangle.Round(r), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attr);
                return bmp;
            }
            catch { }
        }

        using (var chip = new SolidBrush(Theme.Chip))
        using (var shape = Theme.RoundRect(new RectangleF(4, 12, T - 8, T - 24), 16))
        using (var edge = new Pen(Theme.ChipEdge, 1f))
        {
            g.FillPath(chip, shape);
            g.DrawPath(edge, shape);
        }
        string label = ext.TrimStart('.').ToUpperInvariant();
        if (label.Length == 0) label = "FILE";
        if (label.Length > 4) label = label.Substring(0, 4);
        using var font = new Font("Segoe UI", 17f, FontStyle.Bold);
        using var brush = new SolidBrush(label == "FILE" ? Theme.Muted : Theme.Cobalt);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(label, font, brush, new RectangleF(4, 12, T - 8, T - 24), sf);
        return bmp;
    }

    void ToggleView()
    {
        galleryMode = !galleryMode;
        suppressPreview = true;
        filesView.View = galleryMode ? View.LargeIcon : View.Details;
        filesView.Height = galleryMode ? 330 : 180;
        viewBtn.Text = galleryMode ? "فهرست" : "گالری";
        suppressPreview = false;
        PreviewSelected();
    }

    void PreviewSelected()
    {
        previewBox.Visible = false;
        previewText.Visible = false;
        if (galleryMode) return; // in gallery mode the large tile is the preview
        if (filesView.SelectedItems.Count == 0) return;
        var f = (PulFile)filesView.SelectedItems[0].Tag;
        string ext = Path.GetExtension(f.Name).ToLowerInvariant();
        if (Array.IndexOf(ImageExt, ext) >= 0 && f.Size < 40L * 1024 * 1024)
        {
            try
            {
                Bitmap img;
                using (var fs = new FileStream(f.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var raw = Image.FromStream(fs))
                    img = new Bitmap(raw);
                previewBox.Image?.Dispose();
                previewBox.Image = img;
                previewBox.Visible = true;
                return;
            }
            catch { }
        }
        if (Array.IndexOf(TextExt, ext) >= 0 && f.Size <= 200 * 1024)
        {
            try
            {
                previewText.Text = File.ReadAllText(f.Path);
                previewText.Visible = true;
                return;
            }
            catch { }
        }
    }

    List<PulFile> SelectedFiles()
    {
        var list = new List<PulFile>();
        foreach (ListViewItem it in filesView.SelectedItems) list.Add((PulFile)it.Tag);
        return list;
    }

    void OpenSelected()
    {
        var files = SelectedFiles();
        if (files.Count == 0) return;
        try
        {
            Process.Start(new ProcessStartInfo(files[0].Path) { UseShellExecute = true });
        }
        catch
        {
            SetStatus("برنامه‌ای برای باز کردن این فایل پیدا نشد.");
        }
    }

    void OpenFolder()
    {
        try
        {
            if (!Directory.Exists(ReceivedDir))
            {
                SetStatus("پوشهٔ دریافت هنوز ساخته نشده است.");
                return;
            }
            var files = SelectedFiles();
            string args = files.Count > 0 ? "/select,\"" + files[0].Path + "\"" : "\"" + ReceivedDir + "\"";
            Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch
        {
            SetStatus("پوشه باز نشد.");
        }
    }

    void ResendSelected()
    {
        var files = SelectedFiles();
        if (files.Count == 0) return;
        if (!connected)
        {
            SetStatus("برای ارسال دوباره، اول با دستگاه مقابل وصل شو.");
            return;
        }
        var paths = files.ConvertAll(f => f.Path);
        _ = Task.Run(async () =>
        {
            foreach (var p in paths) await SendOneAsync(p);
        });
    }

    void DeleteSelected()
    {
        var files = SelectedFiles();
        if (files.Count == 0) return;
        if (Settings.ConfirmDelete)
        {
            var answer = MessageBox.Show(this,
                files.Count == 1 ? "فایل «" + files[0].Name + "» حذف شود؟" : Fa(files.Count.ToString()) + " فایل انتخاب‌شده حذف شوند؟",
                "حذف فایل", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
        }
        foreach (var f in files)
        {
            try { File.Delete(f.Path); }
            catch { Log("حذف نشد: " + f.Name + " (شاید در برنامهٔ دیگری باز است)"); }
        }
        RefreshFiles();
    }

    void EnableDrop(Control c)
    {
        c.AllowDrop = true;
        c.DragEnter += (s, e) =>
        {
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        };
        c.DragDrop += async (s, e) =>
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            if (!connected)
            {
                SetStatus("برای ارسال، اول با دستگاه مقابل وصل شو؛ بعد فایل را روی پنجره بکش.");
                return;
            }
            foreach (var p in paths)
                if (File.Exists(p)) await SendOneAsync(p);
        };
        foreach (Control child in c.Controls) EnableDrop(child);
    }

    /* --------------------------------------------------------------- Common */

    void Disconnect(string message)
    {
        StopAll();
        SetStatus(message);
    }

    void StopAll()
    {
        hosting = false;
        connected = false;
        sessionCode = null;
        try { listener?.Stop(); } catch { }
        try { discovery?.Dispose(); } catch { }
        try { client?.Close(); } catch { }
        try { stream?.Dispose(); } catch { }
        listener = null;
        discovery = null;
        client = null;
        stream = null;
        Ui(() =>
        {
            sessionCard.Visible = false;
            codeLabel.Visible = false;
            addrLabel.Visible = false;
            qrBox.Visible = false;
            qrRow.Visible = false;
            authFlow.Visible = false;
            pickBtn.Visible = false;
        });
    }
}
