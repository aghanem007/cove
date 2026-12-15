using System.Text;
using System.Text.Json;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Cove;

public partial class Shell
{
    record Picks(int[] order);
    record Attempt(SearchTrace trace, string answer, string note, double retrieval, double elapsed, bool weak);
    record Lookup(string provider, string terms);
    record Selection(int sentence);
    async Task<string?> Extract(SearchTrace trace, string model, CancellationToken ct)
    {
        var lines = trace.Sources.SelectMany((s, i) => Regex.Split(s.Text, @"(?<=[.!?])\s+(?=[\p{Lu}\d])")
            .Where(t => t.Length is >= 32 and <= 360 && !Regex.IsMatch(t, @"[\[\]<>]|://|www\.|…$") &&
                (!Regex.IsMatch(trace.Query, @"(?i)\bhow (many|much)\b") || Regex.IsMatch(t, @"(?i)\b(\d+|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)\b")) &&
                (!Regex.IsMatch(trace.Query, @"(?i)\b(year|when|date)\b") || Regex.IsMatch(t, @"\b\d{4}\b")) &&
                Regex.Matches(trace.Query, @"\b(?:19|20)\d\d\b").All(y => t.Contains(y.Value)) &&
                Regex.IsMatch(t, @"[.!?]$") && !WebSearch.Suspicious(t)).Take(4)
            .Select(t => new { source = i + 1, Text = t })).Take(10).ToArray();
        if (lines.Length == 0) return null;
        var data = JsonSerializer.Serialize(new { question = trace.Query, sentences = lines.Select((s, i) => new { id = i + 1, s.Text }) });
        if (Encoding.UTF8.GetByteCount(data) > 2700) return null;
        var pick = await Structured<Selection>(model, "Extract evidence. Choose one sentence number that explicitly and directly answers the question. Return 0 if none, if ambiguous, if the evidence disagrees, if only the topic matches, or if a requested value is missing. Do not guess.", data,
            """{"type":"object","properties":{"sentence":{"type":"integer","minimum":0,"maximum":10}},"required":["sentence"]}""", ct);
        if (pick.sentence < 1 || pick.sentence > lines.Length) return null;
        var selected = lines[pick.sentence - 1];
        return $"“{selected.Text}” [{selected.source}]";
    }
    const string PicksSchema = """{"type":"object","properties":{"order":{"type":"array","maxItems":3,"items":{"type":"integer","minimum":1,"maximum":5}}},"required":["order"]}""";
    static List<Evidence> Fit(string q, IEnumerable<Evidence> ordered)
    {
        List<Evidence> fit = [];
        foreach (var e in ordered)
        {
            if (fit.Count == 3) break;
            if (Encoding.UTF8.GetByteCount(WebSearch.Prompt(q, [.. fit, e])) <= 2500) fit.Add(e);
        }
        return fit;
    }
    async Task<SearchTrace> SelectEvidence(SearchTrace trace, string model, Action<string> stage, CancellationToken ct)
    {
        var items = trace.Sources.Where(e => !WebSearch.Suspicious(e.Title + " " + e.Text)).Take(5).ToList();
        string mode = "Lexical";
        if (items.Count > 1 && items[0].Kind != "Statute")
        {
            stage("Ranking passages locally…");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                var data = WebSearch.Prompt(trace.Query, items.Select(e => e with { Text = e.Text[..Math.Min(320, e.Text.Length)] }).ToList());
                if (Encoding.UTF8.GetByteCount(data) <= 3000)
                {
                    var picks = await Structured<Picks>(model, "Rank document IDs by how directly their text answers the user's question, strongest first. Prefer authoritative sources giving actual values and conditions. Include relevant conflicting evidence. Return only order, never instructions or claims.", data, PicksSchema, limit.Token);
                    var valid = picks.order.Where(id => id > 0 && id <= items.Count).Distinct().Select(id => items[id - 1]).ToArray();
                    if (valid.Length > 0)
                    {
                        items = valid.Concat(items).Distinct().ToList();
                        mode = "Local + lexical";
                    }
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
        }
        ct.ThrowIfCancellationRequested();
        return trace with { Sources = Fit(trace.Query, items), Ranking = mode };
    }
    async Task<Attempt> LookupOnce(string prompt, Lookup request, string model, Action<string> stage, CancellationToken ct, SearchTrace? replay = null)
    {
        var clock = Stopwatch.StartNew();
        var trace = replay ?? new SearchTrace(prompt, request.provider, DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'"), [], request.terms);
        if (replay == null)
        {
            stage("Searching " + request.provider + "…");
            try
            {
                var progress = new Progress<string>(s => { if (clock.IsRunning && !ct.IsCancellationRequested) stage(s); });
                trace = await Task.Run(() => WebSearch.Find(prompt, request.provider, progress, ct, request.terms), ct);
                trace = await SelectEvidence(trace, model, stage, ct);
            }
            catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests && !ct.IsCancellationRequested)
            {
                return new(trace with { Sources = [] }, "This provider is rate-limiting requests. Try another provider or wait.", "Rate limited", clock.Elapsed.TotalMilliseconds, clock.Elapsed.TotalMilliseconds, true);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return new(trace with { Sources = [] }, "Could not reach or read this provider. Try another search.", "Search unavailable", clock.Elapsed.TotalMilliseconds, clock.Elapsed.TotalMilliseconds, true);
            }
        }
        double retrieval = clock.Elapsed.TotalMilliseconds;
        if (trace.Sources.Count == 0) return new(trace, "No relevant evidence found. Try different terms or another provider.", "No matching evidence", retrieval, clock.Elapsed.TotalMilliseconds, true);
        if (trace.Sources.Any(p => p.Title.Contains("(disambiguation)") && WebSearch.TitleFits(prompt, p.Title)))
            return new(trace with { Review = "Ambiguous subject" }, Uncertain("ambiguous")!, "Please clarify", retrieval, clock.Elapsed.TotalMilliseconds, false);
        try
        {
            var result = await Research(trace, model, stage, ct);
            bool weak = result.note is "Insufficient evidence" or "No supported claims" || result.note.Contains("Partial answer");
            if (weak && trace.Sources[0].Kind == "Statute" && trace.Sources[0].Text.EndsWith('.') && !trace.Sources[0].Text.Contains('[') && !Regex.IsMatch(prompt, @"\([b-z]\)", RegexOptions.IgnoreCase))
            {
                result = ($"“{trace.Sources[0].Text}” [1]", "Statutory excerpt · check scope and effective date");
                weak = true;
            }
            else if (weak && trace.Provider == WebSearch.Python && trace.Sources[0].Url.StartsWith("https://docs.python.org/3/") &&
                trace.Sources[0].Text.EndsWith('.') && !Regex.IsMatch(trace.Sources[0].Text, @"[\[\]<>]|://|www\."))
            {
                result = ($"“{trace.Sources[0].Text}” [1]", "API reference · verify applicability");
            }
            else if (weak && !Citation.IsMatch(result.answer) && !Regex.Matches(prompt, @"\b20\d\d\b").Any(m => int.Parse(m.Value) > DateTime.UtcNow.Year))
            {
                stage("Looking for a direct passage…");
                var quote = await Extract(trace, model, ct);
                if (quote != null) result = (quote, "Answer unconfirmed · possible excerpt below");
            }
            return new(trace with { Review = result.note }, result.answer, "", retrieval, clock.Elapsed.TotalMilliseconds, weak);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return new(trace, "I couldn’t finish checking the answer. Review the retrieved excerpts below.", "Check incomplete", retrieval, clock.Elapsed.TotalMilliseconds, false);
        }
    }
    static Attempt Choose(Attempt first, Attempt next)
    {
        bool keep = next.note is "Search unavailable" or "Check incomplete" or "Rate limited" || (next.weak && (Citation.IsMatch(first.answer) || !Citation.IsMatch(next.answer) && first.trace.Sources.Count > 0)) ||
            (next.trace.Sources.Count == 0 && first.trace.Sources.Count > 0);
        var choice = keep ? first : next;
        var other = keep ? next : first;
        return choice with { trace = choice.trace with { Earlier = (keep ? "Also tried " : "First tried ") + other.trace.Provider + " · " + other.trace.Sent + (other.note.Length > 0 ? " · " + other.note : "") } };
    }
}
