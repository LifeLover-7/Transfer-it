package ir.pul.transfer;

import android.app.Activity;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.database.Cursor;
import android.graphics.Color;
import android.graphics.Typeface;
import android.net.ConnectivityManager;
import android.net.LinkAddress;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.provider.MediaStore;
import android.provider.OpenableColumns;
import android.text.InputType;
import android.util.Base64;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.InterfaceAddress;
import java.net.NetworkInterface;
import java.net.ServerSocket;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.security.SecureRandom;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Enumeration;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * پل — انتقال مستقیم فایل روی وای‌فای/هات‌اسپات بدون اینترنت.
 *
 * Protocol (shared with the Windows app):
 *   UDP 47821:  "PUL1?"  ->  "PUL1!<tcpPort>|<base64(name)>"
 *   TCP 47820:  "HELLO <base64(name)>\n"  ->  "CODE\n"
 *               "AUTH <6-digit code>\n"   ->  "OK\n" | "NO\n"
 *               then, per file, in either direction:  "FILE <size> <base64(name)>\n" + <size> bytes
 * The code is shown on the host (listening) device and typed on the other device.
 */
public class MainActivity extends Activity {

    private static final int TCP_PORT = 47820;
    private static final int UDP_PORT = 47821;
    private static final int REQ_PICK = 41;
    private static final String DISCOVER = "PUL1?";
    private static final String REPLY = "PUL1!";

    private final ExecutorService io = Executors.newCachedThreadPool();
    private final SecureRandom rnd = new SecureRandom();
    private final Object writeLock = new Object();

    private volatile boolean hosting = false;
    private volatile boolean connected = false;
    private volatile String sessionCode = null;
    private volatile Socket socket;
    private volatile InputStream in;
    private volatile OutputStream out;
    private volatile ServerSocket server;
    private volatile DatagramSocket discovery;
    private String localName = "گوشی";
    private int fileCounter = 0;

