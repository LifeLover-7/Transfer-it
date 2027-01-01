using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Pol;

/// <summary>
/// Shared palette and drawing helpers for the Windows UI (mirrored by the C_* fields in
/// MainActivity.java). A quiet, modern look in a light or dark palette: page, flat cards
/// with a hairline edge, ink text, one accent colour (cobalt) and a small bridge brand mark.
/// Call <see cref="UseDark"/> before building the UI; the palette is applied once at startup.
/// </summary>
static class Theme
{
    public static Color Paper { get; private set; } = Color.FromArgb(245, 246, 248);
    public static Color Surface { get; private set; } = Color.White;
    public static Color Field { get; private set; } = Color.White;
    public static Color Ink { get; private set; } = Color.FromArgb(17, 24, 39);
    public static Color Muted { get; private set; } = Color.FromArgb(107, 114, 128);
    public static Color Cobalt { get; private set; } = Color.FromArgb(37, 99, 235);
    public static Color CobaltHover { get; private set; } = Color.FromArgb(59, 130, 246);
    public static Color CobaltDown { get; private set; } = Color.FromArgb(29, 78, 216);
    public static Color Chip { get; private set; } = Color.FromArgb(241, 243, 246);
    public static Color ChipHover { get; private set; } = Color.FromArgb(231, 235, 240);
    public static Color ChipDown { get; private set; } = Color.FromArgb(219, 224, 231);
    public static Color ChipEdge { get; private set; } = Color.FromArgb(226, 230, 236);
    public static Color Line { get; private set; } = Color.FromArgb(229, 231, 235);
    public static Color Danger { get; private set; } = Color.FromArgb(220, 38, 38);
    public static Color DangerSoft { get; private set; } = Color.FromArgb(254, 242, 242);
    public static Color DangerHover { get; private set; } = Color.FromArgb(254, 226, 226);
    public static Color DangerDown { get; private set; } = Color.FromArgb(252, 206, 206);
    public static Color LogPaper { get; private set; } = Color.FromArgb(249, 250, 251);
    public static Color DisabledFill { get; private set; } = Color.FromArgb(229, 231, 235);
    public static Color DisabledText { get; private set; } = Color.FromArgb(156, 163, 175);

    public static bool Dark { get; private set; }

    public static void UseDark(bool dark)
    {
        Dark = dark;
        if (!dark)
        {
            Paper = Color.FromArgb(245, 246, 248);
            Surface = Color.White;
            Field = Color.White;
            Ink = Color.FromArgb(17, 24, 39);
            Muted = Color.FromArgb(107, 114, 128);
            Cobalt = Color.FromArgb(37, 99, 235);
            CobaltHover = Color.FromArgb(59, 130, 246);
            CobaltDown = Color.FromArgb(29, 78, 216);
            Chip = Color.FromArgb(241, 243, 246);
            ChipHover = Color.FromArgb(231, 235, 240);
            ChipDown = Color.FromArgb(219, 224, 231);
            ChipEdge = Color.FromArgb(226, 230, 236);
            Line = Color.FromArgb(229, 231, 235);
            Danger = Color.FromArgb(220, 38, 38);
            DangerSoft = Color.FromArgb(254, 242, 242);
            DangerHover = Color.FromArgb(254, 226, 226);
            DangerDown = Color.FromArgb(252, 206, 206);
            LogPaper = Color.FromArgb(249, 250, 251);
            DisabledFill = Color.FromArgb(229, 231, 235);
            DisabledText = Color.FromArgb(156, 163, 175);
        }
        else
        {
            Paper = Color.FromArgb(15, 17, 21);
            Surface = Color.FromArgb(24, 27, 34);
            Field = Color.FromArgb(18, 21, 27);
            Ink = Color.FromArgb(243, 244, 246);
            Muted = Color.FromArgb(156, 163, 175);
            Cobalt = Color.FromArgb(59, 130, 246);
            CobaltHover = Color.FromArgb(96, 165, 250);
            CobaltDown = Color.FromArgb(37, 99, 235);
            Chip = Color.FromArgb(33, 38, 47);
            ChipHover = Color.FromArgb(43, 50, 61);
            ChipDown = Color.FromArgb(53, 61, 74);
            ChipEdge = Color.FromArgb(52, 59, 72);
            Line = Color.FromArgb(42, 48, 59);
            Danger = Color.FromArgb(248, 113, 113);
            DangerSoft = Color.FromArgb(44, 25, 27);
            DangerHover = Color.FromArgb(59, 31, 34);
            DangerDown = Color.FromArgb(74, 38, 42);
            LogPaper = Color.FromArgb(18, 21, 27);
            DisabledFill = Color.FromArgb(36, 41, 50);
            DisabledText = Color.FromArgb(107, 114, 128);
        }
    }

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        if (d <= 0.5f)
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

