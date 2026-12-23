using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Cove;

public partial class Shell
{
    Terra? session;
    const int TerraKey = 0x5445;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint flags, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    void SetupTerra()
    {
        void OpenTerra()
        {
            if (session == null)
            {
                session = new Terra();
                session.Closed += (_, _) => session = null;
                session.Show();
            }
            session?.Reveal();
        }
        var entry = ActionButton(Wpf.Ui.Controls.SymbolRegular.Globe20, "Open Terra", OpenTerra, "Terra");
        Tools.Children.Insert(0, entry);
        SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(this);
            // Ctrl+Alt+Space, with key repeat disabled.
            if (!RegisterHotKey(source.Handle, TerraKey, 0x4003, 0x20)) return;
            entry.ToolTip = "Open Terra   Ctrl+Alt+Space";
            source.AddHook((IntPtr hwnd, int msg, IntPtr key, IntPtr data, ref bool handled) =>
            {
                if (msg == 0x312 && key.ToInt32() == TerraKey)
                {
                    handled = true;
                    OpenTerra();
                }
                return IntPtr.Zero;
            });
            Closing += (_, _) => UnregisterHotKey(source.Handle, TerraKey);
        };
        Closing += (_, _) => session?.Close();
    }
}

public partial class Terra : Window
{
    enum View { Orb, Bar, Panel }
    View view = View.Panel;
    SpeechRecognitionEngine? speech;
    Process? worker;
    Process? sessionProcess;
    bool asking, managed, closed;
    readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(40) };
    readonly string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cove", "Terra.json");

    public Terra()
    {
        InitializeComponent();
        var area = SystemParameters.WorkArea;
        Top = area.Bottom - Height - 24;
        Left = area.Right - Width - 24;
        Loaded += (_, _) =>
        {
            if (!File.Exists(config))
            {
                Note("Terra needs its local NOCA setup. See the Terra section of the Cove README.");
                Status.Text = "Setup required";
                Submit.IsEnabled = Mic.IsEnabled = false;
                return;
            }
            Listen();
        };
        idle.Tick += (_, _) =>
        {
            if (!IsActive && worker == null && Prompt.Text.Length == 0) Resize(View.Orb);
        };
        idle.Start();
        Closed += (_, _) =>
        {
            closed = true;
            idle.Stop();
            Mute();
            Halt();
        };
    }

    void Listen()
    {
        try
        {
            speech = new SpeechRecognitionEngine();
            speech.LoadGrammar(new DictationGrammar());
            speech.SpeechRecognized += (sender, e) => Dispatcher.InvokeAsync(() =>
            {
                if (sender != speech || closed || (worker == null && !Prompt.IsEnabled) || e.Result.Confidence < .45) return;
                var words = e.Result.Text.Trim();
                if (worker != null)
                {
                    if (words.TrimEnd('.').Equals("stop", StringComparison.OrdinalIgnoreCase)) Halt();
                    return;
                }
                Resize(View.Panel);
                Prompt.Text = (Prompt.Text + " " + words).Trim();
                Prompt.CaretIndex = Prompt.Text.Length;
            });
            speech.SetInputToDefaultAudioDevice();
            speech.RecognizeAsync(RecognizeMode.Multiple);
            Mic.Content = "Mute";
            Status.Text = "Listening · review before sending";
            Orb.ToolTip = "Terra · Listening";
        }
        catch (Exception)
        {
            Mute();
            Status.Text = "Mic unavailable · type instead";
            Mic.ToolTip = "Check Windows speech language and microphone access.";
        }
    }

    void Mute()
    {
        var old = speech;
        speech = null;
        old?.Dispose();
        Mic.Content = "Use mic";
        Orb.ToolTip = "Terra · Mic off";
        if (worker == null) Status.Text = "Mic off";
    }

    void ToggleMic(object s, RoutedEventArgs e) { if (speech == null) Listen(); else Mute(); }
    void ExitSession(object s, RoutedEventArgs e) => Close();
    void DragPanel(object s, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
    public void Reveal() { Resize(View.Panel); Activate(); Prompt.Focus(); }
    void Cycle(object s, RoutedEventArgs e) => Resize(view switch
    {
        View.Panel => worker == null ? View.Orb : View.Bar,
        View.Bar => View.Orb, _ => View.Panel
    });

    void Resize(View next)
    {
        view = next;
        var right = Left + Width;
        var bottom = Top + Height;
        Width = view switch { View.Orb => 62, View.Bar => 354, _ => 406 };
        Height = view == View.Panel ? 504 : 62;
        var area = SystemParameters.WorkArea;
        Left = Math.Clamp(right - Width, area.Left, Math.Max(area.Left, area.Right - Width));
        Top = Math.Clamp(bottom - Height, area.Top, Math.Max(area.Top, area.Bottom - Height));
        Heading.Visibility = Controls.Visibility = view == View.Orb ? Visibility.Collapsed : Visibility.Visible;
        Full.Visibility = view == View.Panel ? Visibility.Visible : Visibility.Collapsed;
        Surface.CornerRadius = new CornerRadius(view == View.Orb ? 31 : 22);
        if (view == View.Panel) Scroll.ScrollToEnd();
    }

    void Note(string text)
    {
        Welcome.Visibility = Visibility.Collapsed;
        Log.Children.Add(new TextBox {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0),
            Background = System.Windows.Media.Brushes.Transparent, Foreground = Foreground,
            Margin = new Thickness(0, 3, 6, 9), FontSize = 14
        });
        Scroll.ScrollToEnd();
    }

    void Example(object sender, RoutedEventArgs e)
    {
        Prompt.Text = ((Button)sender).Content.ToString() == "Open Calculator"
            ? "Open Calculator" : "Write a short thank-you note in Notepad.";
        Prompt.Focus();
        Prompt.CaretIndex = Prompt.Text.Length;
    }

    void OnKey(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { if (worker != null) Halt(); else Close(); e.Handled = true; }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && Prompt.IsFocused)
        {
            e.Handled = true;
            if (worker == null || asking) Send(s, e);
        }
    }

    void Cancel(object s, RoutedEventArgs e) => Halt();

    void Disconnect()
    {
        var proc = sessionProcess;
        sessionProcess = null;
        if (proc == null) return;
        try { proc.StandardInput.Close(); } catch (IOException) { }
        _ = DisposeAfterExit(proc);
    }

    static async Task DisposeAfterExit(Process proc)
    {
        try { await proc.WaitForExitAsync(); }
        finally { proc.Dispose(); }
    }

    void Halt()
    {
        if (worker == null) { Disconnect(); return; }
        if (managed)
        {
            Stop.IsEnabled = Submit.IsEnabled = Prompt.IsEnabled = false;
            Status.Text = "Requesting stop…";
            try { worker.StandardInput.Close(); } catch (IOException) { }
            return;
        }
        try { if (!worker.HasExited) worker.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception)
        {
            if (!closed) Note("Could not confirm stop. Check the desktop.");
            return;
        }
        worker = null;
        Disconnect();
        if (!closed) { Note("Stopped. The ChatGPT session ended."); Ready(); }
    }

    void SwitchMode(object sender, RoutedEventArgs e)
    {
        if (worker != null) return;
        Disconnect();
        managed = !managed;
        Prompt.Clear();
        Log.Children.Clear();
        Log.Children.Add(Welcome);
        Welcome.Visibility = Visibility.Visible;
        Mode.Content = managed ? "Managed NOCA  ⇄" : "ChatGPT + NOCA  ⇄";
        Disclosure.Text = managed
            ? "Requests and screen data use the configured NOCA target and model."
            : "Codex can see window content and screenshots and control your desktop.";
        Help.Text = "Send starts desktop control. Use Stop to interrupt.";
        Submit.IsEnabled = true;
        if (managed)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(config));
                var settings = doc.RootElement.GetProperty("managed");
                var target = settings.GetProperty("sandbox").GetString();
                if (!File.Exists(settings.GetProperty("cli").GetString()) || string.IsNullOrWhiteSpace(target))
                    throw new InvalidDataException();
                Help.Text = $"Target · {target}. Each Send starts a managed task.";
            }
            catch (Exception)
            {
                Help.Text = "Setup needed. Configure the NOCA CLI, a linked sandbox and its model route in Terra settings.";
                Disclosure.Text = @"%LOCALAPPDATA%\Cove\Terra.json · See the Cove README.";
                Submit.IsEnabled = false;
            }
        }
        Prompt.IsEnabled = Submit.IsEnabled;
        if (Prompt.IsEnabled) Prompt.Focus();
    }

    void Ready()
    {
        asking = false;
        Submit.Content = "Send";
        Stop.IsEnabled = Mode.IsEnabled = Submit.IsEnabled = Prompt.IsEnabled = true;
        Stop.Visibility = Visibility.Collapsed;
        Status.Text = speech == null ? "Mic off" : "Listening · review before sending";
        Resize(View.Panel);
    }

    Process Connect()
    {
        using var settings = JsonDocument.Parse(File.ReadAllBytes(config));
        var python = settings.RootElement.GetProperty("python").GetString();
        if (python == null || !Path.IsPathFullyQualified(python) || !File.Exists(python))
            throw new InvalidDataException();
        var proc = Process.Start(new ProcessStartInfo(python) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "-I", "-u", Path.Combine(AppContext.BaseDirectory, "Terra", "bridge.py"),
                             managed ? "managed" : "chatgpt" }
        }) ?? throw new IOException();
        _ = proc.StandardError.ReadToEndAsync();
        return proc;
    }

    async void Send(object s, RoutedEventArgs e)
    {
        string goal = Prompt.Text.Trim();
        if (goal.Length == 0 || !Submit.IsEnabled) return;
        bool reply = asking;
        asking = false;
        Process? proc = null;
        try
        {
            if (sessionProcess?.HasExited == true) Disconnect();
            proc = sessionProcess ??= Connect();
            worker = proc;
            Note("You · " + goal);
            Prompt.Clear();
            Mode.IsEnabled = Submit.IsEnabled = Prompt.IsEnabled = false;
            Stop.Visibility = Visibility.Visible;
            Status.Text = managed ? "Managed NOCA…" : "ChatGPT + NOCA…";
            Resize(View.Bar);
            await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(goal));
            if (reply) return;
            while (await proc.StandardOutput.ReadLineAsync() is string line)
            {
                if (worker != proc || closed) return;
                using var packet = JsonDocument.Parse(line);
                var kind = packet.RootElement.GetProperty("kind").GetString();
                var text = packet.RootElement.GetProperty("text").GetString() ?? "";
                if (kind == "status") { Status.Text = text; continue; }
                Note(text);
                if (kind == "question")
                {
                    asking = true;
                    Status.Text = "NOCA needs input";
                    Submit.Content = "Reply";
                    Submit.IsEnabled = Prompt.IsEnabled = true;
                    Reveal();
                    continue;
                }
                if (managed || kind == "error") Disconnect();
                return;
            }
            if (worker == proc && !closed)
            {
                Note("Session disconnected. Check Terra settings before retrying.");
                Disconnect();
            }
        }
        catch (Exception)
        {
            if (closed || (proc != null && worker != proc)) return;
            Note("Terra could not connect. Check the selected provider and Python settings.");
            Disconnect();
            reply = false;
        }
        finally
        {
            if (!reply && worker == proc)
            {
                worker = null;
                if (!closed) Ready();
            }
        }
    }
}
