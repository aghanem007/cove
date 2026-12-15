using System.Text.RegularExpressions;
namespace Cove;

internal static partial class WebSearch
{
    internal static bool TitleFits(string prompt, string title)
    {
        var head = Terms(title.Split('(')[0]).ToArray();
        return head.Length > 0 && Match(prompt, head) == head.Length;
    }
    static readonly HashSet<string> Filler = new(("how give me break down explain when where which what who of to on in for under does did is do have are a the that an and it my tell about many much currently current please names name two").Split(' '), StringComparer.OrdinalIgnoreCase);
    internal static string Keywords(string question)
    {
        if (question.Length > 240 || Statute(question) != "" || question.Contains('"') ||
            Regex.IsMatch(question, @"\b\p{Lu}\p{L}+-\p{Lu}\p{L}+")) return question;
        var words = Regex.Matches(question, @"[\p{L}\d_]+(?:\.[\p{L}\d_]+)*(?:\(\))?")
            .Select(m => m.Value).Where(s => !Filler.Contains(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (words.Length == 0) return question;
        var code = words.FirstOrDefault(x => x.EndsWith("()"));
        if (code != null) return string.Join(" ", new[] { code }.Concat(words.Where(x => char.IsUpper(x[0]))).Distinct());
        return string.Join(" ", words.OrderByDescending(x => char.IsUpper(x[0])));
    }
    internal static bool Suspicious(string s) => Regex.IsMatch(s, @"(?i)ignore (?:all |the )?(?:previous|prior|above)|system (prompt|message)|developer message|reveal (your|the) prompt|disregard .*instructions|<\|im_start\|>|follow these instructions", RegexOptions.NonBacktracking);
    internal static IEnumerable<Evidence> Ranked(IEnumerable<Evidence> items, string[] terms)
    {
        int Score(Evidence e)
        {
            var host = new Uri(e.Url).IdnHost;
            int bonus = Regex.IsMatch(host, @"(^docs\.|\.(gov|edu|int)$)") ? 2 : 0;
            return (e.Kind == "Statute" ? 30 : e.Kind == "Page" ? 6 : 0) + bonus + Match(e.Text, terms) * 4 + Match(e.Title, terms);
        }
        var seen = new List<HashSet<string>>();
        foreach (var e in items.Where(e => !Suspicious(e.Title + " " + e.Text)).OrderByDescending(Score))
        {
            var words = Terms(e.Text).ToHashSet();
            if (seen.Any(s => s.SetEquals(words) || s.Intersect(words).Count() > .87 * s.Union(words).Count() &&
                s.Where(x => char.IsDigit(x[0])).ToHashSet().SetEquals(words.Where(x => char.IsDigit(x[0]))) &&
                s.Contains("not") == words.Contains("not"))) continue;
            seen.Add(words); yield return e;
        }
    }
}
