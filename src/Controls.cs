using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Noryvi;

static class Theme
{
    public static readonly Color Strip = Color.FromArgb(0x16, 0x17, 0x1A);
    public static readonly Color Bar = Color.FromArgb(0x24, 0x25, 0x29);
    public static readonly Color TabHover = Color.FromArgb(0x1E, 0x1F, 0x23);
    public static readonly Color Hover = Color.FromArgb(0x35, 0x37, 0x3D);
    public static readonly Color Pressed = Color.FromArgb(0x40, 0x43, 0x4A);
    public static readonly Color Field = Color.FromArgb(0x30, 0x32, 0x37);
    public static readonly Color Page = Color.FromArgb(0x1A, 0x1B, 0x1E);
    public static readonly Color Text = Color.FromArgb(0xE8, 0xE9, 0xEB);
    public static readonly Color Dim = Color.FromArgb(0x8E, 0x91, 0x99);
    public static readonly Color Accent = Color.FromArgb(0x3D, 0xDC, 0x97);
    public static readonly Color Warn = Color.FromArgb(0xF2, 0xB3, 0x4A);

    public static readonly string GlyphFamily = DetectGlyphFamily();

    static string DetectGlyphFamily()
    {
        using var f = new Font("Segoe Fluent Icons", 10);
        return f.Name == "Segoe Fluent Icons" ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    }

    public static GraphicsPath Round(Rectangle r, int radius, bool topOnly = false)
    {
        int d = Math.Max(1, radius * 2);
        var p = new GraphicsPath();
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        if (topOnly)
        {
            p.AddLine(r.Right, r.Bottom, r.Left, r.Bottom);
        }
        else
        {
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        }
        p.CloseFigure();
        return p;
    }

    public const TextFormatFlags Center =
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
}

static class Glyph
{
    public const string Back = "\uE72B", Forward = "\uE72A", Refresh = "\uE72C", Stop = "\uE711",
        Home = "\uE80F", Add = "\uE710", More = "\uE712", Close = "\uE711", Shield = "\uEA18",
        Moon = "\uE708", Volume = "\uE767", Check = "\uE73E";
}

/// <summary>Flat icon button, painted by hand (no per-button images or extra handles).</summary>
sealed class GlyphButton : Control
{
    string _glyph;
    bool _hover, _down;

    public GlyphButton(string glyph)
    {
        _glyph = glyph;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Bar;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string GlyphText
    {
        get => _glyph;
        set { if (_glyph != value) { _glyph = value; Invalidate(); } }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (Enabled && (_hover || _down))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Height / 4);
            using var b = new SolidBrush(_down ? Theme.Pressed : Theme.Hover);
            g.FillPath(b, p);
        }
        TextRenderer.DrawText(g, _glyph, Font, ClientRectangle, Enabled ? Theme.Text : Theme.Dim, Theme.Center);
    }
}

/// <summary>Small clickable status chip: optional glyph + text.</summary>
sealed class StatusPill : Control
{
    string _text = "", _glyph = "";
    Color _glyphColor = Theme.Dim;
    bool _hover;
    public Font? GlyphFont;

    public StatusPill()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Bar;
    }

    public void Set(string glyph, string text, Color glyphColor)
    {
        if (_glyph == glyph && _text == text && _glyphColor == glyphColor) return;
        _glyph = glyph; _text = text; _glyphColor = glyphColor;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_hover)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Height / 4);
            using var b = new SolidBrush(Theme.Hover);
            g.FillPath(b, p);
        }
        int gw = 0;
        if (_glyph.Length > 0 && GlyphFont != null)
        {
            gw = Height * 2 / 3;
            TextRenderer.DrawText(g, _glyph, GlyphFont, new Rectangle(Height / 5, 0, gw, Height), _glyphColor, Theme.Center);
            gw += Height / 5;
        }
        var tr = new Rectangle(gw, 0, Width - gw, Height);
        TextRenderer.DrawText(g, _text, Font, tr, Theme.Text, Theme.Center);
    }
}

/// <summary>Rounded container for the address field.</summary>
sealed class RoundPanel : Panel
{
    public Color Fill = Theme.Field;
    public bool Highlight;

    public RoundPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bar);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Height / 2);
        using var b = new SolidBrush(Fill);
        g.FillPath(b, p);
        if (Highlight)
        {
            using var pen = new Pen(Theme.Accent, Math.Max(1f, DeviceDpi / 96f));
            g.DrawPath(pen, p);
        }
    }
}

/// <summary>
/// Hosts the WebViews. When the active tab has no WebView (blank or sleeping) it paints a
/// native start page instead: no renderer process is spent on a "new tab page".
/// </summary>
sealed class HostPanel : Panel
{
    public bool ShowStart = true;
    public string? Message;
    public Font? BigFont, SmallFont;

    public HostPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Page;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (!ShowStart || BigFont == null || SmallFont == null) return;

        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        int cy = Height / 2 - BigFont.Height;
        var big = new Rectangle(0, cy, Width, BigFont.Height + 4);
        TextRenderer.DrawText(g, "NORYVI", BigFont, big, Theme.Text, Theme.Center);

        int lineW = BigFont.Height * 2, lineH = Math.Max(2, BigFont.Height / 16);
        using (var b = new SolidBrush(Theme.Accent))
            g.FillRectangle(b, (Width - lineW) / 2, big.Bottom + lineH * 2, lineW, lineH);

        var sub = new Rectangle(0, big.Bottom + lineH * 6, Width, SmallFont.Height * 2);
        TextRenderer.DrawText(g, Message ?? "Light on memory. Type an address or search above.",
            SmallFont, sub, Message != null ? Theme.Warn : Theme.Dim, Theme.Center);
    }
}

sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    public DarkMenuRenderer() : base(new DarkColors()) { RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Dim;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.Text;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        using var f = new Font(Theme.GlyphFamily, Math.Max(8, r.Height * 0.75f), GraphicsUnit.Pixel);
        TextRenderer.DrawText(e.Graphics, Glyph.Check, f, r, Theme.Accent, Theme.Center);
    }

    sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Bar;
        public override Color ImageMarginGradientBegin => Theme.Bar;
        public override Color ImageMarginGradientMiddle => Theme.Bar;
        public override Color ImageMarginGradientEnd => Theme.Bar;
        public override Color MenuBorder => Theme.Hover;
        public override Color MenuItemBorder => Theme.Hover;
        public override Color MenuItemSelected => Theme.Hover;
        public override Color MenuItemSelectedGradientBegin => Theme.Hover;
        public override Color MenuItemSelectedGradientEnd => Theme.Hover;
        public override Color MenuItemPressedGradientBegin => Theme.Pressed;
        public override Color MenuItemPressedGradientEnd => Theme.Pressed;
        public override Color SeparatorDark => Theme.Hover;
        public override Color SeparatorLight => Theme.Bar;
        public override Color CheckBackground => Theme.Bar;
        public override Color CheckSelectedBackground => Theme.Hover;
        public override Color CheckPressedBackground => Theme.Hover;
    }
}
