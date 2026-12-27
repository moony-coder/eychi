using System.Diagnostics;
using System.Text.Json;
namespace Eychi.Services;

/// <summary>
/// Starts Chrome or Edge with its own profile (the teacher's everyday profile is never touched; logins made inside Eychi's browser stay there)
/// and talks to it over the DevTools port on this computer only.
/// Settings for special cases: EYCHI_BROWSER (path of another Chromium browser), EYCHI_BROWSER_PORT (default 9333), EYCHI_BROWSER_ARGS (extra start options; used by the tests for headless).
/// </summary>
public sealed class ChromeHost : IBrowserHost
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private Process? _launched;

    public static int Port => int.TryParse(Environment.GetEnvironmentVariable("EYCHI_BROWSER_PORT"), out var p) && p is > 0 and < 65536 ? p : 9333;
    private static string Base => $"http://127.0.0.1:{Port}";

    /// <summary>Stops only the browser process started by this host (used by tests and clean shutdown).</summary>
    public void CloseLaunched()
    {
        var p = _launched; _launched = null;
        if (p == null) return;
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch (Exception e) { Diagnostics.Swallowed("Eychi's browser not closed", e); }
        try { p.Dispose(); } catch { }
    }

    public async Task<IReadOnlyList<PageTarget>> Pages(CancellationToken ct)
    {
        var list = await Fetch(ct);
        if (list == null)
        {
            Launch();
            try
            {
                for (int i = 0; i < 24 && list == null; i++) { await Task.Delay(500, ct); list = await Fetch(ct); }
                if (list == null) throw new ToolException("The browser did not start.");
            }
            catch { CloseLaunched(); throw; } // never leave a half-started browser behind
        }
        if (list.Count == 0)
        {
            // the browser is running but has no page open (all windows closed): make one
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Put, Base + "/json/new?about:blank");
                using var res = await Http.SendAsync(req, ct);
                using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                if (ToTarget(d.RootElement) is { } t) list.Add(t);
            }
            catch (Exception e) when ((e is HttpRequestException or TaskCanceledException or JsonException) && !ct.IsCancellationRequested) { }
            if (list.Count == 0) throw new ToolException("The browser has no open page.");
        }
        return list;
    }

    public async Task<ICdp> Open(PageTarget page, CancellationToken ct) => await CdpSocket.Connect(page.WsUrl, ct);

    private static PageTarget? ToTarget(JsonElement t)
    {
        string S(string k) => t.TryGetProperty(k, out var v) ? v.GetString() ?? "" : "";
        if (S("type") != "page" || S("webSocketDebuggerUrl").Length == 0) return null;
        var url = S("url");
        if (url.StartsWith("devtools://", StringComparison.Ordinal)) return null;
        return new PageTarget(S("id"), url, S("title"), S("webSocketDebuggerUrl"));
    }

    private static async Task<List<PageTarget>?> Fetch(CancellationToken ct)
    {
        try
        {
            using var d = JsonDocument.Parse(await Http.GetStringAsync(Base + "/json/list", ct));
            return d.RootElement.EnumerateArray().Select(ToTarget).Where(t => t != null).Select(t => t!).ToList();
        }
        catch (Exception e) when ((e is HttpRequestException or TaskCanceledException or JsonException) && !ct.IsCancellationRequested) { return null; }
    }

    private static string? FindBrowser()
    {
        var custom = Environment.GetEnvironmentVariable("EYCHI_BROWSER");
        if (!string.IsNullOrWhiteSpace(custom)) return File.Exists(custom) ? custom : null;
        var roots = new[] { "ProgramFiles", "ProgramFiles(x86)", "LocalAppData" }.Select(v => Environment.GetEnvironmentVariable(v) ?? "");
        return roots.SelectMany(r => new[] { Path.Combine(r, @"Google\Chrome\Application\chrome.exe"), Path.Combine(r, @"Microsoft\Edge\Application\msedge.exe") })
            .FirstOrDefault(File.Exists);
    }

    private void Launch()
    {
        var exe = FindBrowser() ?? throw new ToolException("Chrome or Edge was not found.");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        psi.ArgumentList.Add($"--remote-debugging-port={Port}");
        psi.ArgumentList.Add("--user-data-dir=" + Path.Combine(Paths.DataFolder, "browser"));
        psi.ArgumentList.Add("--no-first-run");
        psi.ArgumentList.Add("--no-default-browser-check");
        foreach (var extra in (Environment.GetEnvironmentVariable("EYCHI_BROWSER_ARGS") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)) psi.ArgumentList.Add(extra);
        psi.ArgumentList.Add("about:blank");
        _launched = Process.Start(psi);
    }
}
