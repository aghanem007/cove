using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.IO;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using S = Wpf.Ui.Controls.SymbolRegular;

namespace Cove;

public partial class Shell : Window
{
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cove");
    readonly HttpClient http = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("http://127.0.0.1:11434/api/"),
        Timeout = TimeSpan.FromMinutes(20)
    };
    readonly Vault vault;
    readonly Dictionary<string, bool> models = [];
    Library db;
    ThreadData current = new();
    CancellationTokenSource? running;
    bool checking, compact, drawer;
    readonly Button quick;
    readonly Popup menu = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Top };

    static Visibility ShowIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
    new static SymbolIcon Icon(S symbol, double size = 18) => new() { Symbol = symbol, FontSize = size, Foreground = symbol is S.Stop20 or S.ArrowUp20 ? Brushes.White : Ink("Control") };
    static TextBlock Label(string text, int size = 14, string color = "Label") =>
        new() { Text = text, FontSize = size, Foreground = Ink(color), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    static StackPanel Row(params UIElement[] items)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var item in items) panel.Children.Add(item);
        return panel;
    }
    static Button ActionButton(S icon, string tip, Action action, string title = "")
    {
        var b = new Button { Content = Row(Icon(icon)), ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        if (title != "")
        {
            var text = Label(title, 13);
            text.Margin = new Thickness(7, 0, 0, 0);
            b.Content = Row(Icon(icon, 17), text);
        }
        b.Click += (_, _) => action();
        return b;
    }
    public Shell(bool test)
    {
        InitializeComponent();
        vault = new(Path.Combine(Root, test ? $"checks-{Guid.NewGuid():N}.dat" : "Cove.dat"));
        db = vault.Load();
        ApplyTheme();
        SidebarButton.Click += (_, _) => Toggle();
        Ghost.Click += (_, _) => SwapTheme();
        quick = ActionButton(S.Compose20, "New chat   Ctrl+N", () => Open(new()));
        Tools.Children.Add(quick);
        if (!test) SetupTerra();
        BuildCaption();
        void Idea(S s, string title, string prompt)
        {
            var b = ActionButton(s, prompt, () => { Input.Text = prompt; FocusInput(); }, title);
            b.Margin = new Thickness(4, 2, 4, 2); b.Padding = new Thickness(12, 7, 12, 7);
            b.Background = Ink("Chip"); b.BorderBrush = Ink("ChipEdge"); Ideas.Children.Add(b);
        }
        Idea(S.Edit20, "Write", "Help me draft a concise message about ");
        Idea(S.Code20, "Code", "Review this code and explain how to improve it:\n");
        Idea(S.Lightbulb20, "Explore", "Explain this with a practical example: ");
        NewChat.Click += (_, _) => Open(new());
        Picker.Click += (_, _) => Pick();
        menu.PlacementTarget = Picker;
        Input.TextChanged += (_, _) => Buttons();
        SetupWeb();
        Send.Click += (_, _) => Submit();
        PreviewKeyDown += Keys;
        SizeChanged += (_, _) => { if (compact != (ActualWidth < 810)) drawer = false; Layout(); };
        Closing += (_, _) => running?.Cancel();
        Open(new());
        bool started = false;
        ContentRendered += async (_, _) =>
        {
            if (started) return;
            started = true;
            FocusInput();
            await Discover();
#if HARNESS
            if (Environment.GetCommandLineArgs().Contains("--study")) await Study();
            else await WebTest();
#endif
        };
    }
    void FocusInput() { Input.Focus(); Input.CaretIndex = Input.Text.Length; }
    void Save()
    {
        try { vault.Save(db); }
        catch { Notice.Text = "Could not save history. Check disk space and permissions."; }
    }
    void Toggle()
    {
        if (compact) drawer = !drawer;
        else { db.Collapsed = !db.Collapsed; Save(); }
        Layout();
    }
    void Layout()
    {
        compact = ActualWidth < 810;
        Side.Visibility = ShowIf(compact ? drawer : !db.Collapsed);
        Page.Visibility = ShowIf(!compact || !drawer);
        Side.Width = compact ? ActualWidth : 234;
        Tools.Margin = new Thickness(Side.Visibility == Visibility.Visible ? 0 : 44, 0, 0, 0);
        quick.Visibility = ShowIf(Side.Visibility != Visibility.Visible);
        Headline.FontSize = ActualWidth < 490 ? 25 : 32;
        Input.MaxHeight = ActualHeight < 600 ? 60 : 114;
        PreviewScroll.MaxHeight = Math.Clamp(ActualHeight - 302, 175, 355);
        WebLabel.Visibility = ShowIf(!webPreview && ActualWidth >= 590);
        Page.CornerRadius = new CornerRadius(Side.IsVisible ? 18 : 0, 0, 0, Side.IsVisible ? 18 : 0);
    }
    void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.D && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) { if (!e.IsRepeat) SwapTheme(); }
        else if (e.Key == Key.Escape)
        {
            if (menu.IsOpen) menu.IsOpen = false;
            else if (webPreview) PreviewWeb(false);
            else if (drawer) Toggle();
            else running?.Cancel();
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.B) Toggle();
            else if (e.Key == Key.N) Open(new());
            else if (e.Key == Key.K && running == null) PreviewWeb(!webPreview);
            else if (e.Key == Key.L) Pick();
            else return;
        }
        else if (Input.IsKeyboardFocused && e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (running == null) Submit();
        }
        else return;
        e.Handled = true;
    }
    void Open(ThreadData thread)
    {
        if (running != null) return;
        PreviewWeb(false); current = thread; drawer = false; Layout();
        Input.Clear(); Notice.Text = ""; Transcript.Children.Clear();
        foreach (var turn in thread.Turns) Render(turn);
        RefreshView(); FocusInput(); Scroll.ScrollToEnd();
    }
    void RefreshView()
    {
        bool empty = current.Turns.Count == 0;
        Home.Visibility = Hero.Visibility = Ideas.Visibility = ShowIf(empty);
        Scroll.Visibility = ShowIf(!empty);
        Grid.SetRow(Compose, empty ? 1 : 2);
        Recents.Children.Clear();
        if (db.Chats.Count == 0)
        {
            var hint = Label("No conversations yet", 13, "Faint");
            hint.Margin = new Thickness(14, 3, 0, 0); Recents.Children.Add(hint);
        }
        foreach (var chat in db.Chats)
        {
            string title = chat.Turns[0].content.Split('\n')[0];
            var line = new DockPanel();
            var del = ActionButton(S.Delete20, "Delete conversation", () =>
            {
                if (running == null && MessageBox.Show(this, "Delete this conversation from this PC?", "Cove", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                {
                    db.Chats.Remove(chat); Save(); if (chat == current) Open(new()); else RefreshView();
                }
            });
            del.Opacity = .7; DockPanel.SetDock(del, Dock.Right); line.Children.Add(del);
            var b = new Button
            {
                Content = Label(title, 13),
                ToolTip = title,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = Ink(chat == current ? "Chip" : "Transparent")
            };
            b.Click += (_, _) => Open(chat); line.Children.Add(b); Recents.Children.Add(line);
        }
        Buttons();
    }
    static readonly string[] Favorites = ["qwen3.5:4b-q4_K_M", "qwen3.5:4b-q8_0", "qwen3.5:9b-q4_K_M", "qwen3.5:27b-q4_K_M"];
    static int Rank(string? id) => Array.IndexOf(Favorites, id) is int n && n >= 0 ? n : Favorites.Length;
    static string Pretty(string name) => name.Replace("qwen3.5:27b-", "Qwen 3.5  27B   ·   ")
        .Replace("qwen3.5:9b-", "Qwen 3.5  9B   ·   ").Replace("qwen3.5:4b-", "Qwen 3.5  4B   ·   ")
        .Replace("q4_K_M", "Q4_K_M").Replace("q8_0", "Q8_0");
    void Buttons()
    {
        bool busy = running != null;
        Hint.Visibility = ShowIf(Input.Text.Length == 0);
        if (busy) Send.Template = (ControlTemplate)Send.Resources["StopReply"];
        else Send.ClearValue(Control.TemplateProperty);
        Send.Content = busy ? null : Row(Icon(S.ArrowUp20, 21));
        System.Windows.Automation.AutomationProperties.SetName(Send, busy ? "Stop reply" : "Send message");
        Send.ToolTip = busy ? "Stop   Esc" : "Send   Enter";
        Send.IsEnabled = busy || (!checking && models.ContainsKey(db.Model) && !string.IsNullOrWhiteSpace(Input.Text));
        Picker.IsEnabled = !busy && !checking;
        WebButtons();
        NewChat.IsEnabled = quick.IsEnabled = Recents.IsEnabled = !busy;
        var label = Label(checking ? "Connecting…" : models.Count == 0 ? "Offline   ·   Retry" : Pretty(db.Model), 13);
        label.MaxWidth = ActualWidth < 460 ? 148 : 215; label.Margin = new Thickness(8, 0, 7, 0);
        var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Ink(checking ? "#D29842" : models.Count == 0 ? "#CE6745" : "Status") };
        Picker.Content = Row(dot, label, Icon(models.Count == 0 ? S.ArrowClockwise20 : S.ChevronDown20, 14));
    }
    async Task Discover()
    {
        checking = true; Buttons();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(16));
            var ct = limit.Token;
            var tags = await http.GetFromJsonAsync<JsonElement>("tags", ct);
            models.Clear();
            foreach (var item in tags.GetProperty("models").EnumerateArray()
                .OrderBy(x => Rank(x.GetProperty("name").GetString())).ThenBy(x => x.GetProperty("name").GetString()))
            {
                string name = item.GetProperty("name").GetString()!;
                if (name.Contains("cloud", StringComparison.OrdinalIgnoreCase) || item.TryGetProperty("remote_host", out _) || item.GetProperty("size").GetInt64() == 0) continue;
                using var response = await http.PostAsJsonAsync("show", new { model = name }, ct);
                if (!response.IsSuccessStatusCode) continue;
                var details = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
                if (details.TryGetProperty("remote_model", out _) || details.TryGetProperty("remote_host", out _)) continue;
                var caps = details.GetProperty("capabilities").EnumerateArray().Select(x => x.GetString()).ToArray();
                if (!caps.Contains("completion")) continue;
                models[name] = caps.Contains("thinking");
                var parts = new List<string>();
                if (item.TryGetProperty("details", out var meta))
                {
                    foreach (var key in new[] { "parameter_size", "quantization_level" })
                        if (meta.TryGetProperty(key, out var v) && !string.IsNullOrWhiteSpace(v.GetString())) parts.Add(v.GetString()!);
                }
                parts.Add($"{item.GetProperty("size").GetInt64() / 1e9:0.0} GB on disk");
                metadata[name] = string.Join("   ·   ", parts);
            }
            if (models.Count == 0) Notice.Text = "No local chat models found. Install one in Ollama, then retry.";
            else
            {
                if (!models.ContainsKey(db.Model)) db.Model = models.Keys.First();
                Notice.Text = "";
            }
        }
        catch { models.Clear(); Notice.Text = "Ollama is unavailable. Check the local installation and retry."; }
        finally { checking = false; Buttons(); }
    }
}
