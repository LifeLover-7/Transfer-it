using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Pul;

static class Program
{
    [STAThread]
    static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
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
    const int BufSize = 128 * 1024;

    readonly Label statusLabel = new();
    readonly Label codeLabel = new();
    readonly Label addrLabel = new();
    readonly Button hostBtn = new();
    readonly Button sendBtn = new();
    readonly TextBox ipBox = new();
    readonly Button manualBtn = new();
    readonly FlowLayoutPanel authFlow = new();
    readonly TextBox codeBox = new();
    readonly Button confirmBtn = new();
    readonly Button pickBtn = new();
    readonly TextBox logBox = new();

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
        Text = "پل — انتقال فایل روی وای‌فای";
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = new Font("Segoe UI", 10.5f);
        ClientSize = new Size(640, 640);
        MinimumSize = new Size(600, 560);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(247, 244, 236);
        BuildUi();
        FormClosing += (s, e) => StopAll();
    }

    /* ------------------------------------------------------------------ UI */

    static readonly Color Ink = Color.FromArgb(14, 27, 44);
    static readonly Color Muted = Color.FromArgb(90, 102, 120);
    static readonly Color Paper = Color.FromArgb(247, 244, 236);
    static readonly Color Cobalt = Color.FromArgb(37, 99, 235);

    static Button MakeButton(string text, Color back, Color fore)
    {
        return new Button
        {
            Text = text,
            Height = 48,
            Width = 560,
            FlatStyle = FlatStyle.Flat,
            BackColor = back,
            ForeColor = fore,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 0, 8),
            UseVisualStyleBackColor = false,
        };
    }

    void BuildUi()
    {
        var root = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(18),
            BackColor = Paper,
        };

        root.Controls.Add(new Label
        {
            Text = "پل",
            AutoSize = true,
            Font = new Font("Segoe UI", 22f, FontStyle.Bold),
            ForeColor = Ink,
            Margin = new Padding(0, 0, 0, 2),
        });
        root.Controls.Add(new Label
        {
            Text = "انتقال مستقیم فایل روی وای‌فای یا هات‌اسپات، بدون اینترنت. هر دو دستگاه روی یک شبکه باشند و روی گوشی هم برنامهٔ پل باز باشد.",
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            ForeColor = Muted,
            Margin = new Padding(0, 0, 0, 8),
        });

        statusLabel.Text = "آماده است.";
        statusLabel.AutoSize = true;
        statusLabel.MaximumSize = new Size(560, 0);
        statusLabel.ForeColor = Ink;
        statusLabel.Margin = new Padding(0, 0, 0, 8);
        root.Controls.Add(statusLabel);

        codeLabel.AutoSize = true;
        codeLabel.Font = new Font("Segoe UI", 24f, FontStyle.Bold);
        codeLabel.ForeColor = Cobalt;
        codeLabel.Visible = false;
        codeLabel.Margin = new Padding(0, 0, 0, 8);
        root.Controls.Add(codeLabel);

        addrLabel.AutoSize = true;
        addrLabel.MaximumSize = new Size(560, 0);
        addrLabel.ForeColor = Muted;
        addrLabel.RightToLeft = RightToLeft.No;
        addrLabel.Visible = false;
        addrLabel.Margin = new Padding(0, 0, 0, 8);
        root.Controls.Add(addrLabel);

        hostBtn.Text = "دریافت فایل (نمایش کد امنیتی)";
        hostBtn.BackColor = Cobalt;
        hostBtn.ForeColor = Color.White;
        ApplyButtonStyle(hostBtn);
        hostBtn.Click += async (s, e) => await StartHostingAsync();
        root.Controls.Add(hostBtn);

        sendBtn.Text = "ارسال فایل (پیدا کردن گوشی)";
        sendBtn.BackColor = Color.FromArgb(15, 27, 45);
        sendBtn.ForeColor = Color.White;
        ApplyButtonStyle(sendBtn);
        sendBtn.Click += async (s, e) => await StartSendingAsync();
        root.Controls.Add(sendBtn);

        ipBox.Width = 560;
        ipBox.RightToLeft = RightToLeft.No;
        ipBox.PlaceholderText = "نشانی دستگاه مقابل، مثلاً 192.168.43.1 (اختیاری)";
        ipBox.Margin = new Padding(0, 0, 0, 8);
        root.Controls.Add(ipBox);

        manualBtn.Text = "اتصال با این نشانی";
        manualBtn.BackColor = Color.FromArgb(230, 233, 240);
        manualBtn.ForeColor = Ink;
        ApplyButtonStyle(manualBtn);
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
        root.Controls.Add(manualBtn);

        authFlow.FlowDirection = FlowDirection.LeftToRight;
        authFlow.WrapContents = false;
        authFlow.AutoSize = true;
        authFlow.Visible = false;
        authFlow.Margin = new Padding(0, 0, 0, 8);
        codeBox.Width = 180;
        codeBox.MaxLength = 6;
        codeBox.TextAlign = HorizontalAlignment.Center;
        codeBox.Font = new Font("Segoe UI", 16f);
        codeBox.RightToLeft = RightToLeft.No;
        codeBox.Margin = new Padding(0, 0, 8, 0);
        confirmBtn.Text = "تأیید کد و اتصال";
        confirmBtn.AutoSize = true;
        confirmBtn.Height = 40;
        confirmBtn.BackColor = Cobalt;
        confirmBtn.ForeColor = Color.White;
        confirmBtn.FlatStyle = FlatStyle.Flat;
        confirmBtn.UseVisualStyleBackColor = false;
        confirmBtn.Click += async (s, e) => await SendAuthAsync();
        authFlow.Controls.Add(codeBox);
        authFlow.Controls.Add(confirmBtn);
        root.Controls.Add(authFlow);

        pickBtn.Text = "انتخاب فایل برای ارسال";
        pickBtn.BackColor = Color.FromArgb(163, 230, 53);
        pickBtn.ForeColor = Ink;
        ApplyButtonStyle(pickBtn);
        pickBtn.Visible = false;
        pickBtn.Click += (s, e) => PickFiles();
        root.Controls.Add(pickBtn);

        logBox.Multiline = true;
        logBox.ReadOnly = true;
        logBox.Width = 560;
        logBox.Height = 160;
        logBox.ScrollBars = ScrollBars.Vertical;
        logBox.BackColor = Color.White;
        logBox.ForeColor = Ink;
        logBox.Margin = new Padding(0, 4, 0, 0);
        root.Controls.Add(logBox);

        Controls.Add(root);
    }

    void ApplyButtonStyle(Button b)
    {
        b.Height = 48;
        b.Width = 560;
        b.FlatStyle = FlatStyle.Flat;
        b.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
        b.Cursor = Cursors.Hand;
        b.Margin = new Padding(0, 0, 0, 8);
        b.UseVisualStyleBackColor = false;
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

    static string Fa(string s)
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
        SetStatus(addrs.Count > 0
            ? "منتظر دستگاه دیگر روی وای‌فای… اگر خودکار پیدا نشد، نشانی این رایانه را که پایین نوشته شده روی دستگاه دیگر وارد کن."
            : "منتظر دستگاه دیگر روی وای‌فای… روی گوشی «ارسال فایل» را بزن.");
        Ui(() =>
        {
            codeLabel.Visible = true;
            codeLabel.Text = "کد امنیتی: " + Fa(sessionCode);
            addrLabel.Visible = addrs.Count > 0;
            addrLabel.Text = addrs.Count > 0
                ? "نشانی این رایانه: " + string.Join("  یا  ", addrs)
                : "";
            pickBtn.Visible = false;
            authFlow.Visible = false;
        });
        Log("پورت‌های TCP 47820 و UDP 47821 باز است. اگر ویندوز پنجرهٔ فایروال نشان داد، برای هر دو شبکه Allow را بزن.");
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

    async Task HandleIncomingAsync(TcpClient tcp)
    {
        try
        {
            tcp.NoDelay = true;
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
            tcp.NoDelay = true;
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
            SetStatus("به دستگاه مقابل وصل نشد. مطمئن شو هر دو روی یک وای‌فای هستند، VPN گوشی خاموش است و در ویندوز به Pul اجازهٔ فایروال داده شده.");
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
            codeLabel.Visible = false;
            addrLabel.Visible = false;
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

    async Task<bool> ReceiveFileAsync(NetworkStream s, string name, long size)
    {
        SetStatus("در حال دریافت " + name + "…");
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Pul");
            Directory.CreateDirectory(dir);
            var path = UniquePath(dir, SafeName(name));
            using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufSize, useAsync: true);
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
                    SetStatus("دریافت " + name + ": " + Percent(done, size));
                }
            }
            await fs.FlushAsync();
            Log("ذخیره شد: " + path);
            SetStatus("دریافت شد: " + name);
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
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufSize, useAsync: true);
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
                        SetStatus("ارسال " + name + ": " + Percent(sent, size));
                    }
                }
                await s.FlushAsync();
            }
            finally
            {
                writeLock.Release();
            }
            Log("ارسال شد: " + name);
            SetStatus("ارسال شد: " + name);
        }
        catch (Exception)
        {
            Log("ارسال ناموفق: " + name);
            Disconnect("ارتباط قطع شد.");
        }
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
            codeLabel.Visible = false;
            addrLabel.Visible = false;
            authFlow.Visible = false;
            pickBtn.Visible = false;
        });
    }
}
