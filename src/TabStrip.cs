using System.Drawing.Drawing2D;

namespace Noryvi;

/// <summary>
/// Hand-painted tab strip. One window handle for all tabs. Each tab shows its memory state:
/// green dot = awake, moon = sleeping (no or trimmed memory), speaker = playing audio.
/// </summary>
sealed class TabStrip : Control
{
    public IReadOnlyList<BrowserTab> Tabs = Array.Empty<BrowserTab>();
    public BrowserTab? Active;
    public Font? GlyphFont, SmallGlyphFont;
    public int Dpi = 96;

    public event Action<BrowserTab>? TabSelected;
    public event Action<BrowserTab>? TabClosing;
    public event Action? NewTabRequested;
    public event Action<int>? CycleRequested;

    int _hover = -1;
    bool _hoverClose, _hoverPlus;
    readonly ToolTip _tip = new() { InitialDelay = 700, ReshowDelay = 200 };
    BrowserTab? _tipTab;

    public TabStrip()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Strip;
    }

    int S(int v) => (int)Math.Round(v * Dpi / 96.0);

    int TabWidth()
    {
        int n = Tabs.Count;
        if (n == 0) return 0;
        int avail = Width - S(8) - S(44);
        return Math.Clamp(avail / n, S(36), S(230));
    }

    Rectangle TabRect(int i)
    {
        int w = TabWidth();
        return new Rectangle(S(8) + i * w, S(6), w - S(2), Height - S(6));
    }

    Rectangle PlusRect()
    {
        int w = TabWidth();
        int x = Math.Min(S(8) + Tabs.Count * w + S(4), Width - S(38));
        return new Rectangle(x, S(9), S(30), Height - S(15));
    }

    Rectangle CloseRect(Rectangle r)
    {
        int s = S(20);
        return new Rectangle(r.Right - s - S(6), r.Top + (r.Height - s) / 2, s, s);
    }

    bool ShowsClose(int i, Rectangle r) => r.Width >= S(80) && (Tabs[i] == Active || i == _hover);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        for (int i = 0; i < Tabs.Count; i++)
        {
            var t = Tabs[i];
            var r = TabRect(i);
            if (r.Left > Width) break;
            bool active = t == Active;

            if (active || i == _hover)
            {
                using var path = Theme.Round(r, S(8), topOnly: true);
                using var b = new SolidBrush(active ? Theme.Bar : Theme.TabHover);
                g.FillPath(b, path);
            }

            int x = r.Left + S(10);
            var icon = new Rectangle(x, r.Top + (r.Height - S(16)) / 2, S(16), S(16));
            if (t.Loading)
            {
                using var pen = new Pen(Theme.Accent, S(2));
                var a = Rectangle.Inflate(icon, -S(2), -S(2));
                g.DrawArc(pen, a, -90, 270);
            }
            else if (t.Audible && GlyphFont != null)
                TextRenderer.DrawText(g, Glyph.Volume, GlyphFont, icon, Theme.Text, Theme.Center);
            else if (t.IsSleeping && GlyphFont != null)
                TextRenderer.DrawText(g, Glyph.Moon, GlyphFont, icon, Theme.Dim, Theme.Center);
            else if (t.Controller != null)
            {
                int d = S(6);
                using var b = new SolidBrush(Theme.Accent);
                g.FillEllipse(b, icon.Left + (icon.Width - d) / 2, icon.Top + (icon.Height - d) / 2, d, d);
            }
            x += S(22);

            bool close = ShowsClose(i, r);
            var cr = CloseRect(r);
            int right = close ? cr.Left - S(4) : r.Right - S(8);
            if (right > x)
                TextRenderer.DrawText(g, t.Title, Font, new Rectangle(x, r.Top, right - x, r.Height),
                    t.IsSleeping ? Theme.Dim : Theme.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            if (close && SmallGlyphFont != null)
            {
                if (_hoverClose && i == _hover)
                {
                    using var b = new SolidBrush(Theme.Hover);
                    g.FillEllipse(b, cr);
                }
                TextRenderer.DrawText(g, Glyph.Close, SmallGlyphFont, cr, Theme.Text, Theme.Center);
            }
        }

        var pr = PlusRect();
        if (_hoverPlus)
        {
            using var path = Theme.Round(pr, S(6));
            using var b = new SolidBrush(Theme.Hover);
            g.FillPath(b, path);
        }
        if (GlyphFont != null)
            TextRenderer.DrawText(g, Glyph.Add, GlyphFont, pr, Theme.Text, Theme.Center);
    }

    int HitTab(Point p)
    {
        for (int i = 0; i < Tabs.Count; i++)
            if (TabRect(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = HitTab(e.Location);
        // A hovered tab always shows its close button (if it is wide enough).
        bool hc = h >= 0 && TabRect(h).Width >= S(80) && CloseRect(TabRect(h)).Contains(e.Location);
        bool hp = h < 0 && PlusRect().Contains(e.Location);
        if (h != _hover || hc != _hoverClose || hp != _hoverPlus)
        {
            _hover = h; _hoverClose = hc; _hoverPlus = hp;
            Invalidate();
        }
        var tipTab = h >= 0 ? Tabs[h] : null;
        if (tipTab != _tipTab)
        {
            _tipTab = tipTab;
            _tip.SetToolTip(this, tipTab == null ? (hp ? "New tab (Ctrl+T)" : null)
                : $"{tipTab.Title}\n{tipTab.Url}\n{tipTab.StateText}".Trim());
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = -1; _hoverClose = _hoverPlus = false; _tipTab = null;
        _tip.SetToolTip(this, null);
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        int h = HitTab(e.Location);
        if (e.Button == MouseButtons.Left)
        {
            if (h < 0) { if (PlusRect().Contains(e.Location)) NewTabRequested?.Invoke(); }
            else if (TabRect(h).Width >= S(80) && CloseRect(TabRect(h)).Contains(e.Location)) TabClosing?.Invoke(Tabs[h]);
            else TabSelected?.Invoke(Tabs[h]);
        }
        else if (e.Button == MouseButtons.Middle && h >= 0)
            TabClosing?.Invoke(Tabs[h]);
        base.OnMouseDown(e);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && HitTab(e.Location) < 0 && !PlusRect().Contains(e.Location))
            NewTabRequested?.Invoke();
        base.OnMouseDoubleClick(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        CycleRequested?.Invoke(e.Delta > 0 ? -1 : 1);
        base.OnMouseWheel(e);
    }
}
