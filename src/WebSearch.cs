using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using HtmlAgilityPack;

namespace Cove;

public record Evidence(string Title, string Url, string Text, string Kind, string Date);
public record SearchTrace(string Query, string Provider, string Retrieved, List<Evidence> Sources, string? Sent = null, string? Review = null, string? Earlier = null, string? Ranking = null);
internal static partial class WebSearch
{
    internal const string Bing = "Bing", Wiki = "Wikipedia";
    internal static bool Public(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] is > 0 and < 224 and not 10 and not 127 &&
            !(b[0] == 100 && b[1] is >= 64 and <= 127 ||
              b[0] == 169 && b[1] == 254 || b[0] == 172 && b[1] is >= 16 and <= 31 ||
              b[0] == 192 && b[1] is 0 or 88 or 168 ||
              b[0] == 198 && (b[1] is 18 or 19 || b[1] == 51 && b[2] == 100) ||
              b[0] == 203 && b[1] == 0 && b[2] == 113 || ip.ToString() == "168.63.129.16");
    }
    internal static bool Allowed(Uri url) => url.IsAbsoluteUri && url.Scheme == "https" && url.Port == 443 &&
        url.UserInfo == "" && url.HostNameType == UriHostNameType.Dns && url.IdnHost.Contains('.') &&
        url.AbsoluteUri.Length <= 2048 && !Regex.IsMatch(url.IdnHost, @"(?:^|\.)(localhost|home|internal|local|lan|arpa|onion)\.?$", RegexOptions.IgnoreCase);

    static async ValueTask<Stream> Connect(SocketsHttpConnectionContext ctx, CancellationToken ct)
    {
        var ips = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, AddressFamily.InterNetwork, ct);
        if (ips.Length == 0 || ips.Any(ip => !Public(ip))) throw new HttpRequestException("Non-public address");
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(ips, 443, ct);
            return new NetworkStream(socket, true);
        }
        catch { socket.Dispose(); throw; }
    }
    static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        ConnectCallback = Connect,
        UseCookies = false,
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        MaxResponseHeadersLength = 32,
        PooledConnectionLifetime = TimeSpan.FromSeconds(30)
    });
    internal static Uri Redirect(Uri from, Uri location)
    {
        var next = new Uri(from, location);
        return Allowed(next) ? next : throw new InvalidDataException();
    }
#if HARNESS
    internal static int RequestCount;
