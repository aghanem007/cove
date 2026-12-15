using System.Text.RegularExpressions;
using System.Text.Json;
namespace Cove;

internal static partial class WebSearch
{
    internal const string Mdn = "MDN", Python = "Python docs";
    internal static readonly string[] Providers = [Bing, Wiki, Mdn, Python];
    static string Symbol(string s) => Regex.Match(s, @"\b[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+(?:\(\))?").Value.TrimEnd('(', ')');
    internal static string First(string s)
    {
        if (Symbol(s) != "")
        {
            if (Regex.IsMatch(s, @"(?i)\bpython\b")) return Python;
            if (Regex.IsMatch(s, @"(?i)\b(javascript|js|typescript)\b")) return Mdn;
        }
        if (Statute(s) != "" || Regex.IsMatch(s, @"(?i)\b(latest|today|current\w*|news|now|yesterday|this week|recently)\b")) return Bing;
        return Wiki;
    }
    internal static string Alternate(string provider) => provider == Bing ? Wiki : Bing;
    internal static string Suggest(string question, string provider)
    {
        if (question.Length > 240) return question;
        var symbol = Symbol(question);
        if (provider == Python || provider == Mdn) return symbol == "" ? Keywords(question) : symbol;
        if (Statute(question) != "") return question;
        var words = Regex.Matches(question, @"[\p{L}\d]+(?:-[\p{L}\d]+)*")
            .Select(m => m.Value).Where(t => !Filler.Contains(t) && !Regex.IsMatch(t, @"(?i)^(has|had|long|was|did|can|its|into|this|or|still|count|as|from|at|year|kind|uses?|please|sources|call|both|most|recently|today|first|which|one|wins|true|that|value)$"))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (words.Length == 0 || symbol != "" || Regex.IsMatch(question, @"\b\p{Lu}\p{L}+-\p{Lu}\p{L}+")) return Keywords(question);
        if (provider == Wiki) return string.Join(" ", words.Take(8));
        var named = words.Where(w => char.IsUpper(w[0])).ToArray();
        if (named.Length > 0) return string.Join(" ", named.Take(4).Concat(words.Except(named).Take(2)));
        if (Regex.IsMatch(question, @"(?i)\b(of|does|for)\s+(?:an? |the )?[\p{L}-]+\W*(?:have\W*)?$"))
            return words.Last();
        return string.Join(" ", words.Take(6));
    }
    static Uri IndexPage(string symbol)
    {
        var word = symbol.Split('.').Last().TrimEnd('(', ')');
        char initial = word.Length == 0 ? ' ' : char.ToUpperInvariant(word[0]);
        if (initial is < 'A' or > 'Z') throw new ArgumentException();
        return new Uri($"https://docs.python.org/3/genindex-{initial}.html");
    }
    static IEnumerable<Hit> PythonHits(string html, string symbol)
    {
        var root = IndexPage(symbol);
        foreach (var link in Doc(html).DocumentNode.Descendants("a"))
        {
            if (!Uri.TryCreate(root, link.GetAttributeValue("href", ""), out var u) || u.IdnHost != root.IdnHost || !Allowed(u)) continue;
            if (u.Fragment.Equals("#" + symbol, StringComparison.OrdinalIgnoreCase))
                yield return new(symbol + " · Python documentation", u.AbsoluteUri, "");
        }
    }
    static IEnumerable<Hit> MdnHits(string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        foreach (var result in doc.RootElement.GetProperty("documents").EnumerateArray())
        {
            var path = result.GetProperty("mdn_url").GetString();
            if (path?.StartsWith("/en-US/docs/") == true)
                yield return new(result.GetProperty("title").GetString() ?? "", "https://developer.mozilla.org" + path,
                    result.TryGetProperty("summary", out var s) ? s.GetString() ?? "" : "");
        }
    }
}
