using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace Pol;

/// <summary>User preferences stored in %APPDATA%\Pol\settings.ini (simple key=value lines).</summary>
sealed class AppSettings
{
    /// <summary>The settings loaded in Program.Main before the palette is chosen.</summary>
    public static AppSettings Current = new AppSettings();

    public string SaveDir = "";
    public bool Dark;
    public bool ShowLog = true;
    public bool ConfirmDelete = true;

    public static AppSettings Load()
    {
        var s = new AppSettings();
        try
        {
            var path = SettingsPath;
            if (File.Exists(path))
            {
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq).Trim();
                    string v = raw.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "SaveDir": s.SaveDir = v; break;
                        case "Dark": s.Dark = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                        case "ShowLog": s.ShowLog = !(v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase)); break;
                        case "ConfirmDelete": s.ConfirmDelete = !(v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase)); break;
                    }
                }
            }
        }
        catch { }
        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            var sb = new StringBuilder();
            sb.AppendLine("SaveDir=" + (SaveDir ?? ""));
            sb.AppendLine("Dark=" + (Dark ? "1" : "0"));
            sb.AppendLine("ShowLog=" + (ShowLog ? "1" : "0"));
            sb.AppendLine("ConfirmDelete=" + (ConfirmDelete ? "1" : "0"));
            File.WriteAllText(SettingsPath, sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }

    public static string DefaultSaveDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Pol");

    /// <summary>Where the app used to save before the rename; still listed so old files stay reachable.</summary>
    public static string LegacySaveDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Pul");

    public string EffectiveSaveDir =>
        string.IsNullOrWhiteSpace(SaveDir) ? DefaultSaveDir : SaveDir.Trim();

    static string SettingsDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pol");
    static string SettingsPath => Path.Combine(SettingsDir, "settings.ini");
}

/// <summary>Settings window: save folder, light/dark theme, options, firewall helper and about.</summary>
sealed class SettingsDialog : Form
{
    const int CardW = 516;
    const int InnerW = 484;

    readonly AppSettings s;
    readonly Label dirLabel = new();
    readonly RoundButton lightBtn = new();
    readonly RoundButton darkBtn = new();
    readonly RoundButton logToggle = new();
    readonly RoundButton confirmToggle = new();
    readonly RoundButton firewallBtn = new();

    public bool RestartRequested { get; private set; }

