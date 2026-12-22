using Microsoft.Web.WebView2.Core;

namespace Noryvi;

/// <summary>
/// A tab is just a URL + title until it is shown. Only "awake" tabs own a WebView.
///   Blank     : no WebView, no URL (native start page, ~0 RAM)
///   Unloaded  : no WebView, has URL (sleeping, ~0 RAM, reloads on click)
///   Suspended : WebView frozen by TrySuspendAsync (scripts stopped, memory trimmed)
///   Awake     : normal live page
/// </summary>
sealed class BrowserTab
{
    public string Url = "";
    public string Title = "New tab";

    public CoreWebView2Controller? Controller;
    public CoreWebView2Environment? Env;
    public CoreWebView2? Web => Controller?.CoreWebView2;

    public Task? Creating;
    public string? PendingNav;

    public bool Closed;
    public bool Loading;
    public bool Audible;
    public bool Suspended;
    public bool Crashed;
    public int Blocked;
    public DateTime HiddenSince = DateTime.UtcNow;

    public bool IsUnloaded => Controller == null && Url.Length > 0;
    public bool IsSleeping => IsUnloaded || (Controller != null && Suspended);

    public string StateText =>
        Controller == null
            ? (Url.Length == 0 ? "New tab" : "Sleeping (unloaded, using no memory)")
            : Suspended ? "Sleeping (frozen, memory trimmed)" : "Awake";
}
