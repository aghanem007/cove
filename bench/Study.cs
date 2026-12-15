using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
namespace Cove;

sealed class AuditEvents : EventListener
{
    static readonly object gate = new();
    public static string Phase = "init";
    public static StreamWriter? Writer;
    static void Record(object value) { lock (gate) Writer?.WriteLine(JsonSerializer.Serialize(value)); }
    protected override void OnEventSourceCreated(EventSource e)
    {
        if (e.Name is "System.Net.Http" or "System.Net.Sockets" or "System.Net.NameResolution") EnableEvents(e, EventLevel.Informational);
    }
    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (e.EventName is "RequestStart" or "RequestStop" or "ResolutionStart" or "ConnectStart" or "ConnectStop")
            Record(new { time = DateTime.UtcNow, phase = Phase, evt = e.EventName, fields = e.Payload?.Select(x => x?.ToString()).ToArray() });
    }
    public static void Observe(HttpRequestMessage req)
    {
        string inspect = Uri.UnescapeDataString(req.RequestUri!.AbsoluteUri) + req.Headers;
        bool leak = new[] { "CanaryPast774", "CanaryDraft883", "CanaryCancel992" }.Any(x => inspect.Contains(x, StringComparison.OrdinalIgnoreCase));
        Record(new { time = DateTime.UtcNow, phase = Phase, evt = "intent", uri = req.RequestUri.AbsoluteUri, leak, body = req.Content != null, headers = req.Headers.Select(x => x.Key).ToArray() });
        if (leak || req.Content != null) throw new InvalidDataException("Synthetic privacy sentinel");
    }
}
public partial class Shell
{
    SearchTrace? studyInput, replayNext;
    Attempt? observed, extra;
    record Case(int id, string question);
    async Task Study()
    {
        string dir = Environment.GetCommandLineArgs().Last();
        using var events = new StreamWriter(Path.Combine(dir, "network.jsonl")) { AutoFlush = true };
        AuditEvents.Writer = events;
        using var listener = new AuditEvents();
        using var log = new StreamWriter(Path.Combine(dir, "status.txt")) { AutoFlush = true };
        using var rows = new StreamWriter(Path.Combine(dir, "answers.jsonl")) { AutoFlush = true };
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Wait() { while (running != null) await Task.Delay(15); }
        void Require(bool ok, string name) { if (!ok) throw new Exception(name); log.WriteLine("PASS " + name); }
        try
        {
            var cases = JsonSerializer.Deserialize<Case[]>(File.ReadAllText(Path.Combine(dir, "questions.json")))!;
            async Task Shot(string name)
            {
                await Task.Delay(180);
                var shot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Frame.ActualWidth, (int)Frame.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                shot.Render(Frame);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(shot));
                using var output = File.Create(Path.Combine(dir, name + ".png"));
                enc.Save(output);
            }
            Require(cases.Length > 0 && current.Turns.Count == 0 && !webPreview && models.ContainsKey(Favorites[0]) && models.ContainsKey(Favorites[2]), "isolated ready");
            var frozen = new Dictionary<int, (SearchTrace, SearchTrace?)>();
            foreach (int rank in new[] { 0, 2 })
            {
                if (rank == 2) SwapTheme();
                foreach (var c in cases)
                {
                    string phase = AuditEvents.Phase = $"{rank}-{c.id}";
                    Open(new()); db.Model = Favorites[rank]; Buttons(); Input.Text = c.question;
                    studyInput = rank == 0 ? null : frozen[c.id].Item1; replayNext = rank == 0 ? null : frozen[c.id].Item2;
                    observed = extra = null;
                    Click(Globe); if (RetryOpt.IsChecked == true) throw new Exception("Sticky opt-in");
                    RetryOpt.IsChecked = true;
                    string sent = Outgoing.Text.Trim(), alt = RetryQuery.Text.Trim(), primary = provider;
                    if (c.id == 1) await Shot("preview" + rank);
                    if (!ConfirmWeb.IsEnabled || WebSearch.Covered(c.question)) throw new Exception("Unexpected preview");
                    var at = DateTime.UtcNow;
                    var timer = Stopwatch.StartNew(); Click(ConfirmWeb); await Wait(); timer.Stop();
                    var t = current.Turns.Last();
                    if (observed == null) throw new Exception(t.note);
                    frozen.TryAdd(c.id, (observed.trace, extra?.trace));
                    rows.WriteLine(JsonSerializer.Serialize(new { phase, c.id, question = c.question, model = db.Model, at, sent, primary, alt, wall = timer.Elapsed.TotalMilliseconds, first = observed, retry = extra, t.content, t.note, trace = t.Search }));
                    if (c.id < 6 && Citation.IsMatch(t.content)) await Shot("result" + phase);
                    if (!vault.Load().Chats.First().Turns.Last().Search!.Sources.SequenceEqual(t.Search!.Sources)) throw new Exception("history");
                    log.WriteLine($"{phase} {t.note} {t.Search?.Sources.Count}");
                }
            }
            studyInput = replayNext = null; db.Model = Favorites[0]; Open(new()); Buttons();
            AuditEvents.Phase = "ordinary"; Input.Text = "Reply only OK. Test marker CanaryPast774"; Click(Send); await Wait();
            Require(current.Turns.Last().Search == null && current.Turns.Last().content.Length > 0, "ordinary response");
            AuditEvents.Phase = "canceled"; Input.Text = "CanaryCancel992"; Click(Globe); RetryOpt.IsChecked = true; await Task.Delay(350); Click(DismissWeb); await Task.Delay(250);
            Require(!webPreview && Input.Text == "CanaryCancel992" && current.Turns.Count == 2, "cancel");
            AuditEvents.Phase = "approved"; Input.Text = "What is the tallest tree species? CanaryDraft883"; Click(Globe);
            Require(RetryOpt.IsChecked == false, "retry resets"); Outgoing.Text = "tallest tree species"; Click(ConfirmWeb); await Wait();
            Require(current.Turns.Last().Search?.Sent == "tallest tree species", "edited terms");
            AuditEvents.Phase = "two"; Input.Text = "What is the calendar for CanaryDraft883?"; Click(Globe);
            Outgoing.Text = "vaxorinelq7004 timetable"; RetryOpt.IsChecked = true; RetryQuery.Text = "vaxorinelq7004 schedule";
            Require(provider == WebSearch.Wiki && ConfirmWeb.IsEnabled, "edited fallback preview");
            Click(ConfirmWeb); await Wait();
            Require(extra != null && extra.trace.Sent == "vaxorinelq7004 schedule" && extra.trace.Provider == "Bing", "permitted retry");
            AuditEvents.Phase = "offline"; Open(new()); Input.Text = "IRC 351"; Click(Send); await Wait(); await Task.Delay(300);
            Require(current.Turns.Last().Search?.Provider == WebSearch.Saved, "offline guide");
            log.WriteLine("Done");
        }
        catch (Exception ex) { log.WriteLine(ex); }
        AuditEvents.Writer = null;
        Close();
    }
}