    public SettingsDialog(AppSettings settings)
    {
        s = settings;
        Text = "تنظیمات پل";
        RightToLeft = RightToLeft.Yes;
        Font = new Font("Segoe UI", 10.5f);
        BackColor = Theme.Paper;
        ForeColor = Theme.Ink;
        ClientSize = new Size(548, 780);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = true;
        KeyDown += (x, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        var root = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(14, 12, 14, 16),
            BackColor = Theme.Paper,
        };

        var heading = MakeLabel("تنظیمات", 16f, Theme.Ink, true);
        heading.Width = CardW;
        heading.Height = 34;
        heading.Margin = new Padding(2, 0, 0, 8);
        root.Controls.Add(heading);

        /* ---------- save folder ---------- */
        var saveCard = NewCard();
        saveCard.Controls.Add(SectionTitle("محل ذخیرهٔ فایل‌های دریافتی"));
        dirLabel.AutoSize = false;
        dirLabel.Width = InnerW;
        dirLabel.Height = 44;
        dirLabel.ForeColor = Theme.Muted;
        dirLabel.BackColor = Theme.Surface;
        dirLabel.Font = new Font("Segoe UI", 9.5f);
        dirLabel.TextAlign = ContentAlignment.MiddleRight;
        dirLabel.AutoEllipsis = true;
        dirLabel.Margin = new Padding(0, 0, 0, 8);
        saveCard.Controls.Add(dirLabel);

        var saveBar = NewRow();
        AddChip(saveBar, "تغییر پوشه…", 116, ChangeFolder);
        AddChip(saveBar, "پوشهٔ پیش‌فرض", 124, () => { s.SaveDir = ""; s.Save(); UpdateDir(); });
        AddChip(saveBar, "باز کردن پوشه", 124, OpenFolder);
        saveCard.Controls.Add(saveBar);
        root.Controls.Add(saveCard);

        /* ---------- appearance ---------- */
        var themeCard = NewCard();
        themeCard.Controls.Add(SectionTitle("تم"));
        var themeNote = MakeLabel("تم را انتخاب کن؛ برای اعمال، برنامه یک بار دوباره باز می‌شود.", 9.5f, Theme.Muted, false);
        themeNote.AutoSize = false;
        themeNote.Width = InnerW;
        themeNote.Height = 24;
        themeNote.BackColor = Theme.Surface;
        themeNote.Margin = new Padding(0, 0, 0, 8);
        themeCard.Controls.Add(themeNote);
        var themeBar = NewRow();
        StyleToggle(lightBtn, "روشن", 120);
        lightBtn.Click += (x, e) => PickTheme(false);
        themeBar.Controls.Add(lightBtn);
        StyleToggle(darkBtn, "تیره", 120);
        darkBtn.Margin = new Padding(8, 0, 0, 0);
        darkBtn.Click += (x, e) => PickTheme(true);
        themeBar.Controls.Add(darkBtn);
        themeCard.Controls.Add(themeBar);
        root.Controls.Add(themeCard);

        /* ---------- options ---------- */
        var optCard = NewCard();
        optCard.Controls.Add(SectionTitle("گزینه‌ها"));
        optCard.Controls.Add(ToggleRow("نمایش گزارش رویدادها", logToggle, () =>
        {
            s.ShowLog = !s.ShowLog;
            s.Save();
            UpdateToggles();
        }));
        optCard.Controls.Add(ToggleRow("تأیید قبل از حذف فایل", confirmToggle, () =>
        {
            s.ConfirmDelete = !s.ConfirmDelete;
            s.Save();
            UpdateToggles();
        }));
        root.Controls.Add(optCard);

        /* ---------- firewall ---------- */
        var netCard = NewCard();
        netCard.Controls.Add(SectionTitle("شبکه و فایروال ویندوز"));
        var fwNote = MakeLabel("اگر ویندوز هر بار پنجرهٔ مجوز اتصال نشان می‌دهد، این دکمه دو قاعدهٔ دائمی برای پورت‌های ۴۷۸۲۰ (TCP) و ۴۷۸۲۱ (UDP) روی همهٔ شبکه‌ها اضافه می‌کند. ویندوز یک بار اجازهٔ مدیر (UAC) می‌خواهد.", 9.5f, Theme.Muted, false);
        fwNote.AutoSize = false;
        fwNote.Width = InnerW;
        fwNote.Height = 50;
        fwNote.BackColor = Theme.Surface;
        fwNote.Margin = new Padding(0, 0, 0, 8);
        netCard.Controls.Add(fwNote);
        firewallBtn.Text = "رفع هشدار فایروال";
        firewallBtn.Width = InnerW;
        firewallBtn.Height = 42;
        firewallBtn.BackColor = Theme.Surface;
        firewallBtn.Fill = Theme.Chip;
        firewallBtn.FillHover = Theme.ChipHover;
        firewallBtn.FillDown = Theme.ChipDown;
        firewallBtn.ForeColor = Theme.Ink;
        firewallBtn.Edge = Theme.ChipEdge;
        firewallBtn.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        firewallBtn.Radius = 11;
        firewallBtn.Margin = new Padding(0);
        firewallBtn.Click += (x, e) => FixFirewall();
        netCard.Controls.Add(firewallBtn);
        root.Controls.Add(netCard);

        /* ---------- about ---------- */
        var aboutCard = NewCard();
        aboutCard.Controls.Add(SectionTitle("درباره"));
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        var about = MakeLabel("پُل نسخهٔ " + MainForm.Fa((ver?.Major ?? 1) + "." + (ver?.Minor ?? 0)) +
            "\nانتقال مستقیم فایل روی وای‌فای یا هات‌اسپات محلی، بدون اینترنت و بدون حساب کاربری.", 9.5f, Theme.Muted, false);
        about.AutoSize = false;
        about.Width = InnerW;
        about.Height = 46;
        about.BackColor = Theme.Surface;
        about.Margin = new Padding(0);
        aboutCard.Controls.Add(about);
        root.Controls.Add(aboutCard);

        Controls.Add(root);

        UpdateDir();
        UpdateToggles();
    }

    /* ---------------------------------------------------------------- pieces */

    static Label MakeLabel(string text, float size, Color color, bool bold)
    {
        return new Label
        {
            Text = text,
            AutoSize = false,
            ForeColor = color,
            BackColor = Theme.Surface,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(0),
        };
    }

    Label SectionTitle(string text)
    {
        var l = MakeLabel(text, 11f, Theme.Ink, true);
        l.Width = InnerW;
        l.Height = 26;
        l.Margin = new Padding(0, 0, 0, 6);
        return l;
    }

    CardPanel NewCard()
    {
        var c = new CardPanel
        {
            Width = CardW,
            Padding = new Padding(16, 12, 16, 12),
            Margin = new Padding(0, 0, 0, 10),
        };
        return c;
    }

