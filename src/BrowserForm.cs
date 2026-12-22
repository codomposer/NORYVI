using System.Drawing.Drawing2D;
using System.Net;
using System.Text;
using Microsoft.Web.WebView2.Core;

namespace Noryvi;

sealed class BrowserForm : Form
{
    readonly Settings _s;
    readonly string[] _startUrls;
    readonly int _visitAllSeconds;

    // One shared environment = one browser process + one GPU process for every tab.
    Task<CoreWebView2Environment>? _envTask;
    CoreWebView2Environment? _env;

    readonly List<BrowserTab> _tabs = new();
    BrowserTab? _active;
    readonly List<SavedTab> _closed = new();

    readonly TabStrip _strip = new();
    readonly Panel _toolbar = new() { BackColor = Theme.Bar };
    readonly HostPanel _host = new();
    readonly RoundPanel _addrBox = new();
    readonly TextBox _address = new()
    {
        BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text,
        PlaceholderText = "Search or enter address",
    };
    readonly GlyphButton _back = new(Glyph.Back), _fwd = new(Glyph.Forward), _reload = new(Glyph.Refresh),
        _home = new(Glyph.Home), _menuBtn = new(Glyph.More);
    readonly StatusPill _shield = new(), _ram = new();
    readonly ContextMenuStrip _menu = new() { Renderer = new DarkMenuRenderer(), ShowImageMargin = true };
    readonly ToolTip _tips = new();
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    int _tick;
    bool _editing; // the user is typing in the address bar: don't overwrite their text
    bool _closing, _minimized, _fullscreen, _policyBusy;
    FormWindowState _fsPrevState;
    FormBorderStyle _fsPrevBorder;
    long _lastRam;

    public BrowserForm(Settings s, string[] startUrls, int visitAllSeconds = 0)
    {
        _s = s;
        _startUrls = startUrls;
        _visitAllSeconds = visitAllSeconds;

        Text = "NORYVI";
        Icon = MakeIcon();
        BackColor = Theme.Strip;
        AutoScaleMode = AutoScaleMode.None;
        MinimumSize = new Size(520, 360);
        LoadWindowBounds();

        _addrBox.Controls.Add(_address);
        _toolbar.Controls.AddRange([_back, _fwd, _reload, _home, _addrBox, _shield, _ram, _menuBtn]);
        _host.Dock = DockStyle.Fill;
        _toolbar.Dock = DockStyle.Top;
        _strip.Dock = DockStyle.Top;
        Controls.Add(_host);      // Fill must be added first
        Controls.Add(_toolbar);
        Controls.Add(_strip);

        _tips.SetToolTip(_back, "Back (Alt+Left)");
        _tips.SetToolTip(_fwd, "Forward (Alt+Right)");
        _tips.SetToolTip(_reload, "Reload (F5)");
        _tips.SetToolTip(_home, "Home");
        _tips.SetToolTip(_menuBtn, "Menu");
        _tips.SetToolTip(_shield, "Ads & trackers blocked on this page");
        _tips.SetToolTip(_ram, "Total memory used by NORYVI (all processes). Click for details.");

        _back.Click += (_, _) => GoBack();
        _fwd.Click += (_, _) => GoForward();
        _reload.Click += (_, _) => ReloadOrStop();
        _home.Click += (_, _) => NavigateActive(_s.HomePage);
        _menuBtn.Click += (_, _) => _menu.Show(_menuBtn, new Point(_menuBtn.Width - _menu.Width, _menuBtn.Height));
        _ram.Click += (_, _) => ShowMemoryDetails();
        _shield.Click += (_, _) => ToggleAdblock();

        _address.KeyDown += OnAddressKeyDown;
        _address.GotFocus += (_, _) => { _addrBox.Highlight = true; _addrBox.Invalidate(); BeginInvoke(_address.SelectAll); };
        _address.LostFocus += (_, _) => { _addrBox.Highlight = false; _addrBox.Invalidate(); _editing = false; UpdateAddress(); };
        _address.KeyPress += (_, _) => _editing = true;
        _addrBox.Click += (_, _) => _address.Focus();

        _strip.TabSelected += Activate;
        _strip.TabClosing += CloseTab;
        _strip.NewTabRequested += NewTab;
        _strip.CycleRequested += Cycle;

        _toolbar.Resize += (_, _) => LayoutToolbar();
        _host.Resize += (_, _) => { if (_active?.Controller is { } c) c.Bounds = _host.ClientRectangle; };
        Move += (_, _) => { foreach (var t in _tabs) t.Controller?.NotifyParentWindowPositionChanged(); };

        _timer.Tick += OnTick;
        BuildMenu();
        ApplyDpi();
    }

    // ───────────────────────────── Engine ─────────────────────────────

