using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Reading public web pages and searching the web. Read-only, public addresses only.</summary>
public static class WebTools
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All, ConnectCallback = Connect })
    { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>
    /// The address is checked again at the moment of connecting, and the connection goes to exactly the checked address,
    /// so a site cannot pass the first check and then point its name at this computer. A proxy set up on this PC is left alone.
    /// </summary>
    private static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var end = context.DnsEndPoint;
        var asked = context.InitialRequestMessage.RequestUri!;
        bool direct = end.Host.Trim('[', ']').Equals(asked.IdnHost, StringComparison.OrdinalIgnoreCase) && end.Port == asked.Port;
        var ips = IPAddress.TryParse(end.Host.Trim('[', ']'), out var literal) ? [literal] : await Dns.GetHostAddressesAsync(end.Host, ct);
        if (direct && ips.Any(i => !IsPublic(i))) throw new ToolException("Local or private network addresses are not allowed.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await socket.ConnectAsync(ips, end.Port, ct); return new NetworkStream(socket, ownsSocket: true); }
        catch { socket.Dispose(); throw; }
    }

    static WebTools()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Eychi/1.0");
        Http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("uz,en;q=0.8,ru;q=0.6");
    }

    public static void Register(ToolRegistry r)
    {
        r.Add(new ToolDef("youtube_search",
            "Get the first YouTube videos (title and link) for a query in about a second, without opening a browser. Always use this when the user wants a video LINK (to send, save or paste). Open the browser only if they want to watch.",
            Arg.Schema("""{"type":"object","properties":{"query":{"type":"string"}},"required":["query"]}"""),
            a => "YouTube’da qidirilmoqda: " + Arg.Cut(a.Str("query", false, 100), 30),
            async (a, ctx) =>
            {
                var q = a.Str("query", true, 200);
                ctx.Log?.Write("search", "YouTube: " + q);
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(q));
                req.Headers.Add("Cookie", "CONSENT=YES+1");
                using var res = await Http.SendAsync(req, ctx.Ct);
                var list = ParseYouTube(await res.Content.ReadAsStringAsync(ctx.Ct));
                return list.Length > 0 ? FileTools.Untrusted("YouTube", list) : "No results could be read. Use the browser instead.";
            }));

        r.Add(new ToolDef("fetch_url",
            "Download and read a public web page (or a PDF link) as plain text. Only public http/https addresses. Use for facts, articles, school or government pages.",
            Arg.Schema("""{"type":"object","properties":{"url":{"type":"string"},"max_chars":{"type":"integer","description":"default 15000, max 60000"}},"required":["url"]}"""),
            a => "Sayt o‘qilmoqda: " + HostOf(a.Str("url", false, 500)),
            async (a, ctx) =>
            {
                var url = a.Str("url", true, 2000).Trim();
                var text = await Fetch(url, a.Int("max_chars", 15000, 1000, 60000), ctx.Ct);
                ctx.Log?.Write("web", url);
                return FileTools.Untrusted(HostOf(url), text);
            }));

        r.Add(new ToolDef("web_search",
            "Search the web and get the top results (title, link, snippet). Best-effort; follow up with fetch_url to read a result. Use English or Russian queries too, they often find more.",
            Arg.Schema("""{"type":"object","properties":{"query":{"type":"string"}},"required":["query"]}"""),
            a => "Internetda qidirilmoqda: " + Arg.Cut(a.Str("query", false, 100), 50),
            async (a, ctx) =>
            {
                var q = a.Str("query", true, 300);
                ctx.Log?.Write("search", q);
                return FileTools.Untrusted("web search", await Search(q, ctx.Ct));
            }));
    }

    /// <summary>Up to five "title - link" lines from a YouTube results page (ads and shelves of other kinds are not videoRenderer).</summary>
    public static string ParseYouTube(string html)
    {
        var sb = new StringBuilder();
        var found = Regex.Matches(html, "\"videoRenderer\":\\{\"videoId\":\"([\\w-]{11})\".*?\"title\":\\{\"runs\":\\[\\{\"text\":\"((?:\\\\.|[^\"\\\\])*)\"");
        foreach (Match m in found.Take(5))
        {
            string title;
            try { title = System.Text.Json.JsonSerializer.Deserialize<string>("\"" + m.Groups[2].Value + "\"") ?? ""; }
            catch (System.Text.Json.JsonException) { title = m.Groups[2].Value; }
            sb.Append(title).Append(" - https://www.youtube.com/watch?v=").Append(m.Groups[1].Value).Append('\n');
        }
        return sb.ToString();
    }

    private static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : Arg.Cut(url, 40);

    public static bool IsPublic(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
            var v = ip.GetAddressBytes();
            // only global unicast (2000::/3), without the ranges that carry an IPv4 address inside or are documentation
            if ((v[0] & 0xE0) != 0x20) return false;
            if (v[0] == 0x20 && v[1] == 0x02) return false;                                            // 6to4
            if (v[0] == 0x20 && v[1] == 0x01 && (v[2] == 0 && v[3] == 0 || v[2] == 0x0D && v[3] == 0xB8)) return false; // Teredo, documentation
            return true;
        }
        var b = ip.GetAddressBytes();
        return !(b[0] is 0 or 10 or 127 || b[0] == 169 && b[1] == 254 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 100 && b[1] is >= 64 and <= 127 || b[0] >= 224
            || b[0] == 192 && b[1] == 0 && b[2] is 0 or 2 || b[0] == 198 && b[1] is 18 or 19 || b[0] == 198 && b[1] == 51 && b[2] == 100 || b[0] == 203 && b[1] == 0 && b[2] == 113);
    }

    private static async Task CheckPublic(Uri uri, CancellationToken ct)
    {
        if (uri.Scheme is not ("http" or "https")) throw new ToolException("Only http and https addresses are allowed.");
        if (!string.IsNullOrEmpty(uri.UserInfo)) throw new ToolException("Addresses with a user name or password are not allowed.");
        if (!uri.DnsSafeHost.Contains('.') && !IPAddress.TryParse(uri.DnsSafeHost, out _)) throw new ToolException("Local network addresses are not allowed.");
        IPAddress[] ips;
        try { ips = IPAddress.TryParse(uri.DnsSafeHost, out var lit) ? [lit] : await Dns.GetHostAddressesAsync(uri.DnsSafeHost, ct); }
        catch (SocketException) { throw new ToolException("Could not find that website: " + uri.Host); }
        if (ips.Length == 0 || ips.Any(i => !IsPublic(i))) throw new ToolException("Local or private network addresses are not allowed.");
    }

    public static async Task<string> Fetch(string url, int maxChars, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) throw new ToolException("That is not a valid web address. It must start with https://");
        for (int hop = 0; hop < 5; hop++)
        {
            await CheckPublic(uri, ct);
            try
            {
                using var res = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
                if ((int)res.StatusCode is >= 300 and < 400 && res.Headers.Location != null)
                {
                    uri = res.Headers.Location.IsAbsoluteUri ? res.Headers.Location : new Uri(uri, res.Headers.Location);
                    continue;
                }
                if (!res.IsSuccessStatusCode) throw new ToolException($"The website answered with error {(int)res.StatusCode}.");
                var type = res.Content.Headers.ContentType?.MediaType ?? "";
                using var stream = await res.Content.ReadAsStreamAsync(ct);
                using var buf = new MemoryStream();
                var chunk = new byte[16384]; int n;
                while ((n = await stream.ReadAsync(chunk, ct)) > 0)
                {
                    buf.Write(chunk, 0, n);
                    if (buf.Length > 5_000_000) throw new ToolException("The page is too large (over 5 MB).");
                }
                var bytes = buf.ToArray();
                if (type == "application/pdf" || bytes.Length > 4 && bytes[0] == '%' && bytes[1] == 'P' && bytes[2] == 'D' && bytes[3] == 'F')
                {
                    var tmp = Path.Combine(Path.GetTempPath(), "eychi-" + Guid.NewGuid().ToString("N") + ".pdf");
                    try { File.WriteAllBytes(tmp, bytes); return await Task.Run(() => DocReader.Read(tmp, maxChars), ct); }
                    finally { try { File.Delete(tmp); } catch { } }
                }
                var charset = res.Content.Headers.ContentType?.CharSet;
                string text;
                try { text = (charset != null ? Encoding.GetEncoding(charset) : new UTF8Encoding(false)).GetString(bytes); }
                catch (ArgumentException) { text = Encoding.UTF8.GetString(bytes); }
                if (type.Contains("html") || text.AsSpan(0, Math.Min(200, text.Length)).Contains("<html", StringComparison.OrdinalIgnoreCase)) text = HtmlToText(text);
                else if (!(type.StartsWith("text/") || type.Contains("json") || type.Contains("xml"))) throw new ToolException($"Cannot read this kind of content ({type}).");
                return Arg.Cut(text.Trim(), maxChars);
            }
            catch (HttpRequestException e) { throw new ToolException("Could not reach the website: " + e.Message); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new ToolException("The website took too long to answer."); }
        }
        throw new ToolException("Too many redirects.");
    }

    public static string HtmlToText(string html)
    {
        var s = Regex.Replace(html, @"<(script|style|noscript|svg|head|template|iframe)\b.*?</\1\s*>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<!--.*?-->", " ", RegexOptions.Singleline);
        s = Regex.Replace(s, @"<\s*(br|/p|/div|/li|/tr|/h[1-6]|/table|/section|/article|/ul|/ol)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<\s*(td|th)\b[^>]*>", " | ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<[^>]+>", " ");
        s = WebUtility.HtmlDecode(s);
        s = Regex.Replace(s, @"[ \t ]+", " ");
        s = Regex.Replace(s, @" ?\n ?", "\n");
        return Regex.Replace(s, @"\n{3,}", "\n\n").Trim();
    }

    private static async Task<string> Search(string query, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://html.duckduckgo.com/html/")
        { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["q"] = query }) };
        string html;
        try
        {
            using var res = await Http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) throw new ToolException($"Search is not available right now (error {(int)res.StatusCode}). Answer from your own knowledge and say that you could not search.");
            html = await res.Content.ReadAsStringAsync(ct);
        }
        catch (HttpRequestException e) { throw new ToolException("Search is not available: " + e.Message); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new ToolException("Search took too long."); }

        var sb = new StringBuilder(); int n = 0;
        foreach (Match m in Regex.Matches(html, @"<a[^>]*class=""result__a""[^>]*href=""(?<u>[^""]+)""[^>]*>(?<t>.*?)</a>.*?(?:<a[^>]*class=""result__snippet""[^>]*>(?<s>.*?)</a>)?", RegexOptions.Singleline))
        {
            var link = WebUtility.HtmlDecode(m.Groups["u"].Value);
            var uddg = Regex.Match(link, @"[?&]uddg=([^&]+)");
            if (uddg.Success) link = Uri.UnescapeDataString(uddg.Groups[1].Value);
            if (link.StartsWith("//")) link = "https:" + link;
            if (!link.StartsWith("http")) continue;
            sb.Append($"{++n}. {HtmlToText(m.Groups["t"].Value)}\n   {link}\n   {HtmlToText(m.Groups["s"].Value)}\n");
            if (n >= 8) break;
        }
        if (n == 0) throw new ToolException("No search results (the search service may be busy). Try different words, or answer from your own knowledge and say you could not search.");
        return sb.ToString();
    }
}
