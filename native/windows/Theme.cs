using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Pul;

/// <summary>
/// Shared palette and drawing helpers for the Windows UI.
/// One visual identity for both apps: warm paper background, deep navy hero
/// with a lime suspension-bridge mark, white rounded cards and pill buttons.
/// </summary>
static class Theme
{
    public static readonly Color Paper = Color.FromArgb(246, 241, 231);
    public static readonly Color Ink = Color.FromArgb(16, 30, 50);
    public static readonly Color Muted = Color.FromArgb(98, 112, 132);
    public static readonly Color Cobalt = Color.FromArgb(45, 104, 255);
    public static readonly Color CobaltHover = Color.FromArgb(78, 130, 255);
    public static readonly Color CobaltDown = Color.FromArgb(29, 76, 200);
    public static readonly Color Navy = Color.FromArgb(15, 28, 48);
    public static readonly Color NavyHover = Color.FromArgb(33, 54, 86);
    public static readonly Color NavyDown = Color.FromArgb(8, 16, 30);
    public static readonly Color Lime = Color.FromArgb(202, 242, 88);
    public static readonly Color LimeHover = Color.FromArgb(217, 249, 130);
    public static readonly Color LimeDown = Color.FromArgb(178, 222, 62);
    public static readonly Color Chip = Color.FromArgb(238, 242, 250);
    public static readonly Color ChipHover = Color.FromArgb(224, 232, 247);
    public static readonly Color ChipDown = Color.FromArgb(206, 218, 242);
    public static readonly Color ChipEdge = Color.FromArgb(214, 222, 236);
    public static readonly Color Line = Color.FromArgb(233, 227, 214);
    public static readonly Color Danger = Color.FromArgb(196, 48, 62);
    public static readonly Color DangerSoft = Color.FromArgb(253, 235, 237);
    public static readonly Color DangerHover = Color.FromArgb(252, 222, 225);
    public static readonly Color DangerDown = Color.FromArgb(245, 205, 209);
    public static readonly Color LogPaper = Color.FromArgb(250, 247, 240);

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
        float deck = a.Bottom - a.Height * 0.20f;
        float top = a.Top + a.Height * 0.12f;
        float low = deck - a.Height * 0.10f;
        float t1 = a.Left + a.Width * 0.24f;
        float t2 = a.Left + a.Width * 0.76f;

