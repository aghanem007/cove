using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cove;

internal static partial class WebSearch
{
    internal const string Saved = "Saved sources", Official = "Cornell LII + IRS";
    internal static bool IsReader(SearchTrace? trace) => trace?.Provider is Saved or Official;
    internal static bool Covered(string query) => Statute(query) == "351";
    const string Law = "https://www.law.cornell.edu/uscode/text/26/";
    const string Pub = "https://www.irs.gov/publications/p";

    // Only document locators live in code. Save the actual normalized passages for offline use.
    internal static async Task<SearchTrace> ReadReferences(string query, CancellationToken ct)
    {
        var urls = new[] { Law + "351", Law + "368", Pub + "542", Pub + "544" };
        var pages = await Task.WhenAll(urls.Select(async url =>
        {
            var (final, html) = await Get(new Uri(url), true, ct);
            if (final.AbsoluteUri != url) throw new InvalidDataException();
            return Doc(html).DocumentNode;
        }));
        var items = new List<Evidence>();
        void Section(int page, string id, string title, string selector = "")
        {
            var node = pages[page].SelectSingleNode($"//a[@name='{id}']/parent::div" + selector);
            var s = Clean(node?.InnerText ?? "").Replace("propertyIf", "property If");
            if (s.Length is < 60 or > 800) throw new InvalidDataException();
            items.Add(new(title, urls[page] + "#" + id, s, "Statute", "Check effective date"));
        }
        void Guidance(int page, string title, string start, string end)
        {
            var text = Clean(pages[page].InnerText);
            int a = text.IndexOf(start, StringComparison.Ordinal);
            if (a < 0) throw new InvalidDataException(start);
            int b = text.IndexOf(end, a, StringComparison.Ordinal);
            if (b < a || b - a > 680) throw new InvalidDataException(end);
            items.Add(new(title, urls[page], text[a..(b + end.Length)], "IRS guidance", "Check current edition"));
        }
        Section(0, "a", "26 USC §351(a)", "//p");
        Guidance(2, "IRS 542 · Control", "To be in control of a corporation", "each class of nonvoting stock.");
        Section(0, "b", "26 USC §351(b)");
        Guidance(3, "IRS 544 · Services", "The term “property” does not include services", "income to the recipient.");
        Guidance(3, "IRS 544 · Example", "You transfer property worth $35,000", "services you rendered to the corporation.");
        Section(1, "c", "26 USC §368(c)");
        return new(query, Official, DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'"), items);
    }
    internal static SearchTrace Snapshot(string query)
    {
        using var stream = typeof(WebSearch).Assembly.GetManifestResourceStream("Cove.References.json")!;
        return JsonSerializer.Deserialize<SearchTrace>(stream)! with { Query = query, Provider = Saved };
    }
    internal static string Outline(SearchTrace trace)
    {
        string[] labels = ["The basic rule", "Who must have control?", "Cash or other property (boot)", "Stock for services", "Worked IRS example"];
        var order = new List<int> { 0, 1, 2, 3, 4 };
        string[] terms = ["", @"control|voting|80%", @"cash|money|boot|\(b\)", @"services|\(d\)", @"example"];
        int focus = Array.FindIndex(terms, 1, t => Regex.IsMatch(trace.Query, t, RegexOptions.IgnoreCase));
        if (focus > 0) { order.Remove(focus); order.Insert(0, focus); }
        return string.Join("\n\n", order.Select(i =>
        {
            string passage = trace.Sources[i].Text;
            if (i == 2) passage = Regex.Replace(passage, @"^\(b\) Receipt of property\s*", "");
            return $"{labels[i]}\n{passage} [{i + 1}]" + (i == 1 ? " [6]" : "");
        }));
    }
}
