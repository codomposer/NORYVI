namespace Noryvi;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var settings = Settings.Load();
        AdBlocker.Load();

        var urls = args.Where(a => !a.StartsWith('-')).ToArray();
        // --visit-all=N : open every start tab in turn, N seconds each (simulates reading them; used for benchmarks).
        int visitAll = args.Select(a => a.StartsWith("--visit-all=") && int.TryParse(a[12..], out var n) ? n : 0).Max(x => (int?)x) ?? 0;
        Application.Run(new BrowserForm(settings, urls, visitAll));
    }
}
