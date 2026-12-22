namespace Noryvi;

/// <summary>
/// Host-based ad &amp; tracker blocker. Blocked requests never reach the renderer,
/// which saves the memory those scripts, frames and images would have used.
/// Lookups are allocation-free (span-based HashSet lookup walking parent domains).
/// Extra hosts can be added in %LOCALAPPDATA%\NORYVI\blocklist.txt
/// (plain hosts, "0.0.0.0 host" hosts-file lines, or "||host^" lines).
/// </summary>
static class AdBlocker
{
    static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase);
    static HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _lookup;

    public static int Count => Hosts.Count;

    static readonly string[] BuiltIn =
    [
        // Google ads / analytics
        "doubleclick.net", "googlesyndication.com", "googleadservices.com", "google-analytics.com",
        "googletagservices.com", "adservice.google.com", "analytics.google.com", "googleoptimize.com", "2mdn.net",
        // Ad exchanges / SSPs / DSPs
        "adnxs.com", "adsrvr.org", "amazon-adsystem.com", "criteo.com", "criteo.net", "taboola.com", "outbrain.com",
        "zemanta.com", "rubiconproject.com", "pubmatic.com", "openx.net", "casalemedia.com", "indexww.com",
        "advertising.com", "adform.net", "adroll.com", "bidswitch.net", "smartadserver.com", "yieldmo.com",
        "teads.tv", "33across.com", "sharethrough.com", "contextweb.com", "media.net", "revcontent.com",
        "mgid.com", "zedo.com", "serving-sys.com", "sizmek.com", "lijit.com", "sovrn.com", "gumgum.com",
        "kargo.com", "triplelift.com", "3lift.com", "districtm.io", "emxdgt.com", "sonobi.com",
        "spotxchange.com", "spotx.tv", "springserve.com", "tremorhub.com", "yieldlab.net", "adition.com",
        "stickyadstv.com", "admixer.net", "adkernel.com", "lkqd.net", "innovid.com", "flashtalking.com",
        "adtechus.com", "atdmt.com", "adsymptotic.com", "mathtag.com", "turn.com", "simpli.fi", "rfihub.com",
        "w55c.net", "owneriq.net", "acuityplatform.com", "adgrx.com", "brealtime.com", "adcolony.com",
        "applovin.com", "inmobi.com", "popads.net", "popcash.net", "propellerads.com", "exoclick.com",
        "juicyads.com", "trafficjunky.net", "adsterra.com", "hilltopads.net", "onclickads.net",
        "adskeeper.co.uk", "adsco.re", "moatads.com", "adsafeprotected.com", "doubleverify.com",
        // Trackers / data brokers / session recorders
        "scorecardresearch.com", "quantserve.com", "quantcount.com", "chartbeat.com", "chartbeat.net",
        "hotjar.com", "mouseflow.com", "crazyegg.com", "fullstory.com", "clarity.ms", "bat.bing.com",
        "nr-data.net", "imrworldwide.com", "krxd.net", "bluekai.com", "demdex.net", "omtrdc.net",
        "everesttech.net", "rlcdn.com", "agkn.com", "tapad.com", "crwdcntrl.net", "exelator.com",
        "eyeota.net", "hs-analytics.net", "hsadspixel.net", "mixpanel.com", "mc.yandex.ru", "an.yandex.ru",
        "ads-twitter.com", "analytics.twitter.com", "ads.linkedin.com", "analytics.tiktok.com",
        "tr.snapchat.com", "ads.pinterest.com", "ct.pinterest.com", "adsappier.com", "addthis.com",
        "sharethis.com", "bounceexchange.com", "pixel.wp.com", "stats.wp.com",
    ];

    public static void Load()
    {
        foreach (var h in BuiltIn) Hosts.Add(h);
        try
        {
            var path = Path.Combine(Settings.DataDir, "blocklist.txt");
            if (File.Exists(path))
                foreach (var raw in File.ReadLines(path))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line[0] is '#' or '!') continue;
                    int sp = line.LastIndexOfAny([' ', '\t']);
                    if (sp >= 0) line = line[(sp + 1)..];          // hosts-file format
                    if (line.StartsWith("||")) line = line[2..];   // adblock format
                    line = line.TrimEnd('^', '/');
                    if (line.Length > 0 && line.Contains('.')) Hosts.Add(line);
                }
        }
        catch { /* ignore a bad user list */ }
        _lookup = Hosts.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    public static bool IsBlocked(string url)
    {
        ReadOnlySpan<char> s = url;
        int scheme = s.IndexOf("://");
        if (scheme < 0) return false;
        s = s[(scheme + 3)..];
        int end = s.IndexOfAny('/', '?', '#');
        if (end >= 0) s = s[..end];
        int at = s.LastIndexOf('@');
        if (at >= 0) s = s[(at + 1)..];
        int colon = s.LastIndexOf(':');
        if (colon >= 0 && !s.Contains(']')) s = s[..colon];

        // Check host, then each parent domain: a.b.ads.com -> b.ads.com -> ads.com
        while (true)
        {
            if (_lookup.Contains(s)) return true;
            int dot = s.IndexOf('.');
            if (dot < 0) return false;
            s = s[(dot + 1)..];
            if (s.IndexOf('.') < 0) return false; // don't match bare TLDs
        }
    }
}