    private TextView statusText;
    private TextView codeText;
    private TextView addrText;
    private TextView logText;
    private EditText ipInput;
    private EditText codeInput;
    private LinearLayout authRow;
    private LinearLayout pickRow;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        if (Build.MODEL != null && Build.MODEL.length() > 0) localName = Build.MODEL;
        buildUi();
        bindWifi(true);
    }

    @Override
    protected void onDestroy() {
        stopAll();
        io.shutdownNow();
        super.onDestroy();
    }

    /* ------------------------------------------------------------------ UI */

    private int dp(int v) {
        return (int) (v * getResources().getDisplayMetrics().density + 0.5f);
    }

    private Button button(String label, int bg, int fg) {
        Button b = new Button(this);
        b.setText(label);
        b.setTextSize(17);
        b.setAllCaps(false);
        b.setTypeface(Typeface.DEFAULT_BOLD);
        b.setTextColor(fg);
        b.setBackgroundColor(bg);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, dp(54));
        lp.topMargin = dp(10);
        b.setLayoutParams(lp);
        return b;
    }

    private void buildUi() {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        root.setPadding(dp(18), dp(24), dp(18), dp(24));
        root.setBackgroundColor(Color.rgb(247, 244, 236));

        TextView title = new TextView(this);
        title.setText("پل");
        title.setTextSize(28);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        title.setTextColor(Color.rgb(14, 27, 44));
        root.addView(title);

        TextView sub = new TextView(this);
        sub.setText("انتقال مستقیم فایل روی وای‌فای یا هات‌اسپات، بدون اینترنت. هر دو دستگاه روی یک شبکه باشند و روی هر دو این برنامه باز باشد.");
        sub.setTextSize(14);
        sub.setTextColor(Color.rgb(90, 102, 120));
        sub.setPadding(0, dp(6), 0, dp(6));
        root.addView(sub);

        statusText = new TextView(this);
        statusText.setText("در حال آماده‌سازی…");
        statusText.setTextSize(15);
        statusText.setTextColor(Color.rgb(14, 27, 44));
        statusText.setPadding(0, dp(10), 0, dp(4));
        root.addView(statusText);

        codeText = new TextView(this);
        codeText.setTextSize(30);
        codeText.setTypeface(Typeface.DEFAULT_BOLD);
        codeText.setTextColor(Color.rgb(37, 99, 235));
        codeText.setGravity(Gravity.CENTER);
        codeText.setPadding(0, dp(8), 0, dp(8));
        codeText.setVisibility(View.GONE);
        root.addView(codeText);

        addrText = new TextView(this);
        addrText.setTextSize(14);
        addrText.setTextColor(Color.rgb(90, 102, 120));
        addrText.setPadding(0, 0, 0, dp(8));
        addrText.setVisibility(View.GONE);
        root.addView(addrText);

        Button hostBtn = button("دریافت فایل (نمایش کد امنیتی)", Color.rgb(37, 99, 235), Color.WHITE);
        hostBtn.setOnClickListener(v -> startHosting());
        root.addView(hostBtn);

        Button sendBtn = button("ارسال فایل (پیدا کردن دستگاه)", Color.rgb(15, 27, 45), Color.WHITE);
        sendBtn.setOnClickListener(v -> startSending());
        root.addView(sendBtn);

        ipInput = new EditText(this);
        ipInput.setHint("نشانی دستگاه مقابل، مثلاً 192.168.43.1 (اختیاری)");
        ipInput.setInputType(InputType.TYPE_CLASS_TEXT);
        ipInput.setTextSize(14);
        ipInput.setLayoutDirection(View.LAYOUT_DIRECTION_LTR);
        root.addView(ipInput);

        Button manualBtn = button("اتصال با این نشانی", Color.rgb(230, 233, 240), Color.rgb(14, 27, 44));
        manualBtn.setOnClickListener(v -> {
            String ip = latinDigits(ipInput.getText().toString()).trim();
            if (ip.length() == 0) {
                setStatus("اول نشانی IP دستگاه مقابل را وارد کن.");
                return;
            }
            io.execute(() -> connectTo(new InetSocketAddress(ip, TCP_PORT)));
        });
        root.addView(manualBtn);

        authRow = new LinearLayout(this);
        authRow.setOrientation(LinearLayout.VERTICAL);
        authRow.setVisibility(View.GONE);
        codeInput = new EditText(this);
        codeInput.setHint("کد ۶ رقمی که روی دستگاه دیگر است");
        codeInput.setInputType(InputType.TYPE_CLASS_NUMBER);
        codeInput.setTextSize(18);
        codeInput.setGravity(Gravity.CENTER);
        authRow.addView(codeInput);
        Button confirmBtn = button("تأیید کد و اتصال", Color.rgb(37, 99, 235), Color.WHITE);
        confirmBtn.setOnClickListener(v -> sendAuth());
        authRow.addView(confirmBtn);
        root.addView(authRow);

        pickRow = new LinearLayout(this);
        pickRow.setVisibility(View.GONE);
        Button pickBtn = button("انتخاب فایل برای ارسال", Color.rgb(163, 230, 53), Color.rgb(14, 27, 44));
        pickBtn.setOnClickListener(v -> pickFiles());
        pickRow.addView(pickBtn);
        root.addView(pickRow);

        logText = new TextView(this);
        logText.setTextSize(13);
        logText.setTextColor(Color.rgb(60, 72, 90));
        logText.setPadding(0, dp(12), 0, 0);
        logText.setVisibility(View.GONE);
        root.addView(logText);

        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(Color.rgb(247, 244, 236));
        scroll.addView(root);
        setContentView(scroll);
    }

    private void setStatus(String s) {
        runOnUiThread(() -> statusText.setText(s));
    }

    private void log(String s) {
        runOnUiThread(() -> {
            logText.setVisibility(View.VISIBLE);
            logText.append(s + "\n");
        });
    }

    private static String fa(String s) {
        StringBuilder b = new StringBuilder(s.length());
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            b.append(c >= '0' && c <= '9' ? (char) ('۰' + (c - '0')) : c);
        }
        return b.toString();
    }

    private static String latinDigits(String s) {
        StringBuilder b = new StringBuilder(s.length());
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            if (c >= '۰' && c <= '۹') c = (char) ('0' + (c - '۰'));
            else if (c >= '٠' && c <= '٩') c = (char) ('0' + (c - '٠'));
            b.append(c);
        }
        return b.toString();
    }

    private static String b64(String s) {
        return Base64.encodeToString(s.getBytes(StandardCharsets.UTF_8), Base64.NO_WRAP);
    }

    private static String unb64(String s) {
        try {
            return new String(Base64.decode(s, Base64.DEFAULT), StandardCharsets.UTF_8);
        } catch (Exception e) {
            return "file";
        }
    }

    private static String percent(long done, long total) {
        if (total <= 0) return "۰٪";
        long p = done * 100 / total;
        if (p > 100) p = 100;
        return p + "٪";
    }

    /* ------------------------------------------------------------ Wi-Fi only */

    @SuppressWarnings("deprecation")
    private boolean bindWifi(boolean announce) {
        try {
            ConnectivityManager cm = (ConnectivityManager) getSystemService(CONNECTIVITY_SERVICE);
            if (cm == null) {
                if (announce) setStatus("سرویس شبکه در دسترس نیست.");
                return false;
            }
            Network wifi = null;
            for (Network n : cm.getAllNetworks()) {
                NetworkCapabilities nc = cm.getNetworkCapabilities(n);
                if (nc != null && nc.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)) {
                    wifi = n;
                    break;
                }
            }
            if (wifi != null) {
                cm.bindProcessToNetwork(wifi);
                if (announce) setStatus("آماده است. اپ فقط از وای‌فای استفاده می‌کند، نه دادهٔ همراه.");
                return true;
            }
            if (announce) setStatus("وای‌فای وصل نیست. هر دو دستگاه را به یک وای‌فای یا هات‌اسپات وصل کن.");
        } catch (Throwable t) {
            if (announce) setStatus("وای‌فای بررسی نشد؛ اگر اتصال برقرار نشد وای‌فای را روشن و اپ را دوباره باز کن.");
        }
        return false;
    }

    /** A VPN on the phone reroutes LAN traffic and is the most common reason nothing connects. */
    @SuppressWarnings("deprecation")
    private boolean vpnActive() {
        try {
            ConnectivityManager cm = (ConnectivityManager) getSystemService(CONNECTIVITY_SERVICE);
            if (cm == null) return false;
            for (Network n : cm.getAllNetworks()) {
                NetworkCapabilities nc = cm.getNetworkCapabilities(n);
                if (nc != null && nc.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) return true;
            }
        } catch (Throwable ignored) { }
        return false;
    }

    /* -------------------------------------------------------------- Hosting */

    /**
     * Private IPv4 addresses of the Wi-Fi network (the one the app is bound to).
     * Shown while hosting so the other device can type one in when UDP discovery is
     * blocked by a firewall, the router, or client isolation.
     */
    private List<String> localIPv4s() {
        List<String> out = new ArrayList<>();
        try {
            ConnectivityManager cm = (ConnectivityManager) getSystemService(CONNECTIVITY_SERVICE);
            if (cm != null) {
                for (Network n : cm.getAllNetworks()) {
                    NetworkCapabilities nc = cm.getNetworkCapabilities(n);
                    if (nc == null || !nc.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)) continue;
                    LinkProperties lp = cm.getLinkProperties(n);
                    if (lp == null) continue;
                    for (LinkAddress la : lp.getLinkAddresses()) {
                        InetAddress a = la.getAddress();
                        if (a instanceof Inet4Address && !a.isLoopbackAddress() && !a.isLinkLocalAddress()) {
                            String ip = a.getHostAddress();
                            if (ip != null && !out.contains(ip)) out.add(ip);
                        }
                    }
                }
            }
        } catch (Throwable ignored) { }
        return out;
    }

    private static String joinOrs(List<String> items) {
        StringBuilder b = new StringBuilder();
        for (String s : items) {
            if (b.length() > 0) b.append(" یا ");
            b.append(s);
        }
        return b.toString();
    }

    private void startHosting() {
        stopAll();
        hosting = true;
        // Re-bind on every attempt: the Wi-Fi network may have changed since the app opened.
        boolean wifi = bindWifi(false);
        boolean vpn = vpnActive();
        sessionCode = String.format(java.util.Locale.US, "%06d", rnd.nextInt(1000000));
        final List<String> addrs = localIPv4s();
        runOnUiThread(() -> {
            codeText.setVisibility(View.VISIBLE);
            codeText.setText("کد امنیتی: " + fa(sessionCode));
            if (addrs.isEmpty()) {
                addrText.setVisibility(View.GONE);
            } else {
                addrText.setVisibility(View.VISIBLE);
                addrText.setText("نشانی این گوشی: " + joinOrs(addrs));
            }
            pickRow.setVisibility(View.GONE);
            authRow.setVisibility(View.GONE);
        });
        if (vpn) {
            setStatus("VPN روی گوشی روشن است و جلوی اتصال روی وای‌فای را می‌گیرد؛ خاموشش کن. برنامه منتظر دستگاه دیگر است…");
        } else if (!wifi) {
            setStatus("وای‌فای وصل نیست؛ گوشی و رایانه را به یک وای‌فای یا هات‌اسپات وصل کن. برنامه منتظر دستگاه دیگر است…");
        } else if (addrs.isEmpty()) {
            setStatus("منتظر دستگاه دیگر روی وای‌فای… روی دستگاه مقابل «ارسال فایل» را بزن.");
        } else {
            setStatus("منتظر دستگاه دیگر روی وای‌فای… اگر خودکار پیدا نشد، نشانی این گوشی را که پایین نوشته شده روی دستگاه مقابل وارد کن.");
        }
        io.execute(this::udpResponder);
        io.execute(this::tcpServer);
    }

    private void udpResponder() {
        DatagramSocket ds = null;
        try {
            ds = new DatagramSocket(null);
            ds.setReuseAddress(true);
            ds.setBroadcast(true);
            ds.bind(new InetSocketAddress(UDP_PORT));
            discovery = ds;
            byte[] buf = new byte[128];
            while (hosting && discovery == ds && !ds.isClosed()) {
                DatagramPacket p = new DatagramPacket(buf, buf.length);
                try {
                    ds.receive(p);
                } catch (SocketTimeoutException e) {
                    continue;
                }
                String msg = new String(p.getData(), 0, p.getLength(), StandardCharsets.UTF_8).trim();
                if (DISCOVER.equals(msg)) {
                    String reply = REPLY + TCP_PORT + "|" + b64(localName);
                    byte[] r = reply.getBytes(StandardCharsets.UTF_8);
                    ds.send(new DatagramPacket(r, r.length, p.getAddress(), p.getPort()));
                }
            }
        } catch (IOException e) {
            if (hosting && discovery == ds) {
                List<String> ips = localIPv4s();
                setStatus(ips.isEmpty()
                        ? "پیدا کردن خودکار ممکن نشد؛ روی دستگاه مقابل نشانی IP این گوشی را وارد کن."
                        : "پیدا کردن خودکار ممکن نشد؛ روی دستگاه مقابل «اتصال با این نشانی» را با " + ips.get(0) + " بزن.");
            }
        }
    }

    private void tcpServer() {
        ServerSocket ss = null;
        try {
            ss = new ServerSocket();
            ss.setReuseAddress(true);
            ss.bind(new InetSocketAddress(TCP_PORT));
            server = ss;
            while (hosting && server == ss) {
                final Socket s;
                try {
                    s = ss.accept();
                } catch (IOException e) {
                    break;
                }
                io.execute(() -> handleIncoming(s));
            }
        } catch (IOException e) {
            if (hosting && server == ss) setStatus("پورت سرور باز نشد. اپ را ببند و دوباره باز کن.");
        }
    }

    private void handleIncoming(Socket s) {
        try {
            s.setTcpNoDelay(true);
            InputStream sin = s.getInputStream();
            OutputStream sout = s.getOutputStream();
            String hello = readLine(sin);
            if (hello == null || !hello.startsWith("HELLO ")) {
                s.close();
                return;
            }
            String peer = unb64(hello.substring(6).trim());
            sout.write("CODE\n".getBytes(StandardCharsets.US_ASCII));
            sout.flush();
            String auth = readLine(sin);
            if (auth == null || !auth.startsWith("AUTH ")) {
                s.close();
                return;
            }
            String given = auth.substring(5).trim();
            if (!given.equals(sessionCode)) {
                sout.write("NO\n".getBytes(StandardCharsets.US_ASCII));
                sout.flush();
                s.close();
                setStatus("کد اشتباه بود. دستگاه دیگر دوباره تلاش کند.");
                return;
            }
            sout.write("OK\n".getBytes(StandardCharsets.US_ASCII));
            sout.flush();
            attach(s, sin, sout, peer);
        } catch (IOException e) {
            try { s.close(); } catch (IOException ignored) { }
        }
    }

    /* -------------------------------------------------------------- Sending */

    private void startSending() {
        stopAll();
        bindWifi(false);
        setStatus("در حال جستجوی دستگاه روی وای‌فای…");
        io.execute(() -> {
            InetSocketAddress target = discover();
            if (target == null) {
                String msg = "دستگاهی پیدا نشد. مطمئن شو روی دستگاه مقابل «دریافت فایل» را زده و هر دو روی یک وای‌فای هستند؛ یا نشانی IP آن را که روی صفحهٔ دستگاه مقابل نوشته شده وارد کن.";
                if (vpnActive()) msg = "VPN روی گوشی روشن است؛ خاموشش کن و دوباره «ارسال فایل» را بزن. " + msg;
                setStatus(msg);
                return;
            }
            connectTo(target);
        });
    }

    private InetSocketAddress discover() {
        DatagramSocket ds = null;
        try {
            ds = new DatagramSocket();
            ds.setBroadcast(true);
            ds.setSoTimeout(400);
            byte[] req = DISCOVER.getBytes(StandardCharsets.UTF_8);
            List<InetAddress> targets = broadcastTargets();
            for (InetAddress a : targets) {
                try {
                    ds.send(new DatagramPacket(req, req.length, a, UDP_PORT));
                } catch (IOException ignored) { }
            }
            long deadline = System.currentTimeMillis() + 3500;
            byte[] buf = new byte[128];
            while (System.currentTimeMillis() < deadline) {
                DatagramPacket p = new DatagramPacket(buf, buf.length);
                try {
                    ds.receive(p);
                } catch (SocketTimeoutException e) {
                    continue;
                }
                String msg = new String(p.getData(), 0, p.getLength(), StandardCharsets.UTF_8).trim();
                if (msg.startsWith(REPLY)) {
                    String rest = msg.substring(REPLY.length());
                    int bar = rest.indexOf('|');
                    int port = TCP_PORT;
                    if (bar > 0) {
                        try {
                            port = Integer.parseInt(rest.substring(0, bar).trim());
                        } catch (NumberFormatException ignored) { }
                    }
                    return new InetSocketAddress(p.getAddress(), port);
                }
            }
        } catch (IOException ignored) {
        } finally {
            if (ds != null) ds.close();
        }
        return null;
    }

    private List<InetAddress> broadcastTargets() {
        List<InetAddress> list = new ArrayList<>();
        try {
            Enumeration<NetworkInterface> ifs = NetworkInterface.getNetworkInterfaces();
            while (ifs != null && ifs.hasMoreElements()) {
                NetworkInterface ni = ifs.nextElement();
                if (!ni.isUp() || ni.isLoopback()) continue;
                for (InterfaceAddress ia : ni.getInterfaceAddresses()) {
                    InetAddress b = ia.getBroadcast();
                    if (b != null && b instanceof java.net.Inet4Address) list.add(b);
                }
            }
        } catch (Throwable ignored) { }
        try {
            list.add(InetAddress.getByName("255.255.255.255"));
        } catch (Throwable ignored) { }
        return list;
    }

    private void connectTo(InetSocketAddress target) {
        try {
            Socket s = new Socket();
            s.connect(target, 5000);
            s.setTcpNoDelay(true);
            InputStream sin = s.getInputStream();
            OutputStream sout = s.getOutputStream();
            sout.write(("HELLO " + b64(localName) + "\n").getBytes(StandardCharsets.US_ASCII));
            sout.flush();
            String code = readLine(sin);
            if (code == null || !code.startsWith("CODE")) {
                s.close();
                setStatus("دستگاه مقابل پاسخ نداد.");
                return;
            }
            socket = s;
            in = sin;
            out = sout;
            setStatus("دستگاه پیدا شد. کدی که روی صفحهٔ دستگاه مقابل است را وارد کن.");
            runOnUiThread(() -> {
                authRow.setVisibility(View.VISIBLE);
                codeInput.requestFocus();
            });
        } catch (IOException e) {
            String msg = "به دستگاه مقابل وصل نشد. مطمئن شو هر دو روی یک وای‌فای هستند، VPN گوشی خاموش است و در ویندوز به برنامهٔ Pul اجازهٔ فایروال داده شده.";
            if (vpnActive()) msg = "VPN گوشی روشن است؛ خاموشش کن. " + msg;
            setStatus(msg);
        }
    }

    private void sendAuth() {
        final OutputStream o = out;
        final InputStream i = in;
        final Socket s = socket;
        if (o == null || i == null || s == null) return;
        final String code = latinDigits(codeInput.getText().toString().trim());
        if (!code.matches("[0-9]{6}")) {
            setStatus("کد ۶ رقمی را وارد کن.");
            return;
        }
        io.execute(() -> {
            try {
                synchronized (writeLock) {
                    o.write(("AUTH " + code + "\n").getBytes(StandardCharsets.US_ASCII));
                    o.flush();
                }
                String r = readLine(i);
                if (r == null || !r.startsWith("OK")) {
                    dropPending();
                    setStatus("کد اشتباه بود. دوباره «ارسال فایل» را بزن.");
                    return;
                }
                attach(s, i, o, "دستگاه مقابل");
            } catch (IOException e) {
                dropPending();
                setStatus("ارتباط برقرار نشد. دوباره «ارسال فایل» را بزن.");
            }
        });
    }

    // Closes a half-open connection after a rejected or failed AUTH, keeping the host side untouched.
    private void dropPending() {
        try { if (socket != null) socket.close(); } catch (IOException ignored) { }
        socket = null;
        in = null;
        out = null;
        runOnUiThread(() -> authRow.setVisibility(View.GONE));
    }

    /* ----------------------------------------------------------- Connected */

    private void attach(Socket s, InputStream sin, OutputStream sout, String peer) {
        hosting = false;
        connected = true;
        socket = s;
        in = sin;
        out = sout;
        try {
            if (server != null) server.close();
        } catch (IOException ignored) { }
        try {
            if (discovery != null) discovery.close();
        } catch (Throwable ignored) { }
        server = null;
        discovery = null;
        sessionCode = null;
        runOnUiThread(() -> {
            codeText.setVisibility(View.GONE);
            addrText.setVisibility(View.GONE);
            authRow.setVisibility(View.GONE);
            pickRow.setVisibility(View.VISIBLE);
            statusText.setText("وصل شد به " + peer + ". حالا هر دو طرف می‌توانند فایل بفرستند.");
        });
        log("اتصال امن برقرار شد.");
        receiveLoop(s, sin);
    }

    private void receiveLoop(Socket s, InputStream sin) {
        try {
            while (true) {
                String line = readLine(sin);
                if (line == null) break;
                if (line.startsWith("FILE ")) {
                    String[] parts = line.split(" ");
                    if (parts.length < 3) break;
                    long size;
                    try {
                        size = Long.parseLong(parts[1]);
                    } catch (NumberFormatException e) {
                        break;
                    }
                    String name = unb64(parts[2]);
                    if (!receiveFile(name, size, sin)) break;
                }
            }
        } catch (IOException ignored) {
        }
        disconnect("ارتباط قطع شد. برای اتصال دوباره یکی از دکمه‌ها را بزن.");
    }

    private boolean receiveFile(String name, long size, InputStream sin) throws IOException {
        setStatus("در حال دریافت " + name + "…");
        OutputStream os = null;
        Uri media = null;
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                media = Q.createDownload(this, safeName(name));
                if (media != null) os = getContentResolver().openOutputStream(media);
            }
            if (os == null) {
                File dir = new File(getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS), "Pul");
                if (!dir.exists()) dir.mkdirs();
                File f = uniqueFile(dir, safeName(name));
                os = new FileOutputStream(f);
            }
            if (os == null) throw new IOException("no output stream");
            byte[] buf = new byte[128 * 1024];
            long left = size;
            long last = 0;
            long done = 0;
            while (left > 0) {
                int r = sin.read(buf, 0, (int) Math.min(buf.length, left));
                if (r < 0) throw new IOException("eof");
                os.write(buf, 0, r);
                left -= r;
                done += r;
                if (done - last >= 4 * 1024 * 1024) {
                    last = done;
                    setStatus("دریافت " + name + ": " + fa(percent(done, size)));
                }
            }
            os.flush();
            log("ذخیره شد: " + name + " (" + fa(percent(size, size)) + ")");
            setStatus("دریافت شد: " + name);
            return true;
        } finally {
            try { if (os != null) os.close(); } catch (IOException ignored) { }
        }
    }

    // Loaded only on API 29+, where MediaStore.Downloads exists.
    private static final class Q {
        static Uri createDownload(Context ctx, String name) {
            ContentValues cv = new ContentValues();
            cv.put(MediaStore.Downloads.DISPLAY_NAME, name);
            cv.put(MediaStore.Downloads.MIME_TYPE, "application/octet-stream");
            cv.put(MediaStore.Downloads.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/Pul");
            return ctx.getContentResolver().insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, cv);
        }
    }

    private static String safeName(String name) {
        String n = name.replaceAll("[\\\\/:*?\"<>|]", "_").trim();
        if (n.length() == 0) n = "file";
        return n.length() > 120 ? n.substring(n.length() - 120) : n;
    }

    private static File uniqueFile(File dir, String name) {
        File f = new File(dir, name);
        if (!f.exists()) return f;
        int dot = name.lastIndexOf('.');
        String base = dot > 0 ? name.substring(0, dot) : name;
        String ext = dot > 0 ? name.substring(dot) : "";
        int i = 1;
        while (f.exists()) {
            f = new File(dir, base + " (" + i + ")" + ext);
            i++;
        }
        return f;
    }

    private void sendOne(Uri uri) {
        OutputStream o = out;
        if (!connected || o == null) {
            setStatus("اول وصل شو، بعد فایل بفرست.");
            return;
        }
        String name = "file";
        long size = -1;
        try (Cursor c = getContentResolver().query(uri, null, null, null, null)) {
            if (c != null && c.moveToFirst()) {
                int ni = c.getColumnIndex(OpenableColumns.DISPLAY_NAME);
                if (ni >= 0 && !c.isNull(ni)) name = c.getString(ni);
                int si = c.getColumnIndex(OpenableColumns.SIZE);
                if (si >= 0 && !c.isNull(si)) size = c.getLong(si);
            }
        } catch (Exception ignored) { }
        if (size < 0) {
            log("حجم فایل معلوم نشد: " + name);
            return;
        }
        InputStream is = null;
        try {
            is = getContentResolver().openInputStream(uri);
            if (is == null) throw new IOException("input null");
            synchronized (writeLock) {
                o.write(("FILE " + size + " " + b64(name) + "\n").getBytes(StandardCharsets.US_ASCII));
                o.flush();
                byte[] buf = new byte[128 * 1024];
                long sent = 0;
                long last = 0;
                int r;
                while (sent < size && (r = is.read(buf)) != -1) {
                    int take = (int) Math.min(r, size - sent);
                    o.write(buf, 0, take);
                    sent += take;
                    if (sent - last >= 4 * 1024 * 1024 || sent == size) {
                        last = sent;
                        setStatus("ارسال " + name + ": " + fa(percent(sent, size)));
                    }
                }
                o.flush();
                if (sent < size) throw new IOException("short read");
            }
            log("ارسال شد: " + name);
            setStatus("ارسال شد: " + name);
        } catch (IOException e) {
            log("ارسال ناموفق: " + name);
            disconnect("ارتباط قطع شد.");
        } finally {
            try { if (is != null) is.close(); } catch (IOException ignored) { }
        }
    }

    private void pickFiles() {
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType("*/*");
        intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
        try {
            startActivityForResult(intent, REQ_PICK);
        } catch (Throwable t) {
            setStatus("انتخاب‌گر فایل باز نشد.");
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != REQ_PICK || resultCode != RESULT_OK || data == null) return;
        List<Uri> uris = new ArrayList<>();
        if (data.getClipData() != null) {
            for (int i = 0; i < data.getClipData().getItemCount(); i++) {
                uris.add(data.getClipData().getItemAt(i).getUri());
            }
        } else if (data.getData() != null) {
            uris.add(data.getData());
        }
        for (final Uri uri : uris) io.execute(() -> sendOne(uri));
    }

    /* --------------------------------------------------------------- Common */

    private static String readLine(InputStream in) throws IOException {
        java.io.ByteArrayOutputStream b = new java.io.ByteArrayOutputStream();
        int c;
        while ((c = in.read()) != -1) {
            if (c == '\n') break;
            if (c != '\r') b.write(c);
            if (b.size() > 4096) throw new IOException("line too long");
        }
        if (c == -1 && b.size() == 0) return null;
        return new String(b.toByteArray(), StandardCharsets.UTF_8);
    }

    private void disconnect(String message) {
        stopAll();
        setStatus(message);
    }

    private void stopAll() {
        hosting = false;
        connected = false;
        sessionCode = null;
        try { if (server != null) server.close(); } catch (IOException ignored) { }
        try { if (discovery != null) discovery.close(); } catch (Throwable ignored) { }
        try { if (socket != null) socket.close(); } catch (IOException ignored) { }
        server = null;
        discovery = null;
        socket = null;
        in = null;
        out = null;
        runOnUiThread(() -> {
            codeText.setVisibility(View.GONE);
            addrText.setVisibility(View.GONE);
            authRow.setVisibility(View.GONE);
            pickRow.setVisibility(View.GONE);
        });
    }
}
