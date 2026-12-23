using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using S = Wpf.Ui.Controls.SymbolRegular;

namespace Cove;

public partial class Shell
{
    static readonly MarkdownPipeline Parser = new MarkdownPipelineBuilder().DisableHtml().Build();

    static void InlineText(InlineCollection output, ContainerInline? source, int depth = 0)
    {
        if (source == null || depth > 30) return;
        foreach (var part in source)
        {
            switch (part)
            {
                case LiteralInline text: output.Add(new Run(text.Content.ToString())); break;
                case CodeInline code: output.Add(new Run(code.Content) { FontFamily = new FontFamily("Consolas"), Background = Ink("Inline") }); break;
                case LineBreakInline: output.Add(new LineBreak()); break;
                case EmphasisInline em:
                    Span style = em.DelimiterCount > 1 ? new Bold() : new Italic();
                    InlineText(style.Inlines, em, depth + 1); output.Add(style); break;
                case LinkInline link:
                    InlineText(output, link, depth + 1); output.Add(new Run(" (" + link.Url + ")")); break;
                case ContainerInline child: InlineText(output, child, depth + 1); break;
                default: output.Add(new Run(part.ToString())); break;
            }
        }
    }
    static void FormatBlocks(FlowDocument doc, ContainerBlock blocks, string prefix = "", int depth = 0)
    {
        if (depth > 30) return;
        foreach (var block in blocks)
        {
            if (block is ListBlock list)
            {
                int i = 1;
                foreach (var child in list.OfType<ListItemBlock>())
                    FormatBlocks(doc, child, list.IsOrdered ? $"{i++}.  " : "•  ", depth + 1);
                continue;
            }
            if (block is ContainerBlock group) { FormatBlocks(doc, group, "│  ", depth + 1); continue; }
            var p = new Paragraph { Margin = new Thickness(0, 3, 0, 7), LineHeight = 23 };
            if (prefix != "") p.Inlines.Add(new Run(prefix));
            if (block is HeadingBlock) { p.FontSize = 18; p.FontWeight = FontWeights.SemiBold; }
            if (block is CodeBlock code)
            {
                p.FontFamily = new FontFamily("Consolas"); p.FontSize = 14;
                p.Background = Ink("Code"); p.Padding = new Thickness(13);
                p.Inlines.Add(new Run(code.Lines.ToString()));
            }
            else if (block is LeafBlock leaf) InlineText(p.Inlines, leaf.Inline);
            doc.Blocks.Add(p);
        }
    }
    static RichTextBox Readable(Turn turn)
    {
        var doc = new FlowDocument { PagePadding = new Thickness(0), FontSize = 16, FontFamily = new FontFamily("Segoe UI"), Foreground = Ink("Body") };
        if (turn.role == "user") doc.Blocks.Add(new Paragraph(new Run(turn.content)) { Margin = new Thickness(0) });
        else
        {
            try { FormatBlocks(doc, Markdown.Parse(turn.content, Parser)); }
            catch { doc.Blocks.Clear(); doc.Blocks.Add(new Paragraph(new Run(turn.content))); }
        }
        return new RichTextBox(doc)
        {
            Style = null,
            IsReadOnly = true,
            IsDocumentEnabled = false,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            IsUndoEnabled = false,
            AllowDrop = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
    }
    void Render(Turn turn)
    {
        if (turn.role == "user")
        {
            Transcript.Children.Add(new Glass
            {
                Child = new TextBox { Text = turn.content, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                    Foreground = Ink("Body"), FontSize = 16, IsUndoEnabled = false },
                Background = Ink("Bubble"),
                CornerRadius = new CornerRadius(17),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(60, 10, 0, 22),
                HorizontalAlignment = HorizontalAlignment.Right
            });
            return;
        }
        var title = Label(WebSearch.IsReader(turn.Search) ? "IRC §351   ·   Source guide" : Pretty(turn.model), 13, "Link"); title.FontWeight = FontWeights.SemiBold;
        Transcript.Children.Add(Row(new Image { Source = Emblem.Source, Width = 28, Margin = new Thickness(0,0,6,0) }, title));
        if (turn.Search != null) RenderSearch(turn);
        else if (turn.content.Length > 0) Transcript.Children.Add(Readable(turn));
        var copy = ActionButton(S.Copy20, "Copy reply", () => { });
        copy.Click += async (_, _) =>
        {
            try { Clipboard.SetText(turn.content); copy.Content = Row(Icon(S.Checkmark20)); await Task.Delay(1200); copy.Content = Row(Icon(S.Copy20)); }
            catch { Notice.Text = "Clipboard unavailable. Select the reply and press Ctrl+C."; }
        };
        copy.Visibility = ShowIf(turn.content.Length > 0);
        var row = Row(copy, Label(turn.note, 12, "Muted"));
        bool refine = turn.Search != null && !WebSearch.IsReader(turn.Search);
        if (refine || turn.Search?.Provider == WebSearch.Saved || turn.note == "Source needed")
        {
            var sourceQuery = turn.Search?.Query ?? current.Turns.TakeWhile(x => !ReferenceEquals(x, turn)).LastOrDefault()?.content;
            row.Children.Add(ActionButton(S.Globe20, "Review a fresh source lookup", () =>
            {
                if (running != null || sourceQuery == null) return;
                if (Input.Text.Length != 0) { Notice.Text = "Keep your draft safe. Clear the composer before refreshing."; return; }
                Input.Text = sourceQuery; PreviewWeb(true);
                if (refine)
                {
                    manualProvider = customTerms = true;
                    provider = WebSearch.Providers.Contains(turn.Search!.Provider) ? turn.Search.Provider : WebSearch.Bing;
                    Outgoing.Text = turn.Search.Sent ?? sourceQuery;
                    WebButtons(); Outgoing.Focus(); Outgoing.SelectAll();
                }
            }, refine ? "Edit search" : turn.Search == null ? "Search web" : "Refresh sources"));
        }
        if (turn.Search == null && turn.note is "Interrupted" or "Stopped" && current.Turns.Last() == turn)
        {
            row.Children.Add(ActionButton(S.ArrowClockwise20, "Retry last prompt", () =>
            {
                if (running != null || checking || !models.ContainsKey(db.Model) || current.Turns.Last() != turn) return;
                Input.Text = current.Turns[^2].content;
                current.Turns.RemoveRange(current.Turns.Count - 2, 2);
                Transcript.Children.Clear();
                foreach (var t in current.Turns) Render(t);
                Submit();
            }, "Retry"));
        }
        row.Margin = new Thickness(0, 0, 0, 18);
        Transcript.Children.Add(row);
    }

    async void Submit(bool search = false)
    {
        if (running != null) { running.Cancel(); return; }
        if (webPreview && !search) { ConfirmWeb.Focus(); return; }
        if (search && (!webPreview || !ConfirmWeb.IsEnabled)) return;
        var prompt = Input.Text.Trim();
        if (prompt == "" || checking || !models.ContainsKey(db.Model)) return;
        string sent = Outgoing.Text.Trim();
        Lookup? backup = search && RetryOpt.IsChecked == true && !WebSearch.Covered(prompt) ? new(WebSearch.Alternate(provider), RetryQuery.Text.Trim()) : null;
        SearchTrace? trace = search ? new(prompt, provider, DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'"), [], sent) : null;
        if (search) PreviewWeb(false);
        string model = db.Model;
        int timeoutMinutes = model == "qwen3.5:27b-q4_K_M" ? 20 : 5;
        running = new CancellationTokenSource(TimeSpan.FromMinutes(timeoutMinutes));
        var ct = running.Token;
        current.Turns.Add(new("user", prompt, model));
        db.Chats.Remove(current); db.Chats.Insert(0, current);
        Input.Clear(); Notice.Text = ""; RefreshView(); Save();
        Render(current.Turns.Last());
        bool reader = WebSearch.Covered(prompt);
        var live = Label(reader ? "Reading sources…" : search ? "Searching " + trace!.Provider + "…" : "Starting " + Pretty(model) + "…", 16);
        live.TextWrapping = TextWrapping.Wrap; live.TextTrimming = TextTrimming.None;
        live.Margin = new Thickness(0, 5, 0, 24);
        Transcript.Children.Add(live);
        Scroll.ScrollToEnd(); FocusInput();
        var elapsed = Stopwatch.StartNew();
        var answer = new StringBuilder();
        bool retrieving = search;
        var waitIndicator = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        waitIndicator.Tick += (_, _) =>
        {
            if (retrieving) return;
            if (answer.Length > 0) { waitIndicator.Stop(); return; }
            if (elapsed.Elapsed.TotalSeconds >= 3)
                live.Text = $"Waiting for {Pretty(model)}   ·   {elapsed.Elapsed.TotalSeconds:0} s   ·   Esc to stop";
        };
        waitIndicator.Start();
        string note = "Interrupted";
        try
        {
            if (reader)
            {
                trace = WebSearch.Snapshot(prompt);
                note = "Offline";
                if (search)
                {
                    try
                    {
                        trace = await Task.Run(() => fetchGuide(prompt, ct), ct);
                        note = "Sources refreshed";
                    }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                        note = "Refresh failed · saved excerpts";
                        Notice.Text = "Could not refresh all sources. Showing the dated offline copy.";
                    }
                }
                ct.ThrowIfCancellationRequested();
                answer.Append(WebSearch.Outline(trace));
                return;
            }
            if (!search && WebSearch.Statute(prompt) != "")
            {
                answer.Append("I don’t have a saved source for this section. Use Search web to review the query and look up the statute.");
                note = "Source needed";
                return;
            }
            var messages = current.Turns.Where(t => t.content != "" && t.Search == null).TakeLast(13).Select(t => new { t.role, t.content }).ToList();
            if (trace != null)
            {
                string stage = "Reading evidence";
                void ShowStage(string value) { live.Text = stage = value; }
                waitIndicator.Tick += (_, _) => live.Text = stage + "   " + elapsed.Elapsed.TotalSeconds.ToString("0") + " s";
                SearchTrace? replay = null;
#if HARNESS
                replay = studyInput;
#endif
                var first = await LookupOnce(prompt, new(trace.Provider, sent), model, ShowStage, ct, replay);
                var chosen = first;
                bool retry = first.weak;
                SearchTrace? second = null;
#if HARNESS
                observed = first;
                // Replay the live model's decision so both models get identical passages.
                if (studyInput != null) retry = replayNext != null;
                second = replayNext;
#endif
                if (backup != null && retry)
                {
                    ct.ThrowIfCancellationRequested();
                    var next = await LookupOnce(prompt, backup, model, s => ShowStage("Retry · " + s), ct, second);
#if HARNESS
                    extra = next;
#endif
                    chosen = Choose(first, next);
                }
                trace = chosen.trace;
                answer.Append(chosen.answer);
                note = chosen.note == "" ? $"{elapsed.Elapsed.TotalSeconds:0.0} s" : chosen.note;
                return;
            }
            var body = new Dictionary<string, object>
            {
                ["model"] = model,
                ["messages"] = messages,
                ["stream"] = true,
                ["options"] = new { num_ctx = 4096, num_predict = 1536 }
            };
            if (models[model]) body["think"] = false;
            using var req = new HttpRequestMessage(HttpMethod.Post, "chat") { Content = JsonContent.Create(body) };
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            res.EnsureSuccessStatusCode();
            using var streamReader = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
            long last = -100;
            while (await streamReader.ReadLineAsync(ct) is string line)
            {
                ct.ThrowIfCancellationRequested();
                using var json = JsonDocument.Parse(line);
                var chunk = json.RootElement;
                answer.Append(chunk.GetProperty("message").GetProperty("content").GetString());
                if (!search && elapsed.ElapsedMilliseconds - last >= 40)
                {
                    bool follow = Scroll.ScrollableHeight - Scroll.VerticalOffset < 44;
                    live.Text = answer.Length == 0 ? "Thinking…" : answer.ToString();
                    if (follow) Scroll.ScrollToEnd();
                    last = elapsed.ElapsedMilliseconds;
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                }
                if (chunk.GetProperty("done").GetBoolean())
                {
                    if (answer.Length == 0) throw new InvalidDataException();
                    note = $"{elapsed.Elapsed.TotalSeconds:0.0} s";
                    if (chunk.TryGetProperty("eval_duration", out var ns) && ns.GetDouble() > 0 && chunk.TryGetProperty("eval_count", out var n))
                        note += $"   ·   {n.GetDouble() * 1e9 / ns.GetDouble():0.#} tok/s";
                    if (chunk.TryGetProperty("done_reason", out var why) && why.GetString() == "length") note += "   ·   Limit reached";
                    break;
                }
            }
        }
        catch (Exception) when (retrieving && !ct.IsCancellationRequested)
        {
            note = "Search unavailable";
            answer.Append("Could not retrieve evidence. Check your connection or choose the other search provider.");
        }
        catch (OperationCanceledException) { note = elapsed.Elapsed.TotalMinutes >= timeoutMinutes ? "Interrupted" : "Stopped"; }
        catch (Exception) { Notice.Text = "Reply interrupted. Check Ollama or choose another local model."; }
        finally
        {
            waitIndicator.Stop();
            bool follow = Scroll.ScrollableHeight - Scroll.VerticalOffset < 44;
            Transcript.Children.Remove(live);
            var final = trace == null ? answer.ToString() : Sanitize(answer.ToString(), trace.Sources.Count);
            current.Turns.Add(new("assistant", final, model, note, trace));
            running.Dispose(); running = null;
            Render(current.Turns.Last()); Save(); Buttons();
            if (reader)
            {
                Transcript.UpdateLayout();
                var first = Transcript.Children[Transcript.Children.Count - 4];
                Scroll.ScrollToVerticalOffset(first.TranslatePoint(new Point(), Transcript).Y);
            }
            else if (follow) Scroll.ScrollToEnd();
        }
    }
}