    /// <summary>The suspension-bridge mark (the app's logo) drawn inside <paramref name="a"/>.</summary>
    public static void DrawBridge(Graphics g, RectangleF a, Color color)
    {
        float deck = a.Bottom - a.Height * 0.04f;
        float top = a.Top + a.Height * 0.10f;
        float low = deck - a.Height * 0.20f;
        float t1 = a.Left + a.Width * 0.24f;
        float t2 = a.Left + a.Width * 0.76f;

        using var pen = new Pen(color, Math.Max(1.6f, a.Width * 0.03f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var thick = new Pen(color, Math.Max(2f, a.Width * 0.042f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        // deck, towers and outer cables
        g.DrawLine(pen, a.Left, deck, a.Right, deck);
        g.DrawLine(thick, t1, top, t1, deck);
        g.DrawLine(thick, t2, top, t2, deck);
        g.DrawLine(pen, a.Left, deck, t1, top);
        g.DrawLine(pen, t2, top, a.Right, deck);

        // main cable hanging between the towers
        using (var cable = new Pen(color, Math.Max(1.4f, a.Width * 0.024f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        using (var path = new GraphicsPath())
        {
            path.AddBezier(t1, top, t1 + (t2 - t1) * 0.22f, low, t2 - (t2 - t1) * 0.22f, low, t2, top);
            g.DrawPath(cable, path);
        }

        // hangers between cable and deck
        using var thin = new Pen(Color.FromArgb(130, color), Math.Max(1f, a.Width * 0.016f));
        for (int i = 1; i <= 5; i++)
        {
            float u = i / 6f;
            float tx = t1 + (t2 - t1) * u;
            float cy = top * ((1 - u) * (1 - u) * (1 - u) + u * u * u) + 3 * low * u * (1 - u);
            g.DrawLine(thin, tx, cy, tx, deck);
        }
    }

    /// <summary>Three-line menu (hamburger) glyph centred in <paramref name="r"/>.</summary>
    public static void DrawMenu(Graphics g, RectangleF r, Color color)
    {
        float w = r.Width * 0.44f;
        float x0 = r.X + (r.Width - w) / 2f;
        float cy = r.Y + r.Height / 2f;
        float th = Math.Max(1.8f, r.Height * 0.055f);
        using var pen = new Pen(color, th) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = -1; i <= 1; i++)
            g.DrawLine(pen, x0, cy + i * r.Height * 0.17f, x0 + w, cy + i * r.Height * 0.17f);
    }
}

/// <summary>Flat rounded button drawn by hand so corners are smooth and hover/press states feel alive.</summary>
sealed class RoundButton : Button
{
    public int Radius = 12;
    public Color Fill = Theme.Cobalt;
    public Color FillHover = Theme.CobaltHover;
    public Color FillDown = Theme.CobaltDown;
    public Color Edge = Color.Empty;
    bool hover, down;

    public RoundButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Theme.Paper; // surface behind the rounded corners (set to Theme.Surface inside cards)
        Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        Cursor = Cursors.Hand;
        TabStop = true;
        UseVisualStyleBackColor = false;
    }

    public RoundButton(string text, Color fill, Color hoverFill, Color downFill, Color fore, Color edge = default) : this()
    {
        Text = text;
        Fill = fill;
        FillHover = hoverFill;
        FillDown = downFill;
        ForeColor = fore;
        Edge = edge;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = Theme.RoundRect(r, Radius);
        Color fill = !Enabled ? Theme.DisabledFill : down ? FillDown : hover ? FillHover : Fill;
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        if (!Edge.IsEmpty)
        {
            using var p = new Pen(Edge, 1f);
            g.DrawPath(p, path);
        }
        Color fore = Enabled ? ForeColor : Theme.DisabledText;
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, fore,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -5, -5), ForeColor, fill);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
}

/// <summary>Flat card that flows its children top-to-bottom and grows to fit them.</summary>
class CardPanel : FlowLayoutPanel
{
    public int Radius = 16;
    public Color Surface = Theme.Surface;
    public Color Edge = Theme.Line;

    public CardPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Paper;
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoScroll = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = new Padding(0, 0, 0, 10);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = Theme.RoundRect(rect, Radius);
        using (var b = new SolidBrush(Surface)) g.FillPath(b, path);
        using (var p = new Pen(Edge, 1f)) g.DrawPath(p, path);
    }
}

/// <summary>Rounded text field: a borderless TextBox inside a painted rounded box with a focus ring.</summary>
sealed class FieldBox : Panel
{
    public readonly TextBox Input;
    bool focused;

    public FieldBox(TextBox input)
    {
        Input = input;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Field;
        Padding = new Padding(12, 6, 12, 6);
        Input.BorderStyle = BorderStyle.None;
        Input.BackColor = Theme.Field;
        Input.ForeColor = Theme.Ink;
        Input.Font = new Font("Segoe UI", 11.5f);
        Input.Dock = DockStyle.Fill;
        Input.Enter += (s, e) => { focused = true; Invalidate(); };
        Input.Leave += (s, e) => { focused = false; Invalidate(); };
        Controls.Add(Input);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = Theme.RoundRect(rect, 10);
        using (var b = new SolidBrush(Theme.Field)) g.FillPath(b, path);
        using (var p = new Pen(focused ? Theme.Cobalt : Theme.Line, focused ? 1.6f : 1f)) g.DrawPath(p, path);
    }
}

/// <summary>Flat header: menu button on the far left, small bridge mark, title and tagline on the right (RTL).</summary>
sealed class HeaderPanel : Panel
{
    public string Title = "پل";
    public string Tagline = "";
    public bool ShowMenu = true;
    public event EventHandler MenuClicked;
    bool menuHover, menuDown;
    Rectangle menuRect;

    public HeaderPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Paper;
        Height = 96;
        Cursor = Cursors.Default;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        int menuSize = 40;
        menuRect = new Rectangle(4, Height / 2 - menuSize / 2 - 8, menuSize, menuSize);
        if (ShowMenu)
        {
            using var path = Theme.RoundRect(new RectangleF(menuRect.X + 0.5f, menuRect.Y + 0.5f, menuRect.Width - 1f, menuRect.Height - 1f), 11);
            using (var b = new SolidBrush(menuDown ? Theme.ChipDown : menuHover ? Theme.ChipHover : Theme.Chip)) g.FillPath(b, path);
            using (var p = new Pen(Theme.ChipEdge, 1f)) g.DrawPath(p, path);
            Theme.DrawMenu(g, menuRect, Theme.Ink);
        }

        // bridge mark to the left of the title block
        int right = Width - 4;
        Theme.DrawBridge(g, new RectangleF(right - 392, Height - 52, 64, 38), Theme.Cobalt);

        using (var titleFont = new Font("Segoe UI", 21f, FontStyle.Bold))
        {
            TextRenderer.DrawText(g, Title, titleFont, new Rectangle(right - 316, 8, 316, 38), Theme.Ink,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
        }
        using (var tagFont = new Font("Segoe UI", 9.5f))
        {
            TextRenderer.DrawText(g, Tagline, tagFont, new Rectangle(right - 620, 46, 620, 46), Theme.Muted,
                TextFormatFlags.Right | TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool over = ShowMenu && menuRect.Contains(e.Location);
        Cursor = over ? Cursors.Hand : Cursors.Default;
        if (over != menuHover) { menuHover = over; Invalidate(menuRect); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        menuHover = false;
        menuDown = false;
        Cursor = Cursors.Default;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (ShowMenu && e.Button == MouseButtons.Left && menuRect.Contains(e.Location))
        {
            menuDown = true;
            Invalidate(menuRect);
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        bool fire = menuDown && menuRect.Contains(e.Location);
        menuDown = false;
        Invalidate(menuRect);
        base.OnMouseUp(e);
        if (fire) MenuClicked?.Invoke(this, EventArgs.Empty);
    }
}