        using var pen = new Pen(color, Math.Max(2f, a.Width * 0.022f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var thick = new Pen(color, Math.Max(2.5f, a.Width * 0.032f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        // deck and towers
        g.DrawLine(pen, a.Left, deck, a.Right, deck);
        g.DrawLine(thick, t1, top, t1, deck);
        g.DrawLine(thick, t2, top, t2, deck);

        // outer cables
        g.DrawLine(pen, a.Left, deck, t1, top);
        g.DrawLine(pen, t2, top, a.Right, deck);

        // main cable hanging between the towers
        using (var cable = new Pen(color, Math.Max(1.8f, a.Width * 0.017f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        using (var path = new GraphicsPath())
        {
            path.AddBezier(t1, top, t1 + (t2 - t1) * 0.22f, low, t2 - (t2 - t1) * 0.22f, low, t2, top);
            g.DrawPath(cable, path);
        }

        // hangers between cable and deck
        using (var thin = new Pen(Color.FromArgb(150, color), Math.Max(1f, a.Width * 0.01f)))
        {
            for (int i = 1; i <= 5; i++)
            {
                float u = i / 6f;
                float tx = t1 + (t2 - t1) * u;
                float cy = top * ((1 - u) * (1 - u) * (1 - u) + u * u * u) + 3 * low * u * (1 - u);
                g.DrawLine(thin, tx, cy, tx, deck);
            }
        }

        // reflection lines under the deck
        using var faint = new Pen(Color.FromArgb(70, color), Math.Max(1.5f, a.Width * 0.014f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(faint, a.Left + a.Width * 0.16f, deck + a.Height * 0.09f, a.Right - a.Width * 0.16f, deck + a.Height * 0.09f);
        g.DrawLine(faint, a.Left + a.Width * 0.32f, deck + a.Height * 0.16f, a.Right - a.Width * 0.32f, deck + a.Height * 0.16f);
    }
}

/// <summary>Flat pill button drawn by hand so corners are smooth and hover/press states feel alive.</summary>
sealed class RoundButton : Button
{
    public int Radius = 16;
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
        BackColor = Theme.Paper; // surface behind the rounded corners (set to White inside cards)
        Font = new Font("Segoe UI", 11f, FontStyle.Bold);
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
        var r = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.RoundRect(r, Radius);
        Color fill = !Enabled ? Color.FromArgb(226, 229, 235) : down ? FillDown : hover ? FillHover : Fill;
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        if (!Edge.IsEmpty)
        {
            using var p = new Pen(Edge, 1.2f);
            g.DrawPath(p, path);
        }
        Color fore = Enabled ? ForeColor : Color.FromArgb(142, 150, 162);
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

/// <summary>Rounded white card that flows its children top-to-bottom and grows to fit them.</summary>
class CardPanel : FlowLayoutPanel
{
    public int Radius = 22;
    public Color Surface = Color.White;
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
        Margin = new Padding(0, 0, 0, 12);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.RoundRect(rect, Radius);
        using (var b = new SolidBrush(Surface)) g.FillPath(b, path);
        using (var p = new Pen(Edge, 1.2f)) g.DrawPath(p, path);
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
        BackColor = Color.White;
        Padding = new Padding(14, 7, 14, 7);
        Input.BorderStyle = BorderStyle.None;
        Input.BackColor = Color.White;
        Input.ForeColor = Theme.Ink;
        Input.Font = new Font("Segoe UI", 13f);
        Input.Dock = DockStyle.Fill;
        Input.Enter += (s, e) => { focused = true; Invalidate(); };
        Input.Leave += (s, e) => { focused = false; Invalidate(); };
        Controls.Add(Input);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.RoundRect(rect, 12);
        using (var b = new SolidBrush(Color.White)) g.FillPath(b, path);
        using (var p = new Pen(focused ? Theme.Cobalt : Theme.Line, focused ? 1.8f : 1.2f)) g.DrawPath(p, path);
    }
}

/// <summary>Navy hero banner: brand mark on the left, title and tagline on the right (RTL).</summary>
sealed class HeroPanel : Panel
{
    public string Title = "پل";
    public string Tagline = "";
    public string Note = "";
    public int Radius = 26;

    public HeroPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Paper;
        Height = 156;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.RoundRect(rect, Radius);
        using (var b = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), Color.FromArgb(11, 22, 40), Color.FromArgb(27, 60, 110), 20f))
            g.FillPath(b, path);

        var state = g.Save();
        g.SetClip(path);
        // soft glow behind the mark
        using (var glow = new GraphicsPath())
        {
            glow.AddEllipse(-50, Height - 120, 240, 240);
            using var gb = new SolidBrush(Color.FromArgb(26, Theme.Lime));
            g.FillPath(gb, glow);
        }
        Theme.DrawBridge(g, new RectangleF(34, 34, 150, 88), Theme.Lime);
        g.Restore(state);

        // text (right-aligned, RTL)
        int textRight = Width - 30;
        int textLeft = 220;
        int textWidth = Math.Max(60, textRight - textLeft);
        using (var titleFont = new Font("Segoe UI", 27f, FontStyle.Bold))
        {
            TextRenderer.DrawText(g, Title, titleFont, new Rectangle(textLeft, 26, textWidth, 52), Color.White,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
        }
        using (var tagFont = new Font("Segoe UI", 10.5f))
        {
            TextRenderer.DrawText(g, Tagline, tagFont, new Rectangle(textLeft, 82, textWidth, 44), Color.FromArgb(214, 224, 240),
                TextFormatFlags.Right | TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
        }
        if (!string.IsNullOrEmpty(Note))
        {
            using var noteFont = new Font("Segoe UI", 9f, FontStyle.Bold);
            TextRenderer.DrawText(g, Note, noteFont, new Rectangle(textLeft, Height - 30, textWidth, 20), Theme.Lime,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
        }
    }
}
