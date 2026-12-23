using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Text.RegularExpressions;
using System.Diagnostics;

namespace Cove;

public partial class Shell
{
    bool webPreview;
    Func<string, CancellationToken, Task<SearchTrace>> fetchGuide = WebSearch.ReadReferences;
    string provider = WebSearch.Bing;
    bool editingTerms, customTerms, manualProvider, customRetry;

    void SetupWeb()
    {
        Outgoing.TextChanged += (_, _) => { if (!editingTerms) { customTerms = true; customRetry = false; WebButtons(); } };
        RetryQuery.TextChanged += (_, _) => { if (!editingTerms) { customRetry = true; WebButtons(); } };
        RetryOpt.Checked += (_, _) => WebButtons();
        RetryOpt.Unchecked += (_, _) => WebButtons();
        Globe.Click += (_, _) => PreviewWeb(!webPreview);
        DismissWeb.Click += (_, _) => PreviewWeb(false);
        Provider.Click += (_, _) =>
        {
            manualProvider = true; customRetry = false;
            var choices = WebSearch.Providers;
            provider = choices[(Array.IndexOf(choices, provider) + 1) % choices.Length];
            WebButtons();
        };
        ConfirmWeb.Click += (_, _) => Submit(true);
    }
    void PreviewWeb(bool show)
    {
        webPreview = show;
        customTerms = manualProvider = customRetry = false;
        RetryOpt.IsChecked = false;
        provider = WebSearch.Bing;
        WebPanel.Visibility = ShowIf(show);
        if (show) PreviewScroll.ScrollToTop();
        Send.Visibility = ShowIf(!show);
        Globe.Background = show ? Ink("Select") : Brushes.Transparent;
        Hint.Text = show ? "Enter a public search query…" : "Message Cove…";
        Hero.Visibility = Ideas.Visibility = ShowIf(current.Turns.Count == 0 && !show);
        Layout();
        WebButtons();
        FocusInput();
    }
    void WebButtons()
    {
        Globe.IsEnabled = running == null;
        string query = Input.Text.Trim();
        bool direct = WebSearch.Covered(query);
        WebLabel.Text = direct ? "Refresh sources" : "Search web";
        WebLabel.Visibility = ShowIf(!webPreview && ActualWidth >= 620 && current.Turns.Count == 0);
        SourceHint.Visibility = ShowIf(!webPreview && WebSearch.Statute(query) != "");
        SourceHint.Text = direct ? "Enter reads saved IRS and Code excerpts offline. Refresh sources checks for updates." : "Enter stays offline. Use Search web to check the law.";
        if (!webPreview) return;
        if (!manualProvider && !customTerms) provider = WebSearch.First(query);
        if (!customTerms)
        {
            editingTerms = true;
            Outgoing.Text = WebSearch.Suggest(query, provider);
            editingTerms = false;
        }
        Outgoing.Visibility = ShowIf(!direct);
        bool hasQuestion = query.Length is > 0 and <= 240;
        query = Outgoing.Text.Trim();
        Provider.Visibility = ShowIf(!direct);
        ConfirmWeb.Content = direct ? "Fetch sources" : "Research";
        static bool Valid(string s) => s.Length is > 0 and <= 240 && !s.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);
        bool valid = Valid(query) && (provider != WebSearch.Python || Regex.IsMatch(query, @"^[a-zA-Z_]\w*(?:\.[a-zA-Z_]\w*)*$"));
        if (direct) RetryOpt.IsChecked = false;
        RetryOpt.Visibility = ShowIf(!direct);
        bool retry = !direct && RetryOpt.IsChecked == true;
        RetryPanel.Visibility = ShowIf(retry);
        var alt = WebSearch.Alternate(provider);
        RetryOpt.Content = "Allow one " + alt + " retry if evidence is weak";
        if (retry && !customRetry)
        {
            editingTerms = true; RetryQuery.Text = WebSearch.Suggest(customTerms ? query : Input.Text.Trim(), alt); editingTerms = false;
        }
        RetryLabel.Text = "Send to " + alt + " only if needed" + (alt == WebSearch.Bing && WebSearch.Statute(RetryQuery.Text) != "" ? " · also checks Cornell LII" : "");
        Provider.Content = provider + "  ⇄";
        Disclosure.Text = (!valid || !hasQuestion ? "Use up to 240 characters each for the question and search terms. " : "") +
            (provider == WebSearch.Python ? "Python docs receives the index letter and matching page path. Enter a qualified symbol without ()." : $"These terms go to {provider}. No chat history. Remove private details.") + " Sites see your IP." +
            (provider == WebSearch.Bing && WebSearch.Statute(query) != "" ? " Cove also checks the cited law at Cornell LII." : "");
        if (direct) Disclosure.Text = "Fetch §351 and §368 from Cornell LII and Publications 542 and 544 from IRS.gov. Both sites see your IP and requested pages. Your question and chat stay on this PC.";
        ConfirmWeb.IsEnabled = (direct || valid && hasQuestion && (!retry || Valid(RetryQuery.Text.Trim()))) && !checking && running == null && models.ContainsKey(db.Model);
    }
    static readonly Regex Citation = new(@"\[([1-9][0-9]{0,4})\]");
    static string Sanitize(string text, int count)
    {
        var plain = Regex.Replace(text, @"(?i)(?:https?://|www\.)\S+|<[^>\n]*>", "(removed)");
        plain = Regex.Replace(plain, @"(?<=[.!?])\s+(?=\[\d+\])", " ");
        return Regex.Replace(plain, @"\[[^\]\n]*\]", m => Citation.IsMatch(m.Value) &&
            int.Parse(Citation.Match(m.Value).Groups[1].Value) <= count ? m.Value : "(unverified)").Trim();
    }

    static TextBlock Wrapped(string text, int size, string ink)
    {
        var t = Label(text, size, ink);
        t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None;
        t.Margin = new Thickness(0, 4, 0, 4);
        return t;
    }
    void RenderSearch(Turn turn)
    {
        var trace = turn.Search!;
        var panel = new StackPanel();
        var detail = new StackPanel();
        var card = new Border
        {
            Background = Ink("Code"),
            Padding = new Thickness(13, 9, 13, 9),
            Margin = new Thickness(0, 5, 0, 2),
            CornerRadius = new CornerRadius(12),
            Child = detail,
            Visibility = Visibility.Collapsed
        };
        int selected = -1;
        void Reveal(int index)
        {
            if (selected == index) { card.Visibility = Visibility.Collapsed; selected = -1; return; }
            selected = index;
            var source = trace.Sources[index];
            detail.Children.Clear();
            var heading = Wrapped($"[{index + 1}]  {source.Title}", 14, "Link");
            heading.FontWeight = FontWeights.SemiBold;
            detail.Children.Add(heading);
            detail.Children.Add(Wrapped(source.Kind + "   ·   " + source.Date, 12, "Muted"));
            detail.Children.Add(Wrapped(source.Text, 14, "Body"));
            var copyUrl = new Button
            {
                Content = Label(source.Url, 12, "Link"),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ToolTip = "Copy source address\n" + source.Url,
                Padding = new Thickness(3, 4, 3, 4)
            };
            copyUrl.Click += (_, _) => { try { Clipboard.SetText(source.Url); copyUrl.Content = "Address copied"; } catch { Notice.Text = "Clipboard unavailable."; } };
            detail.Children.Add(copyUrl);
            card.Visibility = Visibility.Visible;
            card.UpdateLayout(); card.BringIntoView();
        }
        bool reader = WebSearch.IsReader(trace);
        if (!string.IsNullOrEmpty(trace.Review)) panel.Children.Add(Wrapped(trace.Review, 13, "Error"));
        if (!reader && trace.Sent != null) panel.Children.Add(Wrapped(trace.Provider + "   ·   " + trace.Sent, 12, "Muted"));
        if (trace.Earlier != null) panel.Children.Add(Wrapped(trace.Earlier, 12, "Muted"));
        if (reader) panel.Children.Add(Wrapped($"{trace.Provider}   ·   Retrieved {trace.Retrieved}   ·   Selected excerpts, check effective dates", 12, "Muted"));
        var lines = Regex.Split(turn.content, reader || trace.Review != null ? @"\n+" : @"\n+|(?<=[.!?])\s+(?=[A-Z])|(?<=\])\s+(?=[A-Z])");
        foreach (var line in lines.Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var t = Wrapped("", 16, "Body"); t.LineHeight = 24;
            int last = 0;
            foreach (Match match in Citation.Matches(line))
            {
                int id = int.Parse(match.Groups[1].Value) - 1;
                if (id >= trace.Sources.Count) continue;
                t.Inlines.Add(new Run(line[last..match.Index]));
                var link = new Hyperlink(new Run(match.Value)) { Foreground = Ink("Link"), ToolTip = trace.Sources[id].Title };
                link.Click += (_, _) => Reveal(id);
                t.Inlines.Add(link); last = match.Index + match.Length;
            }
            t.Inlines.Add(new Run(line[last..]));
            if (reader && last == 0) { t.FontWeight = FontWeights.SemiBold; t.Margin = new Thickness(0, 12, 0, 0); }
            else if (last == 0 && trace.Sources.Count > 0 && trace.Review == null) t.Inlines.Add(new Run("  Uncited") { Foreground = Ink("Error"), FontSize = 12 });
            if (last != 0)
            {
                string cited = string.Join(" ", Citation.Matches(line).Select(m => int.Parse(m.Groups[1].Value) - 1)
                    .Where(i => i < trace.Sources.Count).Select(i => trace.Sources[i].Title + " " + trace.Sources[i].Text));
                if (Regex.Matches(Citation.Replace(line, ""), @"\b\d+\b").Any(m => !Regex.IsMatch(cited, @"\b" + m.Value + @"\b")) ||
                   !Regex.Matches(line, @"\p{L}{5,}").Any(m => cited.Contains(m.Value, StringComparison.OrdinalIgnoreCase)))
                    t.Inlines.Add(new Run("  Check support") { Foreground = Ink("Error"), FontSize = 12 });
            }
            panel.Children.Add(t);
        }
        if (trace.Sources.Count > 0)
        {
            if (!reader) panel.Children.Add(Wrapped($"{trace.Provider}   ·   Retrieved {trace.Retrieved}   ·   Check claims and dates against excerpts", 12, "Muted"));
            var links = new WrapPanel();
            for (int i = 0; i < trace.Sources.Count; i++)
            {
                int id = i;
                var source = trace.Sources[i];
                var t = Label($"[{i + 1}]  " + (reader ? source.Title : source.Kind == "Statute" ? source.Title.Split('·')[0] : new Uri(source.Url).IdnHost) + (source.Kind == "Search snippet" ? " · snippet" : ""), 12, "Link");
                t.MaxWidth = 230;
                var b = new Button { Content = t, ToolTip = source.Title, Margin = new Thickness(0, 2, 6, 2), Padding = new Thickness(9, 5, 9, 5), Background = Ink("Select") };
                b.Click += (_, _) => Reveal(id);
                links.Children.Add(b);
            }
            panel.Children.Add(links);
            panel.Children.Add(card);
        }
        Transcript.Children.Add(panel);
    }
}
