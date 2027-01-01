package ir.pul.transfer;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ContentUris;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.hardware.Camera;
import android.net.ConnectivityManager;
import android.net.LinkAddress;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.Uri;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.PowerManager;
import android.provider.MediaStore;
import android.provider.OpenableColumns;
import android.text.InputType;
import android.text.TextUtils;
import android.util.Base64;
import android.util.Size;
import android.view.Gravity;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.View;
import android.view.ViewGroup;
import android.view.ViewParent;
import android.view.WindowManager;
import android.webkit.MimeTypeMap;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import com.google.zxing.BarcodeFormat;
import com.google.zxing.BinaryBitmap;
import com.google.zxing.DecodeHintType;
import com.google.zxing.MultiFormatReader;
import com.google.zxing.NotFoundException;
import com.google.zxing.PlanarYUVLuminanceSource;
import com.google.zxing.Result;
import com.google.zxing.common.HybridBinarizer;

import java.io.ByteArrayOutputStream;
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
import java.util.Arrays;
import java.util.EnumMap;
import java.util.Enumeration;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * پُل — انتقال مستقیم فایل روی وای‌فای/هات‌اسپات بدون اینترنت.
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
    private static final int REQ_CAMERA = 43;
    private static final String DISCOVER = "PUL1?";
    private static final String REPLY = "PUL1!";
    private static final String PREFS = "pol_prefs";
    private static final String APP_VERSION = "1.3";

    /** The folder new files are saved to under the public Downloads directory. */
    private static final String SAVE_FOLDER = "Pol";
    /** Older installs saved here; still listed so old files stay reachable. */
    private static final String LEGACY_FOLDER = "Pul";

    private final ExecutorService io = Executors.newCachedThreadPool();
    private final SecureRandom rnd = new SecureRandom();
    private final Object writeLock = new Object();

    private volatile boolean hosting = false;
    private volatile boolean connected = false;
    private volatile String sessionCode = null;
    private volatile Socket socket;
    private volatile InputStream in;
    private volatile OutputStream out;
    private WifiManager.WifiLock wifiLock;
    private PowerManager.WakeLock cpuLock;
    private volatile ServerSocket server;
    private volatile DatagramSocket discovery;
    private String localName = "گوشی";
    private int fileCounter = 0;

    private SharedPreferences prefs;
    private boolean darkTheme = false;
    private boolean showLog = true;
    private boolean keepScreenOn = true;

    private ScrollView mainScroll;
    private ScrollView settingsOverlay;
    private TextView statusText;
    private TextView codeText;
    private TextView addrText;
    private TextView logText;
    private EditText ipInput;
    private EditText codeInput;
    private LinearLayout authRow;
    private LinearLayout pickRow;
    private LinearLayout sessionCard;
    private LinearLayout filesBox;
    private TextView filesTitle;
    private final List<String[]> fileRows = new ArrayList<>();

    // Live QR scanner state.
    private FrameLayout scannerOverlay;
    private Camera camera;
    private HandlerThread scannerThread;
    private Handler scannerHandler;
    private volatile boolean scanning = false;
    private volatile boolean qrHandled = false;
    private long lastScanAt = 0;
    private int previewW = 0, previewH = 0;
    private MultiFormatReader qrReader;

    // Shared palette (same as the Windows app's Theme.cs), swapped at runtime by applyPalette().
    // Light: cool off-white page, white cards with a hairline edge, ink text, one cobalt accent.
    // Dark: near-black page, charcoal cards, soft white ink, a slightly brighter cobalt.
    private static int C_PAPER = Color.rgb(245, 246, 248);
    private static int C_SURFACE = Color.WHITE;
    private static int C_FIELD = Color.WHITE;
    private static int C_INK = Color.rgb(17, 24, 39);
    private static int C_MUTED = Color.rgb(107, 114, 128);
    private static int C_COBALT = Color.rgb(37, 99, 235);
    private static int C_CHIP = Color.rgb(241, 243, 246);
    private static int C_CHIP_EDGE = Color.rgb(226, 230, 236);
    private static int C_LINE = Color.rgb(229, 231, 235);
    private static int C_HINT = Color.rgb(156, 163, 175);
    private static int C_DANGER = Color.rgb(220, 38, 38);
    private static int C_DANGER_SOFT = Color.rgb(254, 242, 242);

    private static void applyPalette(boolean dark) {
        if (!dark) {
            C_PAPER = Color.rgb(245, 246, 248);
            C_SURFACE = Color.WHITE;
            C_FIELD = Color.WHITE;
            C_INK = Color.rgb(17, 24, 39);
            C_MUTED = Color.rgb(107, 114, 128);
            C_COBALT = Color.rgb(37, 99, 235);
            C_CHIP = Color.rgb(241, 243, 246);
            C_CHIP_EDGE = Color.rgb(226, 230, 236);
            C_LINE = Color.rgb(229, 231, 235);
            C_HINT = Color.rgb(156, 163, 175);
            C_DANGER = Color.rgb(220, 38, 38);
            C_DANGER_SOFT = Color.rgb(254, 242, 242);
        } else {
            C_PAPER = Color.rgb(15, 17, 21);
            C_SURFACE = Color.rgb(24, 27, 34);
            C_FIELD = Color.rgb(18, 21, 27);
            C_INK = Color.rgb(243, 244, 246);
            C_MUTED = Color.rgb(156, 163, 175);
            C_COBALT = Color.rgb(59, 130, 246);
            C_CHIP = Color.rgb(33, 38, 47);
            C_CHIP_EDGE = Color.rgb(52, 59, 72);
            C_LINE = Color.rgb(42, 48, 59);
            C_HINT = Color.rgb(107, 114, 128);
            C_DANGER = Color.rgb(248, 113, 113);
            C_DANGER_SOFT = Color.rgb(44, 25, 27);
        }
    }

    // Transfer tuning: 512 KB per read/write keeps the TCP pipe full while the other
    // side is busy with storage, and 1 MB socket buffers keep throughput stable on
    // lossy Wi-Fi. The wire protocol is unchanged.
    private static final int BUF = 512 * 1024;
    private static final int SOCK_BUF = 1024 * 1024;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        prefs = getSharedPreferences(PREFS, MODE_PRIVATE);
        darkTheme = prefs.getBoolean("dark", false);
        showLog = prefs.getBoolean("showLog", true);
        keepScreenOn = prefs.getBoolean("keepOn", true);
        applyPalette(darkTheme);
        // Keep the screen on while the app is open so the phone stays at full Wi-Fi power during transfers.
        if (keepScreenOn) getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        else getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        if (Build.MODEL != null && Build.MODEL.length() > 0) localName = Build.MODEL;
        buildUi();
        bindWifi(true);
        refreshFiles();
    }

    @Override
    protected void onPause() {
        closeScanner();
        super.onPause();
    }

    @Override
    protected void onDestroy() {
        closeScanner();
        stopAll();
        io.shutdownNow();
        super.onDestroy();
    }

    private void savePref(String key, boolean value) {
        if (prefs != null) prefs.edit().putBoolean(key, value).apply();
    }

    /* ------------------------------------------------------------------ UI */

    private int dp(int v) {
        return (int) (v * getResources().getDisplayMetrics().density + 0.5f);
    }

    private GradientDrawable roundBg(int color, float radiusDp) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(color);
        d.setCornerRadius(radiusDp * getResources().getDisplayMetrics().density);
        return d;
    }

    private Button button(String label, int bg, int fg) {
        Button b = new Button(this);
        b.setText(label);
        b.setTextSize(15.5f);
        b.setAllCaps(false);
        b.setTypeface(Typeface.DEFAULT_BOLD);
        b.setTextColor(fg);
        b.setBackground(roundBg(bg, 12));
        b.setMinHeight(0);
        b.setMinimumHeight(0);
        b.setStateListAnimator(null);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, dp(50));
        lp.topMargin = dp(8);
        b.setLayoutParams(lp);
        return b;
    }

    /** Quiet tonal button (soft grey with a hairline edge) for secondary actions. */
    private Button chipButton(String label, int fg) {
        Button b = button(label, C_CHIP, fg);
        GradientDrawable bg = roundBg(C_CHIP, 12);
        bg.setStroke(Math.max(1, dp(1)), C_CHIP_EDGE);
        b.setBackground(bg);
        return b;
    }

    /** Flat card with a hairline edge that stacks its children vertically. */
    private LinearLayout card() {
        LinearLayout c = new LinearLayout(this);
        c.setOrientation(LinearLayout.VERTICAL);
        GradientDrawable bg = roundBg(C_SURFACE, 16);
        bg.setStroke(Math.max(1, dp(1)), C_LINE);
        c.setBackground(bg);
        c.setPadding(dp(14), dp(12), dp(14), dp(12));
        return c;
    }

    /** Rounded input field background with a hairline border. */
    private GradientDrawable fieldBg() {
        GradientDrawable d = roundBg(C_FIELD, 10);
        d.setStroke(Math.max(1, dp(1)), C_LINE);
        return d;
    }

    /** Quiet section title inside a card. */
    private TextView cardTitle(String text) {
        TextView t = new TextView(this);
        t.setText(text);
        t.setTextSize(15);
        t.setTypeface(Typeface.DEFAULT_BOLD);
        t.setTextColor(C_INK);
        t.setPadding(0, 0, 0, dp(8));
        return t;
    }

    /** Muted explanatory text inside a card. */
    private TextView note(String text, float size) {
        TextView t = new TextView(this);
        t.setText(text);
        t.setTextSize(size);
        t.setTextColor(C_MUTED);
        t.setLineSpacing(dp(1), 1.16f);
        return t;
    }

    /** Small tonal chip button (no outer margin). */
    private Button smallChip(String label, int fg) {
        Button b = chipButton(label, fg);
        b.setTextSize(13.5f);
        b.setPadding(dp(10), 0, dp(10), 0);
        b.setMinWidth(0);
        b.setMinimumWidth(0);
        b.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, dp(38)));
        return b;
    }

    /** Repaints a chip button as an on/off switch (accent when on, tonal grey when off). */
    private void paintToggle(Button b, boolean on) {
        b.setText(on ? "روشن" : "خاموش");
        if (on) {
            b.setTextColor(Color.WHITE);
            b.setBackground(roundBg(C_COBALT, 11));
        } else {
            b.setTextColor(C_INK);
            GradientDrawable bg = roundBg(C_CHIP, 11);
            bg.setStroke(Math.max(1, dp(1)), C_CHIP_EDGE);
            b.setBackground(bg);
        }
    }

    private interface BoolSink {
        void accept(boolean value);
    }

    /** One settings row: label on the right, toggle chip on the left. */
    private LinearLayout toggleRow(String label, boolean initial, BoolSink onChange) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(0, dp(5), 0, dp(5));

        TextView t = new TextView(this);
        t.setText(label);
        t.setTextSize(14.5f);
        t.setTextColor(C_INK);
        row.addView(t, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        final Button toggle = new Button(this);
        toggle.setAllCaps(false);
        toggle.setTextSize(13.5f);
        toggle.setTypeface(Typeface.DEFAULT_BOLD);
        toggle.setMinWidth(0);
        toggle.setMinimumWidth(0);
        toggle.setMinHeight(0);
        toggle.setMinimumHeight(0);
        toggle.setPadding(0, 0, 0, 0);
        toggle.setStateListAnimator(null);
        toggle.setLayoutParams(new LinearLayout.LayoutParams(dp(84), dp(38)));
        final boolean[] state = { initial };
        paintToggle(toggle, initial);
        toggle.setOnClickListener(v -> {
            state[0] = !state[0];
            paintToggle(toggle, state[0]);
            onChange.accept(state[0]);
        });
        row.addView(toggle);
        return row;
    }

    private LinearLayout.LayoutParams lp(int w, int h, int topDp) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(w, h);
        p.topMargin = dp(topDp);
        return p;
    }

    private void buildUi() {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        root.setPadding(dp(16), dp(18), dp(16), dp(28));
        root.setBackgroundColor(C_PAPER);

        /* ---- header: flat, small bridge mark on the left, title and tagline on the right ---- */
        LinearLayout header = new LinearLayout(this);
        header.setOrientation(LinearLayout.HORIZONTAL);
        header.setGravity(Gravity.CENTER_VERTICAL);
        header.setPadding(dp(2), 0, dp(2), 0);

        LinearLayout headerText = new LinearLayout(this);
        headerText.setOrientation(LinearLayout.VERTICAL);
        headerText.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        TextView title = new TextView(this);
        title.setText("پُل");
        title.setTextSize(24);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        title.setTextColor(C_INK);
        headerText.addView(title);

        TextView sub = new TextView(this);
        sub.setText("انتقال مستقیم فایل روی وای‌فای یا هات‌اسپات، بدون اینترنت. هر دو دستگاه روی یک شبکه باشند و روی هر دو این برنامه باز باشد.");
        sub.setTextSize(12.5f);
        sub.setTextColor(C_MUTED);
        sub.setLineSpacing(dp(1), 1.12f);
        sub.setPadding(0, dp(2), 0, 0);
        headerText.addView(sub);
        header.addView(headerText);

        BridgeView bridge = new BridgeView(this);
        LinearLayout.LayoutParams blp = new LinearLayout.LayoutParams(dp(62), dp(42));
        blp.setMarginStart(dp(12));
        bridge.setLayoutParams(blp);
        header.addView(bridge);

        // Menu (settings) button at the far left of the header.
        MenuView menu = new MenuView(this);
        LinearLayout.LayoutParams mlp = new LinearLayout.LayoutParams(dp(42), dp(42));
        mlp.setMarginStart(dp(10));
        menu.setLayoutParams(mlp);
        GradientDrawable menuBg = roundBg(C_CHIP, 11);
        menuBg.setStroke(Math.max(1, dp(1)), C_CHIP_EDGE);
        menu.setBackground(menuBg);
        menu.setOnClickListener(v -> showSettings());
        header.addView(menu);
        root.addView(header, lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 0));

        /* ---- live status line (plain text, no card) ---- */
        statusText = new TextView(this);
        statusText.setText("در حال آماده‌سازی…");
        statusText.setTextSize(15);
        statusText.setTypeface(Typeface.DEFAULT_BOLD);
        statusText.setTextColor(C_INK);
        statusText.setLineSpacing(dp(1), 1.14f);
        statusText.setPadding(dp(4), dp(14), dp(4), dp(4));
        root.addView(statusText);

        /* ---- actions card ---- */
        LinearLayout startCard = card();

        Button hostBtn = button("دریافت فایل در این دستگاه", C_COBALT, Color.WHITE);
        hostBtn.setOnClickListener(v -> startHosting());
        startCard.addView(hostBtn);

        Button sendBtn = chipButton("ارسال فایل به دستگاه دیگر", C_INK);
        sendBtn.setOnClickListener(v -> startSending());
        startCard.addView(sendBtn);

        Button scanBtn = chipButton("اسکن زندهٔ QR رایانه (اتصال سریع)", C_INK);
        scanBtn.setOnClickListener(v -> startScanner());
        startCard.addView(scanBtn);

        LinearLayout manualRow = new LinearLayout(this);
        manualRow.setOrientation(LinearLayout.HORIZONTAL);
        manualRow.setGravity(Gravity.CENTER_VERTICAL);
        manualRow.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);

        ipInput = new EditText(this);
        ipInput.setHint("نشانی دستگاه مقابل، مثلاً 192.168.43.1");
        ipInput.setHintTextColor(C_HINT);
        ipInput.setInputType(InputType.TYPE_CLASS_TEXT);
        ipInput.setTextSize(14);
        ipInput.setTextColor(C_INK);
        ipInput.setLayoutDirection(View.LAYOUT_DIRECTION_LTR);
        ipInput.setBackground(fieldBg());
        ipInput.setPadding(dp(12), dp(8), dp(12), dp(8));
        ipInput.setSingleLine(true);
        manualRow.addView(ipInput, new LinearLayout.LayoutParams(0, dp(48), 1f));

        Button manualBtn = chipButton("اتصال با این نشانی", C_INK);
        manualBtn.setTextSize(14);
        manualBtn.setPadding(dp(12), 0, dp(12), 0);
        manualBtn.setMinWidth(0);
        manualBtn.setMinimumWidth(0);
        LinearLayout.LayoutParams mlpManual = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, dp(48));
        mlpManual.setMarginStart(dp(8));
        manualBtn.setLayoutParams(mlpManual);
        manualBtn.setOnClickListener(v -> {
            String ip = latinDigits(ipInput.getText().toString()).trim();
            if (ip.length() == 0) {
                setStatus("اول نشانی IP دستگاه مقابل را وارد کن.");
                return;
            }
            io.execute(() -> connectTo(new InetSocketAddress(ip, TCP_PORT)));
        });
        manualRow.addView(manualBtn);
        startCard.addView(manualRow, lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 2));

        authRow = new LinearLayout(this);
        authRow.setOrientation(LinearLayout.VERTICAL);
        authRow.setVisibility(View.GONE);
        codeInput = new EditText(this);
        codeInput.setHint("کد ۶ رقمی که روی دستگاه دیگر است");
        codeInput.setHintTextColor(C_HINT);
        codeInput.setInputType(InputType.TYPE_CLASS_NUMBER);
        codeInput.setTextSize(18);
        codeInput.setTextColor(C_INK);
        codeInput.setTypeface(Typeface.DEFAULT_BOLD);
        codeInput.setGravity(Gravity.CENTER);
        codeInput.setBackground(fieldBg());
        codeInput.setPadding(dp(12), dp(8), dp(12), dp(8));
        codeInput.setSingleLine(true);
        authRow.addView(codeInput, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(50)));
        Button confirmBtn = button("تأیید کد و اتصال", C_COBALT, Color.WHITE);
        confirmBtn.setOnClickListener(v -> sendAuth());
        authRow.addView(confirmBtn);
        startCard.addView(authRow);

        pickRow = new LinearLayout(this);
        pickRow.setOrientation(LinearLayout.VERTICAL);
        pickRow.setVisibility(View.GONE);
        Button pickBtn = button("انتخاب فایل برای ارسال", C_COBALT, Color.WHITE);
        pickBtn.setOnClickListener(v -> pickFiles());
        pickRow.addView(pickBtn);
        startCard.addView(pickRow);

        root.addView(startCard, lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 3));

        /* ---- session card: 6-digit code + own address while hosting ---- */
        sessionCard = card();
        sessionCard.setVisibility(View.GONE);

        codeText = new TextView(this);
        codeText.setTextSize(26);
        codeText.setTypeface(Typeface.DEFAULT_BOLD);
        codeText.setTextColor(C_INK);
        codeText.setGravity(Gravity.CENTER);
        codeText.setPadding(0, dp(6), 0, dp(6));
        codeText.setVisibility(View.GONE);
        sessionCard.addView(codeText);

        addrText = new TextView(this);
        addrText.setTextSize(14);
        addrText.setTextColor(C_MUTED);
        addrText.setGravity(Gravity.CENTER);
        addrText.setPadding(0, 0, 0, dp(4));
        addrText.setVisibility(View.GONE);
        sessionCard.addView(addrText);
        root.addView(sessionCard, lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 10));

        /* ---- received files: gallery grid of tiles ---- */
        LinearLayout filesHead = new LinearLayout(this);
        filesHead.setOrientation(LinearLayout.HORIZONTAL);
        filesHead.setGravity(Gravity.CENTER_VERTICAL);
        filesHead.setPadding(dp(4), dp(22), dp(4), dp(8));

        filesTitle = new TextView(this);
        filesTitle.setText("فایل‌های دریافتی");
        filesTitle.setTextSize(15);
        filesTitle.setTypeface(Typeface.DEFAULT_BOLD);
        filesTitle.setTextColor(C_INK);
        filesHead.addView(filesTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        TextView filesHint = new TextView(this);
        filesHint.setText("برای پیش‌نمایش بزن");
        filesHint.setTextSize(11.5f);
        filesHint.setTextColor(C_MUTED);
        filesHead.addView(filesHint);
        root.addView(filesHead);

        filesBox = new LinearLayout(this);
        filesBox.setOrientation(LinearLayout.VERTICAL);
        filesBox.setBackgroundColor(Color.TRANSPARENT);
        root.addView(filesBox);

        /* ---- event log ---- */
        logText = new TextView(this);
        logText.setTextSize(12.5f);
        logText.setTextColor(C_MUTED);
        GradientDrawable logBg = roundBg(C_SURFACE, 16);
        logBg.setStroke(Math.max(1, dp(1)), C_LINE);
        logText.setBackground(logBg);
        logText.setPadding(dp(12), dp(10), dp(12), dp(10));
        logText.setLineSpacing(dp(1), 1.18f);
        logText.setVisibility(View.GONE);
        root.addView(logText, lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 10));

        mainScroll = new ScrollView(this);
        mainScroll.setBackgroundColor(C_PAPER);
        mainScroll.addView(root);
        setContentView(mainScroll);
    }

    /** The small suspension-bridge brand mark, drawn in the accent colour in the header. */
    private static final class BridgeView extends android.view.View {
        private final Paint stroke = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint thin = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Path cable = new Path();

        BridgeView(Context c) {
            super(c);
            stroke.setStyle(Paint.Style.STROKE);
            stroke.setColor(C_COBALT);
            stroke.setStrokeCap(Paint.Cap.ROUND);
            stroke.setStrokeJoin(Paint.Join.ROUND);
            thin.setStyle(Paint.Style.STROKE);
            thin.setColor(Color.argb(130, 37, 99, 235));
            thin.setStrokeCap(Paint.Cap.ROUND);
        }

        @Override
        protected void onDraw(Canvas canvas) {
            float w = getWidth(), h = getHeight();
            if (w <= 0 || h <= 0) return;
            float deck = h * 0.96f;
            float top = h * 0.10f;
            float low = deck - h * 0.20f;
            float t1 = w * 0.24f;
            float t2 = w * 0.76f;

            // deck and outer cables
            stroke.setStrokeWidth(Math.max(1.4f, w * 0.03f));
            canvas.drawLine(0, deck, w, deck, stroke);
            canvas.drawLine(0, deck, t1, top, stroke);
            canvas.drawLine(t2, top, w, deck, stroke);

            // towers
            stroke.setStrokeWidth(Math.max(2f, w * 0.042f));
            canvas.drawLine(t1, top, t1, deck, stroke);
            canvas.drawLine(t2, top, t2, deck, stroke);

            // main cable hanging between the towers
            stroke.setStrokeWidth(Math.max(1.4f, w * 0.024f));
            cable.reset();
            cable.moveTo(t1, top);
            cable.cubicTo(t1 + (t2 - t1) * 0.22f, low, t2 - (t2 - t1) * 0.22f, low, t2, top);
            canvas.drawPath(cable, stroke);

            // hangers
            thin.setStrokeWidth(Math.max(1f, w * 0.016f));
            for (int i = 1; i <= 5; i++) {
                float u = i / 6f;
                float tx = t1 + (t2 - t1) * u;
                float cy = top * ((1 - u) * (1 - u) * (1 - u) + u * u * u) + 3f * low * u * (1f - u);
                canvas.drawLine(tx, cy, tx, deck, thin);
            }
        }
    }

    /** The three-line menu (hamburger) glyph inside the header chip; opens settings. */
    private static final class MenuView extends android.view.View {
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);

        MenuView(Context c) {
            super(c);
            setClickable(true);
            setFocusable(true);
            setContentDescription("تنظیمات");
            paint.setStyle(Paint.Style.STROKE);
            paint.setColor(C_INK);
            paint.setStrokeCap(Paint.Cap.ROUND);
        }

        @Override
        protected void onDraw(Canvas canvas) {
            float w = getWidth(), h = getHeight();
            if (w <= 0 || h <= 0) return;
            float lw = w * 0.42f;
            float x0 = (w - lw) / 2f;
            float cy = h / 2f;
            paint.setStrokeWidth(Math.max(2.4f, h * 0.055f));
            for (int i = -1; i <= 1; i++) {
                float y = cy + i * h * 0.17f;
                canvas.drawLine(x0, y, x0 + lw, y, paint);
            }
        }
    }

    private void setStatus(String s) {
        runOnUiThread(() -> statusText.setText(s));
    }

    private void log(String s) {
        runOnUiThread(() -> {
            if (!showLog) return;
            logText.setVisibility(View.VISIBLE);
            logText.append(s + "\n");
        });
    }

    /**
     * Keeps Wi-Fi at full power (no power-save throttling) and the CPU awake while a
     * session is open, so throughput does not drop when the screen dims or the user
     * switches away mid-transfer. Both locks are released in stopAll().
     */
    private void acquireTransferLocks() {
        runOnUiThread(() -> {
            try {
                if (wifiLock == null) {
                    WifiManager wm = (WifiManager) getApplicationContext().getSystemService(WIFI_SERVICE);
                    if (wm != null) {
                        int mode = Build.VERSION.SDK_INT >= 29
                                ? WifiManager.WIFI_MODE_FULL_LOW_LATENCY
                                : WifiManager.WIFI_MODE_FULL_HIGH_PERF;
                        wifiLock = wm.createWifiLock(mode, "pul:transfer");
                        wifiLock.setReferenceCounted(false);
                    }
                }
                if (wifiLock != null && !wifiLock.isHeld()) wifiLock.acquire();
                if (cpuLock == null) {
                    PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
                    if (pm != null) {
                        cpuLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "pul:transfer");
                        cpuLock.setReferenceCounted(false);
                    }
                }
                if (cpuLock != null && !cpuLock.isHeld()) cpuLock.acquire();
            } catch (Throwable ignored) { }
        });
    }

    private void releaseTransferLocks() {
        runOnUiThread(() -> {
            try { if (wifiLock != null && wifiLock.isHeld()) wifiLock.release(); } catch (Throwable ignored) { }
            try { if (cpuLock != null && cpuLock.isHeld()) cpuLock.release(); } catch (Throwable ignored) { }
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
        closeScanner();
        stopAll();
        hosting = true;
        acquireTransferLocks();
        // Re-bind on every attempt: the Wi-Fi network may have changed since the app opened.
        boolean wifi = bindWifi(false);
        boolean vpn = vpnActive();
        sessionCode = String.format(java.util.Locale.US, "%06d", rnd.nextInt(1000000));
        final List<String> addrs = localIPv4s();
        runOnUiThread(() -> {
            sessionCard.setVisibility(View.VISIBLE);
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
            // Accepted sockets inherit this receive buffer, giving the incoming file more
            // in-flight data on high-latency / lossy Wi-Fi links.
            try { ss.setReceiveBufferSize(SOCK_BUF); } catch (IOException ignored) { }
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
            try { s.setSendBufferSize(SOCK_BUF); } catch (IOException ignored) { }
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
        closeScanner();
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
            // Set buffers before connecting so the larger TCP window is negotiated from the first packet.
            try { s.setSendBufferSize(SOCK_BUF); s.setReceiveBufferSize(SOCK_BUF); } catch (IOException ignored) { }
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
            String msg = "به دستگاه مقابل وصل نشد. مطمئن شو هر دو روی یک وای‌فای هستند، VPN گوشی خاموش است و در ویندوز به برنامهٔ Pol اجازهٔ فایروال داده شده (تنظیمات ← رفع هشدار فایروال).";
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
        acquireTransferLocks();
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
            sessionCard.setVisibility(View.GONE);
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
                File dir = new File(getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS), SAVE_FOLDER);
                if (!dir.exists()) dir.mkdirs();
                File f = uniqueFile(dir, safeName(name));
                os = new FileOutputStream(f);
            }
            if (os == null) throw new IOException("no output stream");
            byte[] buf = new byte[BUF];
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
            try { os.close(); } catch (IOException ignored) { }
            os = null;
            log("ذخیره شد: " + name + " (" + sizeText(size) + ")");
            setStatus("دریافت شد: " + name);
            refreshFiles();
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
            cv.put(MediaStore.Downloads.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/" + SAVE_FOLDER);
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
                byte[] buf = new byte[BUF];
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

    /* -------------------------------------------------------- Live QR scan */

    /** Camera permission is requested only here, the first time the scan button is pressed. */
    private void startScanner() {
        if (Build.VERSION.SDK_INT >= 23
                && checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[] { Manifest.permission.CAMERA }, REQ_CAMERA);
            return;
        }
        openScanner();
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != REQ_CAMERA) return;
        if (grantResults.length > 0 && grantResults[0] == PackageManager.PERMISSION_GRANTED) {
            openScanner();
        } else {
            setStatus("بدون اجازهٔ دوربین نمی‌شود QR را خواند؛ نشانی IP رایانه را که روی صفحهٔ آن نوشته شده دستی وارد کن.");
        }
    }

    /**
     * Opens a full-screen camera preview inside this activity and reads QR codes straight
     * from the preview frames (no photo is taken); the first Pol link found connects.
     */
    private void openScanner() {
        closeScanner();
        try {
            qrHandled = false;
            lastScanAt = 0;
            FrameLayout overlay = new FrameLayout(this);
            overlay.setBackgroundColor(Color.BLACK);

            SurfaceView sv = new SurfaceView(this);
            overlay.addView(sv, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

            FinderView finder = new FinderView(this);
            finder.setClickable(false);
            overlay.addView(finder, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

            LinearLayout top = new LinearLayout(this);
            top.setOrientation(LinearLayout.HORIZONTAL);
            top.setGravity(Gravity.CENTER_VERTICAL);
            top.setBackgroundColor(0xAA000000);
            top.setPadding(dp(14), dp(10), dp(14), dp(10));
            TextView hint = new TextView(this);
            hint.setText("دوربین را روبه‌روی QR رایانه بگیر؛ خودش می‌خواند.");
            hint.setTextColor(Color.WHITE);
            hint.setTextSize(13.5f);
            top.addView(hint, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
            Button close = new Button(this);
            close.setText("بستن");
            close.setAllCaps(false);
            close.setTextColor(Color.WHITE);
            close.setTextSize(13.5f);
            close.setTypeface(Typeface.DEFAULT_BOLD);
            close.setBackground(roundBg(0x33FFFFFF, 10));
            close.setMinWidth(0);
            close.setMinimumWidth(0);
            close.setMinHeight(0);
            close.setMinimumHeight(0);
            close.setPadding(dp(14), 0, dp(14), 0);
            close.setStateListAnimator(null);
            close.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, dp(38)));
            close.setOnClickListener(v -> {
                closeScanner();
                setStatus("اسکن لغو شد. هر وقت خواستی دوباره بزن.");
            });
            top.addView(close);
            overlay.addView(top, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.TOP));

            scannerOverlay = overlay;
            ViewGroup content = findViewById(android.R.id.content);
            content.addView(overlay, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

            sv.getHolder().addCallback(new SurfaceHolder.Callback() {
                @Override
                public void surfaceCreated(SurfaceHolder holder) {
                    openCamera(holder);
                }

                @Override
                public void surfaceChanged(SurfaceHolder holder, int format, int width, int height) { }

                @Override
                public void surfaceDestroyed(SurfaceHolder holder) {
                    releaseCamera();
                }
            });
        } catch (Throwable t) {
            closeScanner();
            setStatus("دوربین باز نشد. نشانی IP رایانه را که روی صفحهٔ آن نوشته شده دستی وارد کن.");
        }
    }

    @SuppressWarnings("deprecation")
    private void openCamera(SurfaceHolder holder) {
        try {
            Camera cam = Camera.open();
            if (cam == null) throw new IOException("no camera");
            Camera.Parameters p = cam.getParameters();
            List<Camera.Size> sizes = p.getSupportedPreviewSizes();
            Camera.Size best = null;
            if (sizes != null) {
                long bestScore = Long.MAX_VALUE;
                for (Camera.Size s : sizes) {
                    long side = Math.max(s.width, s.height);
                    // Around 1280 px on the long side: sharp enough for a screen QR code, fast to decode.
                    long score = Math.abs(side - 1280);
                    if (score < bestScore) {
                        bestScore = score;
                        best = s;
                    }
                }
            }
            if (best != null) p.setPreviewSize(best.width, best.height);
            List<String> focus = p.getSupportedFocusModes();
            if (focus != null) {
                if (focus.contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE)) {
                    p.setFocusMode(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE);
                } else if (focus.contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_VIDEO)) {
                    p.setFocusMode(Camera.Parameters.FOCUS_MODE_CONTINUOUS_VIDEO);
                } else if (focus.contains(Camera.Parameters.FOCUS_MODE_AUTO)) {
                    p.setFocusMode(Camera.Parameters.FOCUS_MODE_AUTO);
                }
            }
            cam.setParameters(p);
            cam.setDisplayOrientation(90);
            cam.setPreviewDisplay(holder);

            previewW = p.getPreviewSize().width;
            previewH = p.getPreviewSize().height;

            scannerThread = new HandlerThread("pol-qr");
            scannerThread.start();
            scannerHandler = new Handler(scannerThread.getLooper());

            cam.setPreviewCallback((data, c) -> {
                if (!scanning || qrHandled || data == null) return;
                long now = System.currentTimeMillis();
                if (now - lastScanAt < 140) return; // a few frames per second is plenty for a held-still code
                lastScanAt = now;
                final byte[] frame = data.clone();
                final int w = previewW, h = previewH;
                Handler hd = scannerHandler;
                if (hd != null) hd.post(() -> decodeFrame(frame, w, h));
            });
            camera = cam;
            scanning = true;
            cam.startPreview();
        } catch (Throwable t) {
            releaseCamera();
            setStatus("دوربین باز نشد. نشانی IP رایانه را که روی صفحهٔ آن نوشته شده دستی وارد کن.");
        }
    }

    /** Decodes one camera preview frame (YUV420 planar: the Y plane is the grayscale image). */
    private void decodeFrame(byte[] yuv, int w, int h) {
        if (!scanning || qrHandled || w <= 0 || h <= 0 || yuv.length < w * h) return;
        try {
            if (qrReader == null) {
                qrReader = new MultiFormatReader();
                Map<DecodeHintType, Object> hints = new EnumMap<>(DecodeHintType.class);
                hints.put(DecodeHintType.POSSIBLE_FORMATS, java.util.Collections.singletonList(BarcodeFormat.QR_CODE));
                hints.put(DecodeHintType.TRY_HARDER, Boolean.TRUE);
                qrReader.setHints(hints);
            }
            PlanarYUVLuminanceSource src = new PlanarYUVLuminanceSource(yuv, w, h, 0, 0, w, h, false);
            BinaryBitmap bb = new BinaryBitmap(new HybridBinarizer(src));
            Result r = qrReader.decodeWithState(bb);
            if (r == null) return;
            final InetSocketAddress target = parsePolLink(r.getText());
            if (target == null) return; // some other QR code: keep looking
            if (qrHandled) return;
            qrHandled = true;
            runOnUiThread(() -> onQrFound(target));
        } catch (NotFoundException e) {
            // no code in this frame yet
        } catch (Throwable ignored) {
        } finally {
            try { if (qrReader != null) qrReader.reset(); } catch (Throwable ignored) { }
        }
    }

    private void onQrFound(InetSocketAddress target) {
        closeScanner();
        if (isFinishing()) return;
        ipInput.setText(target.getHostString());
        setStatus("QR خوانده شد؛ در حال اتصال به " + target.getHostString() + "…");
        stopAll();
        bindWifi(false);
        io.execute(() -> connectTo(target));
    }

    private void releaseCamera() {
        scanning = false;
        Camera cam = camera;
        camera = null;
        try {
            if (cam != null) {
                cam.setPreviewCallback(null);
                cam.stopPreview();
                cam.release();
            }
        } catch (Throwable ignored) { }
        HandlerThread t = scannerThread;
        scannerThread = null;
        scannerHandler = null;
        try { if (t != null) t.quitSafely(); } catch (Throwable ignored) { }
    }

    /** Stops scanning, releases the camera and removes the preview layer. Safe to call anytime. */
    private void closeScanner() {
        releaseCamera();
        FrameLayout overlay = scannerOverlay;
        scannerOverlay = null;
        if (overlay != null) {
            try {
                ViewParent p = overlay.getParent();
                if (p instanceof ViewGroup) ((ViewGroup) p).removeView(overlay);
            } catch (Throwable ignored) { }
        }
    }

    /** Corner brackets marking the area where the QR code should sit. */
    private final class FinderView extends View {
        private final Paint frame = new Paint(Paint.ANTI_ALIAS_FLAG);

        FinderView(Context c) {
            super(c);
            frame.setStyle(Paint.Style.STROKE);
            frame.setStrokeCap(Paint.Cap.ROUND);
            frame.setStrokeJoin(Paint.Join.ROUND);
            frame.setColor(Color.WHITE);
        }

        @Override
        protected void onDraw(Canvas canvas) {
            int w = getWidth(), h = getHeight();
            if (w <= 0 || h <= 0) return;
            float side = Math.min(w, h) * 0.66f;
            float l = (w - side) / 2f, t = (h - side) / 2f, r = (w + side) / 2f, b = (h + side) / 2f;
            float arm = side * 0.16f;
            float cr = side * 0.08f;
            frame.setStrokeWidth(Math.max(dp(3), side * 0.018f));

            canvas.drawLine(l, t + cr, l, t + arm, frame);
            canvas.drawLine(l + cr, t, l + arm, t, frame);
            canvas.drawArc(new RectF(l, t, l + cr * 2, t + cr * 2), 180, 90, false, frame);

            canvas.drawLine(r, t + cr, r, t + arm, frame);
            canvas.drawLine(r - cr, t, r - arm, t, frame);
            canvas.drawArc(new RectF(r - cr * 2, t, r, t + cr * 2), 270, 90, false, frame);

            canvas.drawLine(r, b - cr, r, b - arm, frame);
            canvas.drawLine(r - cr, b, r - arm, b, frame);
            canvas.drawArc(new RectF(r - cr * 2, b - cr * 2, r, b), 0, 90, false, frame);

            canvas.drawLine(l, b - cr, l, b - arm, frame);
            canvas.drawLine(l + cr, b, l + arm, b, frame);
            canvas.drawArc(new RectF(l, b - cr * 2, l + cr * 2, b), 90, 90, false, frame);
        }
    }

    /** Accepts pol://<ip>:<port> and the older pul://<ip>:<port> (the code the Windows app shows in receive mode). */
    private static InetSocketAddress parsePolLink(String text) {
        if (text == null) return null;
        String t = text.trim();
        String lower = t.toLowerCase(java.util.Locale.US);
        if (lower.startsWith("pol://")) t = t.substring(6);
        else if (lower.startsWith("pul://")) t = t.substring(6);
        else return null;
        int slash = t.indexOf('/');
        if (slash >= 0) t = t.substring(0, slash);
        String host = t;
        int port = TCP_PORT;
        int colon = t.lastIndexOf(':');
        if (colon > 0) {
            host = t.substring(0, colon);
            try {
                port = Integer.parseInt(t.substring(colon + 1));
            } catch (NumberFormatException e) {
                return null;
            }
            if (port <= 0 || port > 65535) return null;
        }
        host = host.trim();
        if (host.length() == 0 || host.contains(" ") || host.contains("/")) return null;
        return new InetSocketAddress(host, port);
    }

    /* ------------------------------------------------------------- Settings */

    /** Full-screen settings layer on top of the main screen (theme, screen/log options, storage, about). */
    private void showSettings() {
        closeScanner();
        if (settingsOverlay != null) return;
        ScrollView sc = new ScrollView(this);
        sc.setBackgroundColor(C_PAPER);
        sc.setFillViewport(true);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        root.setPadding(dp(16), dp(18), dp(16), dp(28));
        root.setBackgroundColor(C_PAPER);

        LinearLayout head = new LinearLayout(this);
        head.setOrientation(LinearLayout.HORIZONTAL);
        head.setGravity(Gravity.CENTER_VERTICAL);
        TextView title = new TextView(this);
        title.setText("تنظیمات");
        title.setTextSize(22);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        title.setTextColor(C_INK);
        head.addView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        Button close = smallChip("بستن", C_INK);
        close.setOnClickListener(v -> hideSettings());
        head.addView(close);
        root.addView(head, lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 0));

        LinearLayout look = card();
        look.addView(cardTitle("ظاهر"));
        look.addView(toggleRow("تم تیره", darkTheme, on -> {
            savePref("dark", on);
            recreate(); // rebuilds the screen with the new palette
        }));
        root.addView(look, lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 14));

        LinearLayout opts = card();
        opts.addView(cardTitle("نمایش"));
        opts.addView(toggleRow("صفحه هنگام انتقال روشن بماند", keepScreenOn, on -> {
            keepScreenOn = on;
            savePref("keepOn", on);
            if (on) getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
            else getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        }));
        opts.addView(toggleRow("نمایش گزارش رویدادها", showLog, on -> {
            showLog = on;
            savePref("showLog", on);
            if (!on) logText.setVisibility(View.GONE);
        }));
        root.addView(opts, lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 10));

        LinearLayout store = card();
        store.addView(cardTitle("محل ذخیره"));
        TextView path = note("فایل‌های دریافتی در پوشهٔ Download/Pol حافظهٔ گوشی ذخیره می‌شوند و در گالری همین برنامه نشان داده می‌شوند. فایل‌های قدیمی‌تر پوشهٔ Download/Pul هم در گالری دیده می‌شوند.", 13f);
        path.setPadding(dp(2), 0, dp(2), dp(2));
        store.addView(path);
        root.addView(store, lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 10));

        LinearLayout about = card();
        about.addView(cardTitle("درباره"));
        TextView ab = note("پُل نسخهٔ " + fa(APP_VERSION) + "\nانتقال مستقیم فایل روی وای‌فای یا هات‌اسپات محلی، بدون اینترنت، بدون حساب کاربری و بدون تبلیغات.", 13f);
        ab.setPadding(dp(2), 0, dp(2), dp(2));
        about.addView(ab);
        root.addView(about, lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, 10));

        sc.addView(root);
        settingsOverlay = sc;
        ViewGroup content = findViewById(android.R.id.content);
        content.addView(sc, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
    }

    private void hideSettings() {
        if (settingsOverlay == null) return;
        try {
            ViewParent p = settingsOverlay.getParent();
            if (p instanceof ViewGroup) ((ViewGroup) p).removeView(settingsOverlay);
        } catch (Throwable ignored) { }
        settingsOverlay = null;
    }

    @Override
    public void onBackPressed() {
        if (settingsOverlay != null) {
            hideSettings();
            return;
        }
        if (scannerOverlay != null) {
            closeScanner();
            return;
        }
        super.onBackPressed();
    }

    /* ------------------------------------------------------- Received files */

    private static long parseLongSafe(String s) {
        try {
            return Long.parseLong(s);
        } catch (Exception e) {
            return 0;
        }
    }

    private static String sizeText(long bytes) {
        if (bytes < 1024) return fa(bytes + " بایت");
        if (bytes < 1024 * 1024) return fa(String.format(java.util.Locale.US, "%.1f", bytes / 1024.0)) + " کیلوبایت";
        if (bytes < 1024L * 1024 * 1024) return fa(String.format(java.util.Locale.US, "%.1f", bytes / 1048576.0)) + " مگابایت";
        return fa(String.format(java.util.Locale.US, "%.2f", bytes / 1073741824.0)) + " گیگابایت";
    }

    private static final String[] IMAGE_EXT = { "png", "jpg", "jpeg", "bmp", "gif", "webp", "heic", "heif", "ico", "tif", "tiff" };
    private static final String[] TEXT_EXT = { "txt", "md", "csv", "log", "json", "xml", "html", "htm", "css", "js", "ini", "yml", "yaml", "java", "kt", "py", "bat", "cmd", "conf", "srt", "vtt", "sh" };

    private static String extensionOf(String name) {
        int dot = name == null ? -1 : name.lastIndexOf('.');
        return dot > 0 && dot < name.length() - 1 ? name.substring(dot + 1).toLowerCase(java.util.Locale.US) : "";
    }

    private static boolean inList(String[] list, String value) {
        for (String s : list) if (s.equals(value)) return true;
        return false;
    }

    private static Uri rowUri(String[] row) {
        return ContentUris.withAppendedId(MediaStore.Downloads.EXTERNAL_CONTENT_URI, Long.parseLong(row[0]));
    }

    private void refreshFiles() {
        io.execute(() -> {
            final List<String[]> rows = new ArrayList<>();
            try {
                if (Build.VERSION.SDK_INT >= 29) {
                    String[] proj = {
                            MediaStore.Downloads._ID,
                            MediaStore.Downloads.DISPLAY_NAME,
                            MediaStore.Downloads.SIZE
                    };
                    String[] args = {
                            Environment.DIRECTORY_DOWNLOADS + "/" + SAVE_FOLDER + "%",
                            Environment.DIRECTORY_DOWNLOADS + "/" + LEGACY_FOLDER + "%"
                    };
                    try (Cursor c = getContentResolver().query(
                            MediaStore.Downloads.EXTERNAL_CONTENT_URI, proj,
                            MediaStore.Downloads.RELATIVE_PATH + " LIKE ? OR " + MediaStore.Downloads.RELATIVE_PATH + " LIKE ?", args,
                            MediaStore.Downloads.DATE_MODIFIED + " DESC")) {
                        if (c != null) {
                            while (c.moveToNext()) {
                                String n = c.getString(1);
                                if (n == null) continue;
                                long id = c.getLong(0);
                                long sz = c.isNull(2) ? 0 : c.getLong(2);
                                rows.add(new String[] { String.valueOf(id), n, String.valueOf(sz) });
                            }
                        }
                    }
                } else {
                    List<File> all = new ArrayList<>();
                    for (String folder : new String[] { SAVE_FOLDER, LEGACY_FOLDER }) {
                        File dir = new File(getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS), folder);
                        File[] fs = dir.listFiles();
                        if (fs != null) all.addAll(Arrays.asList(fs));
                    }
                    java.util.Collections.sort(all, (a, b) -> Long.compare(b.lastModified(), a.lastModified()));
                    for (File f : all) {
                        if (f.isFile()) {
                            rows.add(new String[] { f.getAbsolutePath(), f.getName(), String.valueOf(f.length()) });
                        }
                    }
                }
            } catch (Throwable ignored) { }
            runOnUiThread(() -> renderFiles(rows));
        });
    }

    /** Gallery: three columns of tiles; tapping a tile opens the in-app preview. */
    private void renderFiles(List<String[]> rows) {
        if (filesBox == null) return;
        filesBox.removeAllViews();
        fileRows.clear();
        fileRows.addAll(rows);
        filesTitle.setText(rows.isEmpty()
                ? "فایل‌های دریافتی"
                : "فایل‌های دریافتی (" + fa(String.valueOf(rows.size())) + ")");
        if (rows.isEmpty()) {
            LinearLayout emptyCard = card();
            TextView empty = note("هنوز فایلی دریافت نشده است؛ فایل‌های دریافتی اینجا به شکل گالری نشان داده می‌شوند و می‌توانی پیش‌نمایش ببینی، باز کنی یا حذفشان کنی.", 13.5f);
            empty.setPadding(dp(2), dp(4), dp(2), dp(4));
            emptyCard.addView(empty);
            filesBox.addView(emptyCard);
            return;
        }
        final int cols = 3;
        for (int i = 0; i < rows.size(); i += cols) {
            LinearLayout rowView = new LinearLayout(this);
            rowView.setOrientation(LinearLayout.HORIZONTAL);
            rowView.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
            for (int c = 0; c < cols; c++) {
                int idx = i + c;
                if (idx < rows.size()) rowView.addView(makeTile(rows.get(idx)));
                else rowView.addView(spacerTile());
            }
            filesBox.addView(rowView);
        }
    }

    private View spacerTile() {
        View v = new View(this);
        LinearLayout.LayoutParams tlp = new LinearLayout.LayoutParams(0, 1, 1f);
        tlp.setMargins(dp(5), 0, dp(5), 0);
        v.setLayoutParams(tlp);
        return v;
    }

    private View makeTile(final String[] row) {
        final String name = row[1];
        String ext = extensionOf(name);

        LinearLayout tile = new LinearLayout(this);
        tile.setOrientation(LinearLayout.VERTICAL);
        LinearLayout.LayoutParams tlp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        int gap = dp(5);
        tlp.setMargins(gap, gap, gap, gap);
        tile.setLayoutParams(tlp);
        tile.setPadding(dp(6), dp(6), dp(6), dp(8));
        GradientDrawable bg = roundBg(C_SURFACE, 14);
        bg.setStroke(Math.max(1, dp(1)), C_LINE);
        tile.setBackground(bg);
        tile.setClickable(true);
        tile.setOnClickListener(v -> showPreview(row));

        FrameLayout thumbBox = new FrameLayout(this);
        thumbBox.setBackground(roundBg(C_CHIP, 10));
        tile.addView(thumbBox, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(96)));

        if (inList(IMAGE_EXT, ext)) {
            ImageView iv = new ImageView(this);
            iv.setScaleType(ImageView.ScaleType.CENTER_CROP);
            final String tag = name + "|" + row[0];
            iv.setTag(tag);
            thumbBox.addView(iv, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
            loadThumb(row, iv, tag, dp(220));
        } else {
            TextView letter = new TextView(this);
            letter.setText(ext.length() > 0 ? ext.toUpperCase(java.util.Locale.US) : "FILE");
            letter.setTextSize(ext.length() > 4 ? 15 : 18);
            letter.setTypeface(Typeface.DEFAULT_BOLD);
            letter.setTextColor(C_COBALT);
            letter.setGravity(Gravity.CENTER);
            thumbBox.addView(letter, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        }

        TextView nm = new TextView(this);
        nm.setText(name);
        nm.setTextSize(12.5f);
        nm.setTextColor(C_INK);
        nm.setMaxLines(2);
        nm.setEllipsize(TextUtils.TruncateAt.MIDDLE);
        nm.setPadding(dp(2), dp(6), dp(2), 0);
        tile.addView(nm);

        TextView sz = new TextView(this);
        sz.setText(sizeText(parseLongSafe(row[2])));
        sz.setTextSize(11f);
        sz.setTextColor(C_MUTED);
        sz.setPadding(dp(2), dp(2), dp(2), 0);
        tile.addView(sz);
        return tile;
    }

    private static Bitmap decodeScaled(String path, int maxPx) {
        try {
            BitmapFactory.Options bounds = new BitmapFactory.Options();
            bounds.inJustDecodeBounds = true;
            BitmapFactory.decodeFile(path, bounds);
            int maxSide = Math.max(bounds.outWidth, bounds.outHeight);
            int sample = 1;
            while (maxSide / (sample * 2) >= maxPx) sample *= 2;
            BitmapFactory.Options opts = new BitmapFactory.Options();
            opts.inSampleSize = sample;
            return BitmapFactory.decodeFile(path, opts);
        } catch (Throwable t) {
            return null;
        }
    }

    @SuppressWarnings("deprecation")
    private void loadThumb(final String[] row, final ImageView iv, final String tag, final int px) {
        io.execute(() -> {
            Bitmap bmp = null;
            try {
                if (Build.VERSION.SDK_INT >= 29) {
                    bmp = getContentResolver().loadThumbnail(rowUri(row), new Size(px, px), null);
                } else {
                    bmp = decodeScaled(row[0], px);
                }
            } catch (Throwable ignored) { }
            if (bmp == null) return;
            final Bitmap out = bmp;
            runOnUiThread(() -> {
                if (tag.equals(iv.getTag())) {
                    iv.setImageBitmap(out);
                    // rounded corners on the thumbnail (API 21+)
                    iv.setClipToOutline(true);
                    iv.setOutlineProvider(android.view.ViewOutlineProvider.BACKGROUND);
                    GradientDrawable clip = roundBg(Color.TRANSPARENT, 10);
                    iv.setBackground(clip);
                }
            });
        });
    }

    private static String readTextRow(Context ctx, String[] row, int maxBytes) {
        InputStream is = null;
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                is = ctx.getContentResolver().openInputStream(rowUri(row));
            } else {
                is = new java.io.FileInputStream(row[0]);
            }
            if (is == null) return null;
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            byte[] buf = new byte[8192];
            int r;
            while ((r = is.read(buf)) != -1 && out.size() < maxBytes) {
                out.write(buf, 0, Math.min(r, maxBytes - out.size()));
            }
            return new String(out.toByteArray(), StandardCharsets.UTF_8);
        } catch (Throwable t) {
            return null;
        } finally {
            try { if (is != null) is.close(); } catch (Throwable ignored) { }
        }
    }

    private Bitmap loadPreviewBitmap(String[] row) {
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                Bitmap b = getContentResolver().loadThumbnail(rowUri(row), new Size(1280, 1280), null);
                if (b != null) return b;
            }
            return decodeScaled(row[0], 1200);
        } catch (Throwable t) {
            return null;
        }
    }

    private Button primarySmall(String label) {
        Button b = button(label, C_COBALT, Color.WHITE);
        b.setTextSize(13.5f);
        b.setPadding(dp(10), 0, dp(10), 0);
        b.setMinWidth(0);
        b.setMinimumWidth(0);
        b.setLayoutParams(new LinearLayout.LayoutParams(0, dp(42), 1f));
        return b;
    }

    /** In-app preview: the picture itself, the text of small text files, or a short note. */
    private void showPreview(final String[] row) {
        final String name = row[1];
        String ext = extensionOf(name);
        long size = parseLongSafe(row[2]);

        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setBackgroundColor(C_SURFACE);
        box.setPadding(dp(16), dp(14), dp(16), dp(12));

        TextView title = new TextView(this);
        title.setText(name);
        title.setTextSize(15);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        title.setTextColor(C_INK);
        title.setMaxLines(2);
        title.setEllipsize(TextUtils.TruncateAt.MIDDLE);
        box.addView(title);

        TextView meta = new TextView(this);
        meta.setText(sizeText(size));
        meta.setTextSize(12);
        meta.setTextColor(C_MUTED);
        meta.setPadding(0, dp(2), 0, dp(10));
        box.addView(meta);

        if (inList(IMAGE_EXT, ext)) {
            final ImageView iv = new ImageView(this);
            iv.setScaleType(ImageView.ScaleType.FIT_CENTER);
            iv.setBackground(roundBg(C_CHIP, 12));
            box.addView(iv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(280)));
            io.execute(() -> {
                final Bitmap b = loadPreviewBitmap(row);
                if (b != null) runOnUiThread(() -> iv.setImageBitmap(b));
            });
        } else if (inList(TEXT_EXT, ext) && size <= 200 * 1024) {
            final TextView text = new TextView(this);
            text.setTextSize(12.5f);
            text.setTextColor(C_INK);
            text.setTypeface(Typeface.MONOSPACE);
            text.setTextIsSelectable(true);
            text.setPadding(dp(10), dp(10), dp(10), dp(10));
            text.setBackground(roundBg(C_FIELD, 12));
            text.setText("در حال خواندن…");
            ScrollView sv = new ScrollView(this);
            sv.addView(text);
            box.addView(sv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(250)));
            final Context appCtx = getApplicationContext();
            io.execute(() -> {
                final String content = readTextRow(appCtx, row, 200 * 1024);
                runOnUiThread(() -> text.setText(content == null ? "متن این فایل خوانده نشد." : content));
            });
        } else {
            TextView info = note("پیش‌نمایشی برای این نوع فایل نیست؛ می‌توانی آن را با برنامهٔ دیگری باز کنی.", 13.5f);
            info.setPadding(0, dp(6), 0, dp(10));
            box.addView(info);
        }

        LinearLayout actions = new LinearLayout(this);
        actions.setOrientation(LinearLayout.HORIZONTAL);
        actions.setPadding(0, dp(12), 0, 0);
        Button open = primarySmall("باز کردن");
        Button del = smallChip("حذف", C_DANGER);
        del.setBackground(roundBg(C_DANGER_SOFT, 11));
        del.setLayoutParams(new LinearLayout.LayoutParams(0, dp(42), 1f));
        Button close = smallChip("بستن", C_INK);
        close.setLayoutParams(new LinearLayout.LayoutParams(0, dp(42), 1f));
        LinearLayout.LayoutParams gapLp = new LinearLayout.LayoutParams(dp(8), 1);
        actions.addView(open);
        actions.addView(new View(this), gapLp);
        actions.addView(del);
        actions.addView(new View(this), new LinearLayout.LayoutParams(dp(8), 1));
        actions.addView(close);
        box.addView(actions);

        final AlertDialog dlg = new AlertDialog.Builder(this, dialogTheme()).setView(box).create();
        open.setOnClickListener(v -> {
            dlg.dismiss();
            openReceived(row);
        });
        del.setOnClickListener(v -> {
            dlg.dismiss();
            confirmDelete(row);
        });
        close.setOnClickListener(v -> dlg.dismiss());
        dlg.show();
    }

    private int dialogTheme() {
        return darkTheme ? android.R.style.Theme_Material_Dialog : android.R.style.Theme_Material_Light_Dialog_Alert;
    }

    private void confirmDelete(final String[] row) {
        new AlertDialog.Builder(this, dialogTheme())
                .setTitle("حذف فایل")
                .setMessage("فایل «" + row[1] + "» حذف شود؟")
                .setPositiveButton("حذف", (d, w) -> deleteReceived(row))
                .setNegativeButton("انصراف", null)
                .show();
    }

    private static String mimeOf(String name) {
        String clean = name == null ? "" : name;
        int dot = clean.lastIndexOf('.');
        if (dot > 0 && dot < clean.length() - 1) {
            String m = MimeTypeMap.getSingleton().getMimeTypeFromExtension(clean.substring(dot + 1).toLowerCase(java.util.Locale.US));
            if (m != null && m.length() > 0) return m;
        }
        return "*/*";
    }

    private void openReceived(String[] row) {
        try {
            Uri uri;
            if (Build.VERSION.SDK_INT >= 29) {
                uri = ContentUris.withAppendedId(MediaStore.Downloads.EXTERNAL_CONTENT_URI, Long.parseLong(row[0]));
            } else {
                uri = Uri.parse("content://ir.pul.transfer.files/" + Uri.encode(row[1]));
            }
            Intent i = new Intent(Intent.ACTION_VIEW);
            i.setDataAndType(uri, mimeOf(row[1]));
            i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_ACTIVITY_NEW_TASK);
            startActivity(i);
        } catch (Throwable t) {
            Toast.makeText(this, "برنامه‌ای برای باز کردن این نوع فایل پیدا نشد.", Toast.LENGTH_SHORT).show();
        }
    }

    private void deleteReceived(String[] row) {
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                Uri uri = ContentUris.withAppendedId(MediaStore.Downloads.EXTERNAL_CONTENT_URI, Long.parseLong(row[0]));
                getContentResolver().delete(uri, null, null);
            } else {
                File f = new File(row[0]);
                if (f.isFile()) f.delete();
            }
        } catch (Throwable ignored) { }
        refreshFiles();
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
        releaseTransferLocks();
        try { if (server != null) server.close(); } catch (IOException ignored) { }
        try { if (discovery != null) discovery.close(); } catch (Throwable ignored) { }
        try { if (socket != null) socket.close(); } catch (IOException ignored) { }
        server = null;
        discovery = null;
        socket = null;
        in = null;
        out = null;
        runOnUiThread(() -> {
            sessionCard.setVisibility(View.GONE);
            codeText.setVisibility(View.GONE);
            addrText.setVisibility(View.GONE);
            authRow.setVisibility(View.GONE);
            pickRow.setVisibility(View.GONE);
        });
    }
}