    FlowLayoutPanel NewRow()
    {
        return new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            BackColor = Theme.Surface,
            Margin = new Padding(0),
        };
    }

    void AddChip(FlowLayoutPanel row, string text, int width, Action onClick)
    {
        var b = new RoundButton(text, Theme.Chip, Theme.ChipHover, Theme.ChipDown, Theme.Ink, Theme.ChipEdge)
        {
            Width = width,
            Height = 36,
            BackColor = Theme.Surface,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Radius = 11,
            Margin = new Padding(0, 0, 8, 0),
        };
        b.Click += (x, e) => onClick();
        row.Controls.Add(b);
    }

    void StyleToggle(RoundButton b, string text, int width)
    {
        b.Text = text;
        b.Width = width;
        b.Height = 38;
        b.BackColor = Theme.Surface;
        b.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        b.Radius = 11;
        b.Margin = new Padding(0);
    }

    void PaintToggle(RoundButton b, bool on)
    {
        if (on)
        {
            b.Fill = Theme.Cobalt;
            b.FillHover = Theme.CobaltHover;
            b.FillDown = Theme.CobaltDown;
            b.ForeColor = Color.White;
            b.Edge = Color.Empty;
        }
        else
        {
            b.Fill = Theme.Chip;
            b.FillHover = Theme.ChipHover;
            b.FillDown = Theme.ChipDown;
            b.ForeColor = Theme.Ink;
            b.Edge = Theme.ChipEdge;
        }
        b.Invalidate();
    }

    Control ToggleRow(string label, RoundButton toggle, Action onClick)
    {
        var row = new Panel
        {
            Width = InnerW,
            Height = 46,
            BackColor = Theme.Surface,
            Margin = new Padding(0, 0, 0, 4),
        };
        var l = MakeLabel(label, 10f, Theme.Ink, false);
        l.Width = InnerW - 104;
        l.Height = 46;
        l.Left = 100;
        l.Top = 0;
        row.Controls.Add(l);
        StyleToggle(toggle, "", 92);
        toggle.Height = 36;
        toggle.Left = 0;
        toggle.Top = 5;
        toggle.Click += (x, e) => onClick();
        row.Controls.Add(toggle);
        return row;
    }

    void UpdateToggles()
    {
        logToggle.Text = s.ShowLog ? "روشن" : "خاموش";
        PaintToggle(logToggle, s.ShowLog);
        confirmToggle.Text = s.ConfirmDelete ? "روشن" : "خاموش";
        PaintToggle(confirmToggle, s.ConfirmDelete);
        PaintToggle(lightBtn, !s.Dark);
        PaintToggle(darkBtn, s.Dark);
    }

    void UpdateDir() => dirLabel.Text = s.EffectiveSaveDir;

    /* ---------------------------------------------------------------- actions */

    void ChangeFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "پوشه‌ای که فایل‌های دریافتی در آن ذخیره شوند",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = Directory.Exists(s.EffectiveSaveDir) ? s.EffectiveSaveDir : "",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            s.SaveDir = dlg.SelectedPath;
            s.Save();
            UpdateDir();
        }
    }

    void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(s.EffectiveSaveDir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + s.EffectiveSaveDir + "\"") { UseShellExecute = true });
        }
        catch { }
    }

    void PickTheme(bool dark)
    {
        if (s.Dark == dark) return;
        s.Dark = dark;
        s.Save();
        UpdateToggles();
        RestartRequested = true;
        DialogResult = DialogResult.OK;
        Close();
    }

    void FixFirewall()
    {
        // One elevated cmd runs both rules for every profile, replacing earlier copies so
        // repeated clicks do not pile up duplicates. Port-based rules work regardless of
        // where Pol.exe lives (the single-file EXE unpacks itself to a temp folder).
        const string script =
            "/c netsh advfirewall firewall delete rule name=\"Pol TCP 47820\" >nul 2>&1 & " +
            "netsh advfirewall firewall add rule name=\"Pol TCP 47820\" dir=in action=allow protocol=TCP localport=47820 profile=any & " +
            "netsh advfirewall firewall delete rule name=\"Pol UDP 47821\" >nul 2>&1 & " +
            "netsh advfirewall firewall add rule name=\"Pol UDP 47821\" dir=in action=allow protocol=UDP localport=47821 profile=any";
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", script)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            MessageBox.Show(this,
                "اگر پنجرهٔ اجازهٔ ویندوز (UAC) را تأیید کردی، قواعد فایروال اضافه شد و دیگر نباید هنگام دریافت فایل پنجرهٔ مجوز ببینی.",
                "فایروال ویندوز", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Win32Exception)
        {
            MessageBox.Show(this, "بدون اجازهٔ مدیر نمی‌شود قواعد فایروال را اضافه کرد.", "فایروال ویندوز",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "قواعد فایروال اضافه نشد: " + ex.Message, "فایروال ویندوز",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
