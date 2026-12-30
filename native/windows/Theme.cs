using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Pul;

/// <summary>
/// Shared palette and drawing helpers for the Windows UI (mirrored by the C_* constants
/// in MainActivity.java). A quiet, modern look: cool off-white page, flat white cards with
/// a hairline edge, ink text, one accent colour (cobalt) and a small bridge brand mark.
/// </summary>
static class Theme
{
    public static readonly Color Paper = Color.FromArgb(245, 246, 248);
    public static readonly Color Ink = Color.FromArgb(17, 24, 39);
    public static readonly Color Muted = Color.FromArgb(107, 114, 128);
    public static readonly Color Cobalt = Color.FromArgb(37, 99, 235);
    public static readonly Color CobaltHover = Color.FromArgb(59, 130, 246);
    public static readonly Color CobaltDown = Color.FromArgb(29, 78, 216);
    public static readonly Color Chip = Color.FromArgb(241, 243, 246);
    public static readonly Color ChipHover = Color.FromArgb(231, 235, 240);
    public static readonly Color ChipDown = Color.FromArgb(219, 224, 231);
    public static readonly Color ChipEdge = Color.FromArgb(226, 230, 236);
    public static readonly Color Line = Color.FromArgb(229, 231, 235);
    public static readonly Color Danger = Color.FromArgb(220, 38, 38);
    public static readonly Color DangerSoft = Color.FromArgb(254, 242, 242);
    public static readonly Color DangerHover = Color.FromArgb(254, 226, 226);
    public static readonly Color DangerDown = Color.FromArgb(252, 206, 206);
    public static readonly Color LogPaper = Color.FromArgb(249, 250, 251);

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
        BackColor = Theme.Paper; // surface behind the rounded corners (set to White inside cards)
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
        Color fill = !Enabled ? Color.FromArgb(229, 231, 235) : down ? FillDown : hover ? FillHover : Fill;
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        if (!Edge.IsEmpty)
        {
            using var p = new Pen(Edge, 1f);
            g.DrawPath(p, path);
        }
        Color fore = Enabled ? ForeColor : Color.FromArgb(156, 163, 175);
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

/// <summary>Flat white card that flows its children top-to-bottom and grows to fit them.</summary>
class CardPanel : FlowLayoutPanel
{
    public int Radius = 16;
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
        BackColor = Color.White;
        Padding = new Padding(12, 6, 12, 6);
        Input.BorderStyle = BorderStyle.None;
        Input.BackColor = Color.White;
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
        using (var b = new SolidBrush(Color.White)) g.FillPath(b, path);
        using (var p = new Pen(focused ? Theme.Cobalt : Theme.Line, focused ? 1.6f : 1f)) g.DrawPath(p, path);
    }
}

/// <summary>Flat header: small bridge mark on the left, title and one-line tagline on the right (RTL).</summary>
sealed class HeaderPanel : Panel
{
    public string Title = "پل";
    public string Tagline = "";

    public HeaderPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Paper;
        Height = 92;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        Theme.DrawBridge(g, new RectangleF(8, Height - 48, 66, 38), Theme.Cobalt);

        int right = Width - 4;
        using (var titleFont = new Font("Segoe UI", 21f, FontStyle.Bold))
        {
            TextRenderer.DrawText(g, Title, titleFont, new Rectangle(right - 320, 6, 320, 38), Theme.Ink,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
        }
        using (var tagFont = new Font("Segoe UI", 9.5f))
        {
            TextRenderer.DrawText(g, Tagline, tagFont, new Rectangle(right - 620, 44, 620, 44), Theme.Muted,
                TextFormatFlags.Right | TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
        }
    }
}