#endif
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> Cooldown = new();
    static DateTimeOffset nextWiki;
    static readonly SemaphoreSlim wikiGate = new(1);
    static async Task Pace(Uri url, CancellationToken ct)
    {
        if (Cooldown.TryGetValue(url.IdnHost, out var until) && until > DateTimeOffset.UtcNow)
            throw new HttpRequestException("Provider cooling down", null, HttpStatusCode.TooManyRequests);
        if (url.IdnHost != "en.wikipedia.org") return;
        await wikiGate.WaitAsync(ct);
        try
        {
            var delay = nextWiki - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
            nextWiki = DateTimeOffset.UtcNow.AddMilliseconds(1050);
        }
        finally { wikiGate.Release(); }
    }
    static async Task<(Uri, string)> Get(Uri url, bool page, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(page ? 7 : 10));
        var ct = limit.Token;
        for (int hop = 0; hop <= 3; hop++)
        {
            if (!Allowed(url)) throw new InvalidDataException();
            await Pace(url, ct);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("Cove/1.0 (local search)");
#if HARNESS
            AuditEvents.Observe(req);
            Interlocked.Increment(ref RequestCount);
#endif
            using var response = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                var next = Redirect(url, response.Headers.Location ?? throw new InvalidDataException());
                if (!page && next.IdnHost != url.IdnHost) throw new InvalidDataException();
                url = next;
                continue;
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var now = DateTimeOffset.UtcNow;
                var end = response.Headers.RetryAfter?.Date ?? now + (response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(2));
                Cooldown[url.IdnHost] = end > now ? end : now.AddMinutes(2);
                throw new HttpRequestException("Provider cooling down", null, response.StatusCode);
            }
            if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException();
            var content = response.Content;
            if (page && content.Headers.ContentType?.MediaType is not ("text/html" or "application/xhtml+xml" or "text/plain"))
                throw new InvalidDataException();
            int max = page ? 2_200_000 : 350_000;
            if (content.Headers.ContentLength > max) throw new InvalidDataException();
            using var stream = await content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var bytes = new byte[16384];
            while (await stream.ReadAsync(bytes, ct) is int n && n > 0)
            {
                if (buffer.Length + n > max) throw new InvalidDataException();
                buffer.Write(bytes, 0, n);
            }
            return (url, Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length).TrimStart('\uFEFF'));
        }
        throw new InvalidDataException();
    }

    static string Clean(string s) => Regex.Replace(WebUtility.HtmlDecode(s), @"[\p{Cc}\p{Cf}\s]+", " ").Trim();
    static string Clip(string s, int n) => s.Length <= n ? s : s[..n] + "…";
    static HtmlDocument Doc(string html)
    {
        var d = new HtmlDocument { OptionMaxNestedChildNodes = 96, OptionReadEncoding = false };
        d.LoadHtml(html);
        foreach (var sup in d.DocumentNode.Descendants("sup").Where(n => n.HasClass("reference") || n.HasClass("footnote-reference")).ToArray()) sup.Remove();
        foreach (var tag in d.DocumentNode.Descendants().Where(n => n.Name is "script" or "style" or "noscript" or "nav" or "header" or "footer" or "aside" or "form" or "svg" or "template" || n.Attributes["hidden"] != null || n.GetAttributeValue("aria-hidden", "") == "true").ToArray())
            tag.Remove();
        return d;
    }
    internal record Hit(string Title, string Url, string Snippet, string? Section = null);
    internal static string Statute(string query) => Regex.Match(query,
        @"(?i)\b(?:I\.?R\.?C\.?|internal revenue code|26\s+U\.?S\.?C\.?)\s*(?:§|section|sec\.?)?\s*(?<number>\d{1,5}[a-z]?)\b|\bsection\s+(?<number>\d{1,5}[a-z]?)\s+of (?:the )?(?:IRC|internal revenue code)\b").Groups["number"].Value.ToUpperInvariant();
    internal static IEnumerable<Hit> Parse(string raw, string provider)
    {
        if (provider == Wiki)
        {
            using var json = JsonDocument.Parse(raw);
            foreach (var item in json.RootElement.GetProperty("pages").EnumerateArray())
                yield return new(item.GetProperty("title").GetString() ?? "",
                    "https://en.wikipedia.org/wiki/" + Uri.EscapeDataString(item.GetProperty("key").GetString()!),
                    Doc(item.GetProperty("excerpt").GetString() ?? "").DocumentNode.InnerText);
        }
        else
        {
            using var reader = XmlReader.Create(new StringReader(raw), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 350000
            });
            foreach (var item in XDocument.Load(reader).Descendants("item"))
                yield return new(item.Element("title")?.Value ?? "", item.Element("link")?.Value ?? "",
                    Doc(item.Element("description")?.Value ?? "").DocumentNode.InnerText);
        }
    }

    static IEnumerable<string> Terms(string s) => Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\d]{2,}")
        .Select(m => m.Value).Where(w => !(" a an of as the what are how is it who do for current which to in about on give me and does explain ".Contains(" " + w + " "))).Distinct();
    static string Stem(string term) => term.Length > 4 && term.EndsWith("s") && !term.EndsWith("ss") ? term[..^1] : term;
    static int Match(string s, string[] terms) => Terms(s).Select(Stem).Intersect(terms.Select(Stem)).Count();
    internal static string Passage(string html, string[] terms, out string date)
    {
        var doc = Doc(html);
        date = "Date unknown";
        foreach (var meta in doc.DocumentNode.Descendants("meta"))
        {
            string field = meta.GetAttributeValue("property", meta.GetAttributeValue("name", ""));
            if (field is "article:published_time" or "datePublished" or "article:modified_time" or "dateModified" &&
               DateTimeOffset.TryParse(meta.GetAttributeValue("content", ""), out var dt))
            {
                date = (field.Contains("modif", StringComparison.OrdinalIgnoreCase) ? "Updated " : "Published ") + dt.ToString("yyyy-MM-dd");
                break;
            }
        }
        var root = doc.DocumentNode.SelectSingleNode("//main|//article|//*[@id='content']") ?? doc.DocumentNode;
        var texts = root.Descendants().Where(n => n.Name is "p" or "blockquote" or "pre" or "dd" || n.Name == "li" && !n.Descendants("cite").Any() && !n.HasClass("reference") || n.HasClass("section") && !n.Descendants("p").Any())
            .Take(650).Select(n => Clean(n.InnerText)).Where(s => s.Length >= 36 && !Regex.IsMatch(s, @"(?i)cookie policy|enable javascript|captcha|skip to content|^↑|archived from the original")).Distinct().ToList();
        if (texts.Count == 0) texts.Add(Clean(root.InnerText));
        var chunks = texts.SelectMany((t, i) => Enumerable.Range(0, Math.Min(20, 1 + t.Length / 440))
            .Where(j => j * 440 < t.Length).Select(j => Clip(t[(j * 440)..] + (i + 1 < texts.Count && t.Length < 240 ? " " + texts[i + 1] : ""), 540)));
        var focus = terms.Where(x => !x.Contains('.') && x.Length >= 4).TakeLast(3).ToArray();
        var phrases = terms.Where(t => t.Contains('.')).ToArray();
        return chunks.Where(t => t.Length >= 42 && !Suspicious(t)).Select((t, i) => (t, i)).OrderByDescending(pair =>
        {
            var (t, i) = pair;
            int freshness = terms.Contains("recently") || terms.Contains("latest") ?
                Regex.Matches(t, @"\b20\d\d\b").Select(m => int.Parse(m.Value)).Any(y => y >= DateTime.UtcNow.Year - 3 && y <= DateTime.UtcNow.Year) ? 5 : 0 : 0;
            return freshness + (i == 0 ? 2 : i < 4 ? 1 : 0) +
            Match(t, terms) * 3 + Match(t, focus) + phrases.Count(p => t.Contains(p, StringComparison.OrdinalIgnoreCase)) * 8 +
            (Regex.IsMatch(t, @"\b\d+\b") ? 1 : 0);
        }).Select(p => p.t).FirstOrDefault() ?? "";
    }
    static async Task<Evidence?> Read(Hit h, string[] terms, CancellationToken ct)
    {
        if (!Uri.TryCreate(h.Url, UriKind.Absolute, out var uri) || !Allowed(uri)) return null;
        string title = Clip(Clean(h.Title), 115), snippet = Clip(Clean(h.Snippet), 340);
        try
        {
            var (final, html) = await Get(uri, true, ct);
            if (final.IdnHost == "en.wikipedia.org" && Regex.IsMatch(html, @"(?i)mw:PageProp/disambiguation|id=.disambigbox\b"))
                title = Clip(title, 90) + " (disambiguation)";
            if (h.Section != null && final.IdnHost == "www.law.cornell.edu" && final.AbsolutePath == uri.AbsolutePath)
            {
                var node = Doc(html).DocumentNode.SelectSingleNode(h.Section == "368(c)" ?
                    "//a[@name='c']/parent::div" : "//div[contains(@class,'subsection')]//p");
                if (node != null && Clean(node.InnerText).Length > 40)
                    return new(title, final.AbsoluteUri, Clip(Clean(node.InnerText), 590), "Statute", "Check effective date");
            }
            if (final.IdnHost == "docs.python.org" && uri.Fragment.Length > 1)
            {
                var id = uri.Fragment[1..];
                var node = Doc(html).DocumentNode.Descendants("dt").FirstOrDefault(n => n.Id == id);
                var definition = node?.SelectSingleNode("following-sibling::dd[1]");
                if (node != null && definition != null)
                {
                    foreach (var marker in definition.Descendants("a").Where(a => a.HasClass("footnote-reference")).ToArray()) marker.Remove();
                    var description = Clean(node.InnerText.Replace("¶", "") + " " + definition.InnerText.Split("For example")[0]);
                    return new(title, final.AbsoluteUri, Clip(description, 540), "Page", "Date unknown");
                }
            }
            var passage = Passage(html, terms, out var date);
            if (passage.Length > 0 && Match(passage, terms) > 0)
                return new(title, final.AbsoluteUri, passage, "Page", date);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { }
        return snippet.Length >= 45 && Match(snippet, terms) > 0 ?
            new(title, uri.AbsoluteUri, snippet, "Search snippet", "Date unknown") : null;
    }
    internal static Uri Endpoint(string provider, string query)
    {
        if (query.Length is < 1 or > 240 || string.IsNullOrWhiteSpace(query) || query.Any(char.IsControl))
            throw new ArgumentException();
        if (provider == Python) return IndexPage(query);
        var prefix = provider switch
        {
            Mdn => "https://developer.mozilla.org/api/v1/search?locale=en-US&q=",
            Bing => "https://www.bing.com/search?format=rss&q=",
            Wiki => "https://en.wikipedia.org/w/rest.php/v1/search/page?limit=6&q=",
            _ => throw new ArgumentException()
        };
        return new Uri(prefix + Uri.EscapeDataString(query));
    }
    internal static async Task<SearchTrace> Find(string query, string provider, IProgress<string> progress, CancellationToken token, string? sent = null)
    {
        sent ??= query;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(19));
        var ct = limit.Token;
        var priority = new List<Hit>();
        var section = Statute(sent);
        if (provider == Bing && section != "")
        {
            priority.Add(new("26 USC §" + section + " · Cornell LII", "https://www.law.cornell.edu/uscode/text/26/" + section, "", section));
            if (section == "351") priority.Add(new("26 USC §368(c) · Control", "https://www.law.cornell.edu/uscode/text/26/368#c", "", "368(c)"));
        }
        Hit[] results;
        try
        {
            var (_, raw) = await Get(Endpoint(provider, sent), false, ct);
            results = (provider == Python ? PythonHits(raw, sent) : provider == Mdn ? MdnHits(raw) : Parse(raw, provider)).ToArray();
        }
        catch (Exception) when (priority.Count > 0 && !ct.IsCancellationRequested) { results = []; }
        progress.Report("Reading public sources…");
        var symbols = Regex.Matches(query, @"\b\w+(?:\.\w+)+").Select(m => m.Value.ToLowerInvariant());
        var terms = symbols.Concat(Terms(query + " " + sent).Where(t => !Filler.Contains(t))).Take(18).ToArray();
        var names = Regex.Matches(sent, @"\b\p{Lu}[\p{L}]+(?: +\p{Lu}[\p{L}]+)+\b").Select(m => m.Value)
            .Where(n => !Filler.Contains(n.Split(' ')[0])).ToArray();
        var hits = results.Where(h => Uri.TryCreate(h.Url, UriKind.Absolute, out var url) && Allowed(url) &&
            (priority.Count == 0 || url.IdnHost != "www.law.cornell.edu") &&
            (provider != Bing || names.Length == 0 || names.Any(name => (h.Title + " " + h.Snippet).Contains(name, StringComparison.OrdinalIgnoreCase))) &&
            (provider is Python or Mdn || Match(h.Title + " " + h.Snippet + " " + h.Url, terms) >= 1))
            .DistinctBy(h => provider == Bing ? new Uri(h.Url).IdnHost : h.Url).Take(4);
        var pages = new List<Evidence?>();
        if (provider == Wiki)
        {
            foreach (var h in hits.Take(3))
            {
                ct.ThrowIfCancellationRequested();
                pages.Add(await Read(h, terms, ct));
            }
        }
        else pages.AddRange(await Task.WhenAll(priority.Concat(hits).Take(5).Select(h => Read(h, terms, ct))));
        ct.ThrowIfCancellationRequested();
        var sources = Ranked(pages.OfType<Evidence>().Where(p => p.Kind == "Statute" || provider is Python or Mdn || Match(p.Title + " " + p.Text, terms) >= Math.Min(2, terms.Length) || TitleFits(query, p.Title)), terms).Take(5).ToList();
        if (sources.Count >= 2 && sources[0].Kind == "Statute" && sources[1].Kind == "Statute") sources = sources.Take(2).ToList();
        return new(query, provider, DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'"), sources, sent);
    }
    internal static string Prompt(string query, List<Evidence> items) => JsonSerializer.Serialize(new
    {
        question = query,
        today = DateTime.UtcNow.ToString("yyyy-MM-dd"),
        evidence = items.Select((p, i) => new { id = i + 1, host = new Uri(p.Url).IdnHost, p.Title, p.Kind, p.Date, p.Text })
    }, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}