    string BuildBrowserArgs()
    {
        var a = new StringBuilder();
        // Background services a lightweight browser does not need.
        a.Append("--disable-component-update --disable-domain-reliability --disable-breakpad --no-pings ");
        a.Append("--disable-features=Translate,OptimizationHints,OptimizationGuideModelDownloading,MediaRouter,DialMediaRouteProvider,AutofillServerCommunication ");
        // Cap renderer processes: same-site tabs share a process instead of each spawning one.
        a.Append("--renderer-process-limit=4 --process-per-site ");
        if (_s.EcoEngine)
        {
            // Chromium's low-memory profile: smaller caches, tile memory, discardable budgets.
            a.Append("--enable-low-end-device-mode ");
            // V8 prefers smaller heaps / code over peak speed.
            a.Append("--js-flags=--optimize-for-size ");
        }
        // Software rendering: no GPU process memory (the single biggest saving after tab sleeping).
        if (!_s.GpuAcceleration) a.Append("--disable-gpu ");
        var switches = a.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

        // User switches override built-in ones with the same name (e.g. a different --js-flags).
        var extra = (_s.ExtraBrowserArgs ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        static string Name(string sw) => sw.Split('=')[0];
        var overridden = extra.Select(Name).ToHashSet();
        switches.RemoveAll(sw => overridden.Contains(Name(sw)));
        switches.AddRange(extra);
        return string.Join(' ', switches);
    }

    Task<CoreWebView2Environment> GetEnvAsync() => _envTask ??= CreateEnvAsync();

    async Task<CoreWebView2Environment> CreateEnvAsync()
    {
        try
        {
            var opts = new CoreWebView2EnvironmentOptions(BuildBrowserArgs());
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Settings.DataDir, "Profile"), opts);
            env.BrowserProcessExited += (_, _) => BeginInvoke(() => OnBrowserProcessExited(env));
            _env = env;
            return env;
        }
        catch
        {
            _envTask = null;
            throw;
        }
    }

    // The browser process exits on its own when no tab is awake (zero background RAM),
    // or if it crashes. Either way, drop it and create a fresh one on demand.
    void OnBrowserProcessExited(CoreWebView2Environment env)
    {
        if (_closing || _env != env) return;
        _env = null;
        _envTask = null;
        foreach (var t in _tabs)
        {
            if (t.Env != env || t.Controller == null) continue;
            try { t.Controller.Close(); } catch { }
            t.Controller = null;
            t.Env = null;
            t.Suspended = t.Loading = t.Audible = false;
        }
        if (_active is { IsUnloaded: true } a && !_minimized) _ = EnsureAwakeAsync(a, a.Url);
        RefreshAll();
    }

    Task EnsureAwakeAsync(BrowserTab t, string? navigate)
    {
        if (t.Controller != null)
        {
            if (navigate != null) SafeNavigate(t, navigate);
            return Task.CompletedTask;
        }
        if (navigate != null) t.PendingNav = navigate;
        return t.Creating ??= CreateWebViewAsync(t);
    }

    async Task CreateWebViewAsync(BrowserTab t)
    {
        try
        {
            CoreWebView2Controller ctl;
            CoreWebView2Environment env;
            try
            {
                env = await GetEnvAsync();
                ctl = await env.CreateCoreWebView2ControllerAsync(_host.Handle);
            }
            catch (Exception ex) when (ex is not WebView2RuntimeNotFoundException)
            {
                // The old browser process may have just exited: retry once with a fresh one.
                _env = null; _envTask = null;
                env = await GetEnvAsync();
                ctl = await env.CreateCoreWebView2ControllerAsync(_host.Handle);
            }

            if (t.Closed || _closing) { ctl.Close(); return; }

            t.Controller = ctl;
            t.Env = env;
            t.Suspended = t.Crashed = false;
            ctl.Bounds = _host.ClientRectangle;
            ConfigureWebView(t);

            bool visible = t == _active && !_minimized;
            ctl.IsVisible = visible;
            if (!visible) { SetMemoryLevel(t, low: true); t.HiddenSince = DateTime.UtcNow; }

            if (t.PendingNav is { } nav) { t.PendingNav = null; SafeNavigate(t, nav); }

            if (t == _active)
            {
                _host.ShowStart = false;
                _host.Invalidate();
                if (visible && !_editing) try { ctl.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { }
            }
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this,
                "NORYVI needs the Microsoft Edge WebView2 Runtime, which ships with Windows 11.\n\n" +
                "Install it from https://developer.microsoft.com/microsoft-edge/webview2/ and restart NORYVI.",
                "NORYVI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            if (t == _active) { _host.Message = "Could not load this page: " + ex.Message; _host.Invalidate(); }
        }
        finally
        {
            t.Creating = null;
            RefreshAll();
        }
    }

    void ConfigureWebView(BrowserTab t)
    {
        var c = t.Controller!;
        var w = c.CoreWebView2;
        var st = w.Settings;
        st.IsPasswordAutosaveEnabled = false;
        st.IsGeneralAutofillEnabled = false;
        st.IsStatusBarEnabled = true;
        st.AreDevToolsEnabled = true;
        st.IsZoomControlEnabled = true;

        c.AcceleratorKeyPressed += OnAcceleratorKey;
        w.SourceChanged += (_, _) => { t.Url = w.Source; if (t == _active) UpdateAddress(); };
        w.DocumentTitleChanged += (_, _) =>
        {
            t.Title = string.IsNullOrWhiteSpace(w.DocumentTitle) ? t.Url : w.DocumentTitle;
            _strip.Invalidate();
            if (t == _active) UpdateTitle();
        };
        w.NavigationStarting += (_, _) => { t.Loading = true; t.Blocked = 0; RefreshIfActive(t); };
        w.NavigationCompleted += (_, _) => { t.Loading = false; RefreshIfActive(t); };
        w.HistoryChanged += (_, _) => { if (t == _active) UpdateNav(); };
        w.IsDocumentPlayingAudioChanged += (_, _) => { t.Audible = w.IsDocumentPlayingAudio; _strip.Invalidate(); };
        w.ContainsFullScreenElementChanged += (_, _) => { if (t == _active) SetFullscreen(w.ContainsFullScreenElement); };
        w.NewWindowRequested += (_, e) => OnNewWindow(t, e);
        w.WindowCloseRequested += (_, _) => BeginInvoke(() => CloseTab(t));
        w.ProcessFailed += (_, e) => OnProcessFailed(t, e);
        w.WebResourceRequested += (_, e) => OnResourceRequested(t, e);
        if (_s.BlockAds) w.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
    }

    void OnResourceRequested(BrowserTab t, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!_s.BlockAds || t.Env == null || e.ResourceContext == CoreWebView2WebResourceContext.Document) return;
        if (!AdBlocker.IsBlocked(e.Request.Uri)) return;
        e.Response = t.Env.CreateWebResourceResponse(null, 403, "Blocked by NORYVI", "");
        t.Blocked++;
    }

    async void OnNewWindow(BrowserTab src, CoreWebView2NewWindowRequestedEventArgs e)
    {
        int index = _tabs.IndexOf(src) + 1;

        // Ctrl+click: open as a sleeping background tab. It costs nothing until it is opened.
        if ((ModifierKeys & Keys.Control) != 0)
        {
            e.Handled = true;
            AddTab(e.Uri, null, index, activate: false);
            return;
        }

        // Real popup: hand the page a fresh WebView so window.opener (logins, payments) keeps working.
        var deferral = e.GetDeferral();
        try
        {
            var t = AddTab("", "Loading…", index, activate: false);
            await EnsureAwakeAsync(t, null);
            if (t.Web != null)
            {
                e.NewWindow = t.Web;
                e.Handled = true;
            }
            else
            {
                e.Handled = true;
                t.Url = e.Uri;
            }
            Activate(t);
        }
        catch { e.Handled = false; }
        finally { deferral.Complete(); }
    }

    void OnProcessFailed(BrowserTab t, CoreWebView2ProcessFailedEventArgs e)
    {
        if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited) return;
        BeginInvoke(() =>
        {
            Unload(t);
            t.Crashed = true;
            if (t == _active)
            {
                _host.ShowStart = true;
                _host.Message = "This tab stopped. Press Reload (F5) to load it again.";
                _host.Invalidate();
            }
            RefreshAll();
        });
    }

    static string PrettyTitle(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Host.Length == 0) return url;
        return u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
    }

    static void SafeNavigate(BrowserTab t, string url)
    {
        try { t.Web?.Navigate(url); } catch (ArgumentException) { }
    }

    static void SetMemoryLevel(BrowserTab t, bool low)
    {
        try
        {
            if (t.Web is { } w)
                w.MemoryUsageTargetLevel = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        }
        catch { }
    }

    // ───────────────────────────── Tabs ─────────────────────────────

    BrowserTab AddTab(string url, string? title, int index = -1, bool activate = true)
    {
        var t = new BrowserTab { Url = url, Title = title ?? (url.Length == 0 ? "New tab" : PrettyTitle(url)) };
        if (index < 0 || index > _tabs.Count) _tabs.Add(t); else _tabs.Insert(index, t);
        if (activate) Activate(t); else _strip.Invalidate();
        return t;
    }

    void NewTab()
    {
        AddTab("", null);
        FocusAddress();
    }

    void Activate(BrowserTab t)
    {
        if (t.Closed) return;
        if (_active != t)
        {
            var prev = _active;
            _active = t;
            if (prev != null)
            {
                prev.HiddenSince = DateTime.UtcNow;
                if (prev.Controller is { } pc)
                {
                    pc.IsVisible = false;          // lets Chromium throttle it
                    SetMemoryLevel(prev, low: true); // and purge caches
                }
            }
        }

        _host.Message = null;
        if (t.Controller is { } c)
        {
            if (t.Suspended) { try { t.Web!.Resume(); } catch { } t.Suspended = false; }
            c.Bounds = _host.ClientRectangle;
            if (!_minimized) c.IsVisible = true;
            SetMemoryLevel(t, low: false);
            if (!_editing) try { c.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { }
            _host.ShowStart = false;
        }
        else
        {
            _host.ShowStart = true;
            if (t.Url.Length > 0 && !t.Crashed) _ = EnsureAwakeAsync(t, t.Url);
            else if (t.Crashed) _host.Message = "This tab stopped. Press Reload (F5) to load it again.";
        }
        _host.Invalidate();
        RefreshAll();
        if (t.Url.Length == 0 && t.Controller == null) FocusAddress();
    }

    void CloseTab(BrowserTab t)
    {
        int idx = _tabs.IndexOf(t);
        if (idx < 0) return;
        if (t.Url.Length > 0)
        {
            _closed.Add(new SavedTab { Url = t.Url, Title = t.Title });
            if (_closed.Count > 25) _closed.RemoveAt(0);
        }
        t.Closed = true;
        Unload(t);
        _tabs.RemoveAt(idx);

        if (_tabs.Count == 0) { Close(); return; }
        if (t == _active)
        {
            _active = null;
            Activate(_tabs[Math.Min(idx, _tabs.Count - 1)]);
        }
        else _strip.Invalidate();
    }

    void ReopenClosed()
    {
        if (_closed.Count == 0) return;
        var s = _closed[^1];
        _closed.RemoveAt(_closed.Count - 1);
        AddTab(s.Url, s.Title);
    }

    void Cycle(int dir)
    {
        if (_tabs.Count < 2 || _active == null) return;
        int i = (_tabs.IndexOf(_active) + dir + _tabs.Count) % _tabs.Count;
        Activate(_tabs[i]);
    }

    /// <summary>Fully release a tab's WebView. The tab keeps its URL and title and reloads on click.</summary>
    void Unload(BrowserTab t)
    {
        if (t.Controller is not { } c) return;
        try { if (t.Web is { } w) { t.Url = w.Source; if (!string.IsNullOrWhiteSpace(w.DocumentTitle)) t.Title = w.DocumentTitle; } } catch { }
        try { c.Close(); } catch { }
        t.Controller = null;
        t.Env = null;
        t.Suspended = t.Loading = t.Audible = false;
    }

    // ───────────────────────── Memory policy ─────────────────────────

    async void RunMemoryPolicy(bool force = false)
    {
        if (_policyBusy || _closing) return;
        _policyBusy = true;
        try
        {
            var (sleepS, unloadMin, maxAwake) = _s.Saver;
            var now = DateTime.UtcNow;
            bool pressure = Native.MemoryLoadPercent() >= 90; // the whole PC is short on RAM
            bool changed = false;

            foreach (var t in _tabs.ToArray())
            {
                if (t == _active || t.Controller == null || t.Creating != null || t.Audible) continue;
                var hidden = now - t.HiddenSince;

                if (force || pressure || hidden.TotalMinutes >= unloadMin)
                {
                    Unload(t);
                    changed = true;
                }
                else if (!t.Suspended && hidden.TotalSeconds >= sleepS && t.Web is { } w)
                {
                    try
                    {
                        bool ok = await w.TrySuspendAsync();
                        if (t == _active || t.Controller == null) { try { t.Web?.Resume(); } catch { } }
                        else if (ok) { t.Suspended = true; changed = true; }
                    }
                    catch { }
                }
            }

            // Cap the number of awake WebViews: least recently used ones get unloaded.
            var awake = _tabs.Where(t => t.Controller != null).ToList();
            if (awake.Count > maxAwake)
            {
                foreach (var t in awake.Where(t => t != _active && !t.Audible && t.Creating == null)
                                       .OrderBy(t => t.HiddenSince)
                                       .Take(awake.Count - maxAwake))
                {
                    Unload(t);
                    changed = true;
                }
            }
            if (changed) _strip.Invalidate();
        }
        finally { _policyBusy = false; }
    }

    void OnTick(object? sender, EventArgs e)
    {
        _tick++;
        UpdateShield();
        if (_tick % 2 == 0) UpdateRam();
        if (_tick % 5 == 0) RunMemoryPolicy();
    }

    long MeasureTotalRam()
    {
        long total = Native.PrivateWorkingSet(Environment.ProcessId);
        if (_env is { } env)
        {
            try
            {
                foreach (var p in env.GetProcessInfos())
                    total += Native.PrivateWorkingSet(p.ProcessId);
            }
            catch { }
        }
        return total;
    }

    void UpdateRam()
    {
        long bytes = MeasureTotalRam();
        if (Math.Abs(bytes - _lastRam) < 512 * 1024 && _lastRam != 0) return;
        _lastRam = bytes;
        _ram.Set("", $"{bytes / (1024 * 1024)} MB", Theme.Dim);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        bool min = WindowState == FormWindowState.Minimized;
        if (min == _minimized) return;
        _minimized = min;
        if (_active?.Controller is { } c)
        {
            c.IsVisible = !min;
            SetMemoryLevel(_active, low: min);
        }
        if (min)
        {
            // Minimized: hand the shell's idle memory back to Windows.
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            Native.TrimSelf();
        }
        else if (_active is { IsUnloaded: true, Crashed: false } a) _ = EnsureAwakeAsync(a, a.Url);
    }

    // ───────────────────────────── Chrome UI ─────────────────────────────

    void RefreshIfActive(BrowserTab t)
    {
        _strip.Invalidate();
        if (t == _active) { UpdateNav(); UpdateShield(); }
    }

    void RefreshAll()
    {
        _strip.Tabs = _tabs;
        _strip.Active = _active;
        _strip.Invalidate();
        UpdateAddress();
        UpdateNav();
        UpdateTitle();
        UpdateShield();
    }

    void UpdateAddress()
    {
        if (!_editing) _address.Text = _active?.Url ?? "";
    }

    void UpdateTitle()
    {
        var t = _active;
        Text = t == null || t.Url.Length == 0 ? "NORYVI" : $"{t.Title} - NORYVI";
    }

    void UpdateNav()
    {
        var w = _active?.Web;
        _back.Enabled = w?.CanGoBack ?? false;
        _fwd.Enabled = w?.CanGoForward ?? false;
        bool loading = _active?.Loading ?? false;
        _reload.GlyphText = loading ? Glyph.Stop : Glyph.Refresh;
        _reload.Enabled = _active is { Url.Length: > 0 } || w != null;
        _home.Enabled = true;
    }

    void UpdateShield()
    {
        if (!_s.BlockAds) _shield.Set(Glyph.Shield, "off", Theme.Dim);
        else _shield.Set(Glyph.Shield, (_active?.Blocked ?? 0).ToString(), Theme.Accent);
    }

    void ReloadOrStop()
    {
        var t = _active;
        if (t == null) return;
        if (t.Web is { } w)
        {
            if (t.Loading) w.Stop(); else w.Reload();
        }
        else if (t.Url.Length > 0)
        {
            t.Crashed = false;
            _host.Message = null;
            _host.Invalidate();
            _ = EnsureAwakeAsync(t, t.Url);
        }
    }

    void GoBack() { if (_active?.Web is { CanGoBack: true } w) w.GoBack(); }
    void GoForward() { if (_active?.Web is { CanGoForward: true } w) w.GoForward(); }

    void FocusAddress()
    {
        _address.Focus();
        _address.SelectAll();
    }

    void OnAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            _editing = false;
            var url = NormalizeInput(_address.Text);
            if (url != null) NavigateActive(url);
        }
        else if (e.KeyCode == Keys.Escape)
        {
            e.SuppressKeyPress = true;
            _editing = false;
            _address.Text = _active?.Url ?? "";
            if (_active?.Controller is { } c) try { c.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { }
        }
    }

    async void NavigateActive(string url)
    {
        var t = _active ?? AddTab("", null);
        t.Url = url;
        t.Crashed = false;
        _host.Message = null;
        _address.Text = url;
        try
        {
            await EnsureAwakeAsync(t, url);
            if (t == _active && t.Controller is { } c) c.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }
        catch { }
    }

    string? NormalizeInput(string raw)
    {
        var s = raw.Trim();
        if (s.Length == 0) return null;
        if (s.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("edge://", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase))
            return s;
        if (Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "file")
            return u.AbsoluteUri;
        if (!s.Contains(' '))
        {
            var hostPart = s.Split('/', '?', '#')[0];
            var bareHost = hostPart.Split(':')[0];
            if (bareHost.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(bareHost, out _))
                return "http://" + s;
            if (bareHost.Contains('.') && Uri.TryCreate("https://" + s, UriKind.Absolute, out var u2))
            {
                var host = u2.Host;
                var tld = host[(host.LastIndexOf('.') + 1)..];
                if (tld.Length >= 2 && tld.All(char.IsLetter)) return u2.AbsoluteUri;
            }
        }
        return _s.SearchUrl(s);
    }

    void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        _fullscreen = on;
        SuspendLayout();
        if (on)
        {
            _fsPrevState = WindowState;
            _fsPrevBorder = FormBorderStyle;
            _strip.Visible = _toolbar.Visible = false;
            FormBorderStyle = FormBorderStyle.None;
            if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
            WindowState = FormWindowState.Maximized;
        }
        else
        {
            _strip.Visible = _toolbar.Visible = true;
            FormBorderStyle = _fsPrevBorder;
            WindowState = _fsPrevState;
        }
        ResumeLayout();
    }

    // ───────────────────────────── Keyboard ─────────────────────────────

    void OnAcceleratorKey(object? sender, CoreWebView2AcceleratorKeyPressedEventArgs e)
    {
        if (e.KeyEventKind is not (CoreWebView2KeyEventKind.KeyDown or CoreWebView2KeyEventKind.SystemKeyDown)) return;
        var cmd = MatchShortcut((Keys)(int)e.VirtualKey, ModifierKeys, fromPage: true);
        if (cmd == null) return;
        e.Handled = true;
        BeginInvoke(cmd);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var cmd = MatchShortcut(keyData & Keys.KeyCode, keyData & Keys.Modifiers, fromPage: false);
        if (cmd != null) { cmd(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    Action? MatchShortcut(Keys key, Keys mods, bool fromPage)
    {
        bool c = (mods & Keys.Control) != 0, sh = (mods & Keys.Shift) != 0, a = (mods & Keys.Alt) != 0;
        if (c && !a)
        {
            switch (key)
            {
                case Keys.T: return sh ? ReopenClosed : NewTab;
                case Keys.N when !sh: return NewTab;
                case Keys.W:
                case Keys.F4: return () => { if (_active != null) CloseTab(_active); };
                case Keys.L: return FocusAddress;
                case Keys.Tab: return () => Cycle(sh ? -1 : 1);
                case Keys.PageDown: return () => Cycle(1);
                case Keys.PageUp: return () => Cycle(-1);
                case Keys.M when sh: return ShowMemoryDetails;
                case >= Keys.D1 and <= Keys.D8:
                    int i = key - Keys.D1;
                    return () => { if (i < _tabs.Count) Activate(_tabs[i]); };
                case Keys.D9: return () => { if (_tabs.Count > 0) Activate(_tabs[^1]); };
                case Keys.R when !fromPage: return ReloadOrStop;
            }
        }
        if (a && !c && !sh)
        {
            if (key == Keys.D) return FocusAddress;
            if (!fromPage && key == Keys.Left) return GoBack;
            if (!fromPage && key == Keys.Right) return GoForward;
            if (key == Keys.Home) return () => NavigateActive(_s.HomePage);
        }
        if (!c && !a && !sh)
        {
            switch (key)
            {
                case Keys.F6: return FocusAddress;
                case Keys.F11: return () => SetFullscreen(!_fullscreen);
                case Keys.F5 when !fromPage || _active?.Controller == null: return ReloadOrStop;
                case Keys.Escape when _fullscreen && !(_active?.Web?.ContainsFullScreenElement ?? false):
                    return () => SetFullscreen(false);
            }
        }
        return null;
    }

    // ───────────────────────────── Menu ─────────────────────────────

    void BuildMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add("New tab            Ctrl+T", null, (_, _) => NewTab());
        _menu.Items.Add("Reopen closed tab  Ctrl+Shift+T", null, (_, _) => ReopenClosed());
        _menu.Items.Add(new ToolStripSeparator());

        var saver = new ToolStripMenuItem("Memory saver");
        foreach (var (name, desc) in new[]
        {
            ("Balanced", "sleep after 1 min, unload after 30 min, max 6 awake"),
            ("Strong", "sleep after 15 s, unload after 5 min, max 3 awake"),
            ("Extreme", "sleep after 5 s, unload after 1 min, only the open tab stays awake"),
        })
        {
            var item = new ToolStripMenuItem($"{name}  ({desc})") { Checked = _s.MemorySaver == name };
            item.Click += (_, _) => { _s.MemorySaver = name; _s.Save(); BuildMenu(); RunMemoryPolicy(); };
            saver.DropDownItems.Add(item);
        }
        _menu.Items.Add(saver);

        var eco = new ToolStripMenuItem("Eco engine (low-memory Chromium flags)") { Checked = _s.EcoEngine };
        eco.Click += (_, _) =>
        {
            _s.EcoEngine = !_s.EcoEngine;
            _s.Save();
            BuildMenu();
            if (MessageBox.Show(this, "Restart NORYVI now to apply the engine change?", "NORYVI",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Application.Restart();
        };
        _menu.Items.Add(eco);

        var gpu = new ToolStripMenuItem("GPU acceleration (smoother video, uses more RAM)") { Checked = _s.GpuAcceleration };
        gpu.Click += (_, _) =>
        {
            _s.GpuAcceleration = !_s.GpuAcceleration;
            _s.Save();
            BuildMenu();
            if (MessageBox.Show(this, "Restart NORYVI now to apply the engine change?", "NORYVI",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Application.Restart();
        };
        _menu.Items.Add(gpu);

        var ads = new ToolStripMenuItem($"Block ads and trackers ({AdBlocker.Count} domains)") { Checked = _s.BlockAds };
        ads.Click += (_, _) => ToggleAdblock();
        _menu.Items.Add(ads);

        _menu.Items.Add("Put background tabs to sleep now", null, (_, _) => RunMemoryPolicy(force: true));
        _menu.Items.Add("Memory details…     Ctrl+Shift+M", null, (_, _) => ShowMemoryDetails());
        _menu.Items.Add(new ToolStripSeparator());

        var search = new ToolStripMenuItem("Search engine");
        foreach (var name in Settings.Engines.Keys)
        {
            var item = new ToolStripMenuItem(name) { Checked = _s.SearchEngine == name };
            item.Click += (_, _) => { _s.SearchEngine = name; _s.Save(); BuildMenu(); };
            search.DropDownItems.Add(item);
        }
        _menu.Items.Add(search);

        _menu.Items.Add("Set this page as home page", null, (_, _) =>
        {
            if (_active is { Url.Length: > 0 } t) { _s.HomePage = t.Url; _s.Save(); }
        });
        var restore = new ToolStripMenuItem("Restore tabs on startup") { Checked = _s.RestoreSession };
        restore.Click += (_, _) => { _s.RestoreSession = !_s.RestoreSession; _s.Save(); BuildMenu(); };
        _menu.Items.Add(restore);
        _menu.Items.Add("Clear browsing data", null, async (_, _) =>
        {
            var w = _tabs.Select(t => t.Web).FirstOrDefault(w => w != null);
            if (w == null) { MessageBox.Show(this, "Open any page first, then try again.", "NORYVI"); return; }
            if (MessageBox.Show(this, "Delete cookies, cache, history and site data?", "NORYVI",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            await w.Profile.ClearBrowsingDataAsync();
            MessageBox.Show(this, "Browsing data cleared.", "NORYVI");
        });
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("About NORYVI", null, (_, _) => MessageBox.Show(this,
            "NORYVI 0.1 - the lightweight browser.\n\n" +
            "• Tabs fall asleep in the background and are unloaded completely.\n" +
            "• Restored and Ctrl+clicked tabs use no memory until you open them.\n" +
            "• The new tab page is native: no web page is loaded for it.\n" +
            "• Built-in ad and tracker blocking.\n" +
            "• Engine runs with Chromium's low-memory flags and software rendering.\n\n" +
            "Engine: Microsoft Edge WebView2 " + SafeVersion(), "About NORYVI"));
        _menu.Items.Add("Exit", null, (_, _) => Close());

        foreach (ToolStripItem i in _menu.Items) i.ForeColor = Theme.Text;
    }

    static string SafeVersion()
    {
        try { return CoreWebView2Environment.GetAvailableBrowserVersionString(); } catch { return "(not found)"; }
    }

    void ToggleAdblock()
    {
        _s.BlockAds = !_s.BlockAds;
        _s.Save();
        foreach (var t in _tabs)
        {
            if (t.Web is not { } w) continue;
            try
            {
                if (_s.BlockAds) w.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                else w.RemoveWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            }
            catch { }
        }
        BuildMenu();
        UpdateShield();
    }

    // ───────────────────────── Memory details ─────────────────────────

    async Task<string> BuildMemoryReportAsync()
    {
        static string Mb(long b) => $"{b / (1024.0 * 1024.0),8:0.0} MB";
        var sb = new StringBuilder();
        long self = Native.PrivateWorkingSet(Environment.ProcessId);
        long total = self;
        sb.AppendLine("PROCESSES (private working set, the number Task Manager shows)");
        sb.AppendLine($"  {"NORYVI shell",-22}{Mb(self)}");

        if (_env is { } env)
        {
            try
            {
                var infos = await env.GetProcessExtendedInfosAsync();
                foreach (var x in infos.OrderBy(x => x.ProcessInfo.Kind))
                {
                    long b = Native.PrivateWorkingSet(x.ProcessInfo.ProcessId);
                    total += b;
                    var frames = x.AssociatedFrameInfos
                        .Select(f => Uri.TryCreate(f.Source, UriKind.Absolute, out var u) ? u.Host : "")
                        .Where(h => h.Length > 0).Distinct().Take(3);
                    var label = $"{x.ProcessInfo.Kind} #{x.ProcessInfo.ProcessId}";
                    sb.AppendLine($"  {label,-22}{Mb(b)}  {string.Join(", ", frames)}");
                }
            }
            catch { sb.AppendLine("  (engine process list unavailable)"); }
        }
        else sb.AppendLine("  Engine is not running: no tab is awake, so it uses 0 MB.");

        sb.AppendLine($"  {"TOTAL",-22}{Mb(total)}");
        sb.AppendLine();
        sb.AppendLine("TABS");
        foreach (var t in _tabs)
        {
            var mark = t == _active ? ">" : " ";
            var title = t.Title.Length > 46 ? t.Title[..45] + "…" : t.Title;
            sb.AppendLine($" {mark} {title,-48} {t.StateText}");
        }
        sb.AppendLine();
        var (sleepS, unloadMin, maxAwake) = _s.Saver;
        sb.AppendLine($"Memory saver: {_s.MemorySaver} (sleep {sleepS}s, unload {unloadMin} min, max {maxAwake} awake)");
        sb.AppendLine($"Eco engine: {(_s.EcoEngine ? "on" : "off")}   GPU: {(_s.GpuAcceleration ? "on" : "off (software rendering)")}   Ad blocking: {(_s.BlockAds ? "on" : "off")}");
        sb.AppendLine($"System memory in use: {Native.MemoryLoadPercent()}%");
        return sb.ToString();
    }

    void ShowMemoryDetails()
    {
        int S(int v) => v * DeviceDpi / 96;
        using var f = new Form
        {
            Text = "NORYVI - Memory", StartPosition = FormStartPosition.CenterParent,
            Size = new Size(S(760), S(520)), BackColor = Theme.Bar, ForeColor = Theme.Text,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Icon = Icon,
            AutoScaleMode = AutoScaleMode.None,
        };
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None, BackColor = Theme.Page, ForeColor = Theme.Text, WordWrap = false,
            Font = new Font("Consolas", S(13), GraphicsUnit.Pixel),
        };
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = S(48), FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(S(8)), BackColor = Theme.Bar,
        };
        Button Btn(string text)
        {
            var b = new Button
            {
                Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Field,
                ForeColor = Theme.Text, Padding = new Padding(S(6), S(2), S(6), S(2)),
                Font = new Font("Segoe UI", S(13), GraphicsUnit.Pixel),
            };
            b.FlatAppearance.BorderColor = Theme.Hover;
            return b;
        }
        var close = Btn("Close");
        var refresh = Btn("Refresh");
        var sleep = Btn("Sleep background tabs now");
        close.Click += (_, _) => f.Close();
        async Task Fill() { box.Text = await BuildMemoryReportAsync(); box.Select(0, 0); }
        refresh.Click += async (_, _) => await Fill();
        sleep.Click += async (_, _) => { RunMemoryPolicy(force: true); await Task.Delay(1500); await Fill(); };
        bar.Controls.AddRange([close, refresh, sleep]);
        f.Controls.Add(box);
        f.Controls.Add(bar);
        f.Shown += async (_, _) => { Native.UseDarkTitleBar(f.Handle); await Fill(); };
        f.ShowDialog(this);
    }

    // ───────────────────────────── Window ─────────────────────────────

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.UseDarkTitleBar(Handle);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        int activeIndex = -1;
        if (_s.RestoreSession && _s.Session.Count > 0)
        {
            // Restored tabs are created unloaded: zero memory until you click one.
            foreach (var st in _s.Session.Where(x => x.Url.Length > 0))
                _tabs.Add(new BrowserTab { Url = st.Url, Title = string.IsNullOrEmpty(st.Title) ? PrettyTitle(st.Url) : st.Title });
            activeIndex = Math.Clamp(_s.ActiveIndex, 0, Math.Max(0, _tabs.Count - 1));
        }
        // URLs from the command line: the last one opens, the others wait unloaded (0 MB).
        foreach (var arg in _startUrls)
        {
            if (NormalizeInput(arg) is not { } url) continue;
            _tabs.Add(new BrowserTab { Url = url, Title = PrettyTitle(url) });
            activeIndex = _tabs.Count - 1;
        }
        if (_tabs.Count == 0)
        {
            _tabs.Add(new BrowserTab());
            activeIndex = 0;
        }
        if (_visitAllSeconds > 0 && _tabs.Count > 1) _ = VisitAllAsync(_visitAllSeconds);
        else Activate(_tabs[activeIndex]);
        UpdateRam();
        _timer.Start();
    }

    async Task VisitAllAsync(int seconds)
    {
        foreach (var t in _tabs.ToArray())
        {
            if (_closing) return;
            Activate(t);
            await Task.Delay(seconds * 1000);
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDpi();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel) return;
        _closing = true;
        _timer.Stop();

        var saved = new List<SavedTab>();
        int activeSaved = 0;
        foreach (var t in _tabs)
        {
            var url = t.Url;
            try { if (t.Web is { } w) url = w.Source; } catch { }
            if (string.IsNullOrEmpty(url) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) continue;
            if (t == _active) activeSaved = saved.Count;
            saved.Add(new SavedTab { Url = url, Title = t.Title });
        }
        _s.Session = saved;
        _s.ActiveIndex = activeSaved;

        var b = WindowState == FormWindowState.Normal && !_fullscreen ? Bounds : RestoreBounds;
        _s.WinX = b.X; _s.WinY = b.Y; _s.WinW = b.Width; _s.WinH = b.Height;
        _s.WinMaximized = WindowState == FormWindowState.Maximized && !_fullscreen;
        _s.Save();
    }

    void LoadWindowBounds()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        var want = new Rectangle(_s.WinX, _s.WinY, _s.WinW, _s.WinH);
        if (_s.WinX != int.MinValue && _s.WinW >= 400 && _s.WinH >= 300 &&
            Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(want)))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = want;
        }
        else
        {
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(Math.Min(1280, area.Width * 9 / 10), Math.Min(820, area.Height * 9 / 10));
        }
        if (_s.WinMaximized) WindowState = FormWindowState.Maximized;
    }

    void ApplyDpi()
    {
        float k = DeviceDpi / 96f;
        Font F(string family, float px, FontStyle style = FontStyle.Regular) => new(family, px * k, style, GraphicsUnit.Pixel);

        _strip.Dpi = DeviceDpi;
        _strip.Font = F("Segoe UI", 12.5f);
        _strip.GlyphFont = F(Theme.GlyphFamily, 12f);
        _strip.SmallGlyphFont = F(Theme.GlyphFamily, 9f);
        _strip.Height = (int)(38 * k);

        _toolbar.Height = (int)(44 * k);
        _address.Font = F("Segoe UI", 14f);
        var glyph = F(Theme.GlyphFamily, 14f);
        foreach (var b in new[] { _back, _fwd, _reload, _home, _menuBtn }) b.Font = glyph;
        _shield.Font = _ram.Font = F("Segoe UI", 12.5f);
        _shield.GlyphFont = _ram.GlyphFont = F(Theme.GlyphFamily, 13f);

        _host.BigFont = F("Segoe UI Light", 46f);
        _host.SmallFont = F("Segoe UI", 14f);
        LayoutToolbar();
        _strip.Invalidate();
        _host.Invalidate();
    }

    void LayoutToolbar()
    {
        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
        int h = _toolbar.Height, b = S(34), y = (h - b) / 2, x = S(8);
        foreach (var btn in new[] { _back, _fwd, _reload, _home })
        {
            btn.Bounds = new Rectangle(x, y, b, b);
            x += b + S(2);
        }
        int right = _toolbar.Width - S(8);
        _menuBtn.Bounds = new Rectangle(right - b, y, b, b);
        right = _menuBtn.Left - S(4);
        _ram.Bounds = new Rectangle(right - S(76), y, S(76), b);
        right = _ram.Left - S(2);
        _shield.Bounds = new Rectangle(right - S(62), y, S(62), b);
        right = _shield.Left - S(8);

        int ah = S(34);
        _addrBox.Bounds = new Rectangle(x + S(6), (h - ah) / 2, Math.Max(S(60), right - x - S(6)), ah);
        int pad = S(16);
        _address.Bounds = new Rectangle(pad, (ah - _address.Height) / 2, _addrBox.Width - pad * 2, _address.Height);
    }

    static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var p = Theme.Round(new Rectangle(1, 1, 29, 29), 8);
            using var bg = new SolidBrush(Theme.Accent);
            g.FillPath(bg, p);
            using var f = new Font("Segoe UI", 20, FontStyle.Bold, GraphicsUnit.Pixel);
            using var fg = new SolidBrush(Theme.Strip);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("N", f, fg, new RectangleF(0, 1, 32, 32), sf);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
