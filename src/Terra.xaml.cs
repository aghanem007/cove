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
                return;
            }
            session?.Reveal();
        }
        var entry = Launch;
        entry.Click += (_, _) => OpenTerra();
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

    readonly DispatcherTimer pause = new() { Interval = TimeSpan.FromSeconds(1.8) };
    readonly DispatcherTimer collapse = new() { Interval = TimeSpan.FromSeconds(3) };
    bool voiceDraft, dictating;
    Point grab;

    public Terra()
    {
        InitializeComponent();
        var area = SystemParameters.WorkArea;
        Top = area.Bottom - Height - 24;
        Left = area.Right - Width - 24;
        Prompt.TextChanged += (_, _) => { if (!dictating) CancelVoice(); };
        pause.Tick += (_, _) =>
        {
            pause.Stop();
            if (voiceDraft && !closed && speech != null && worker == null && Submit.IsEnabled)
                Send(this, new RoutedEventArgs());
        };
        Loaded += (_, _) =>
        {
            if (!File.Exists(config))
            {
                Note("Terra needs its local NOCA setup. See the Terra section of the Cove README.");
                Status.Text = "Setup required";
                Mode.IsEnabled = Prompt.IsEnabled = Submit.IsEnabled = Mic.IsEnabled = false;
                return;
            }
            Listen();
            if (speech != null) Resize(View.Orb);
        };
        collapse.Tick += (_, _) =>
        {
            collapse.Stop();
            if (view == View.Bar && worker == null) Resize(View.Orb);
        };
        idle.Tick += (_, _) =>
        {
            if (Submit.IsEnabled && !IsActive && worker == null && Prompt.Text.Length == 0) Resize(View.Orb);
        };
        idle.Start();
        Closed += (_, _) =>
        {
            closed = true;
            idle.Stop();
            collapse.Stop();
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
            speech.AudioLevelUpdated += (sender, e) => Dispatcher.InvokeAsync(() =>
            {
                if (sender == speech && Signal.RenderTransform is System.Windows.Media.ScaleTransform meter)
                    meter.ScaleY = Motion.Enabled ? .72 + Math.Min(e.AudioLevel, 60) / 110d : 1;
            });
            speech.SpeechDetected += (sender, _) => Dispatcher.InvokeAsync(() =>
            {
                if (sender == speech && voiceDraft) { pause.Stop(); Status.Text = "Listening"; }
            });
            speech.SpeechRecognitionRejected += (sender, _) => Dispatcher.InvokeAsync(() =>
            {
                if (sender == speech) CancelVoice();
            });
            speech.SpeechRecognized += (sender, e) => Dispatcher.InvokeAsync(() =>
            {
                if (sender == speech && !closed) Recognized(e.Result.Text.Trim(), e.Result.Confidence);
            });
            speech.SetInputToDefaultAudioDevice();
            speech.RecognizeAsync(RecognizeMode.Multiple);
            Mic.Content = "Mute";
            Mic.ToolTip = "Turn microphone off";
            Listening.Visibility = Visibility.Visible;
            Signal.RenderTransform = new System.Windows.Media.ScaleTransform();
            Signal.Opacity = 1;
            if (worker == null) Status.Text = "Listening";
            Orb.ToolTip = "Listening · Click to open · Right-click to mute";
        }
        catch (Exception)
        {
            Mute();
            Status.Text = "Mic unavailable · type instead";
            Mic.ToolTip = "Check Windows speech language and microphone access.";
        }
    }

    void Recognized(string words, float confidence)
    {
        if (confidence < .45 || words.Length == 0) { CancelVoice(); return; }
        bool stop = words.TrimEnd('.', '!').Equals("stop", StringComparison.OrdinalIgnoreCase);
        if (worker != null)
        {
            if (stop) Halt();
            return;
        }
        if (!Prompt.IsEnabled || !Submit.IsEnabled) return;
        if (stop || words.TrimEnd('.').Equals("cancel", StringComparison.OrdinalIgnoreCase))
        {
            if (voiceDraft) CancelVoice(true);
            return;
        }
        // Only hands-free dictation starting from an empty field can run automatically.
        if (!voiceDraft && Prompt.Text.Length != 0) return;
        voiceDraft = dictating = true;
        Prompt.Text = (Prompt.Text + " " + words).Trim();
        Prompt.CaretIndex = Prompt.Text.Length;
        dictating = false;
        Resize(View.Panel);
        Stop.Visibility = Visibility.Visible;
        Stop.Content = "Cancel";
        Status.Text = "Sending in 1.8 seconds";
        pause.Stop();
        pause.Start();
    }

    void CancelVoice(bool clear = false)
    {
        pause.Stop();
        if (!voiceDraft) return;
        voiceDraft = false;
        Stop.Visibility = Visibility.Collapsed;
        Stop.Content = "Stop";
        Status.Text = "Listening";
        if (clear) Prompt.Clear();
    }

    void Mute()
    {
        CancelVoice();
        Listening.Visibility = Visibility.Collapsed;
        Signal.RenderTransform = System.Windows.Media.Transform.Identity;
        Signal.Opacity = .45;
        var old = speech;
        speech = null;
        old?.Dispose();
        Mic.Content = "Use mic";
        Orb.ToolTip = "Mic off · Click to open · Right-click to listen";
        if (worker == null) Status.Text = "Mic off";
    }

    void ToggleMic(object s, RoutedEventArgs e) { if (speech == null) Listen(); else Mute(); }
    void ExitSession(object s, RoutedEventArgs e) => Close();
    void DragPanel(object s, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
    public void Reveal() { Resize(View.Panel); Activate(); Prompt.Focus(); }
    void RightClick(object s, MouseButtonEventArgs e)
    {
        if (Mic.IsEnabled) ToggleMic(s,e);
        e.Handled = true;
    }
    void Grab(object s, MouseButtonEventArgs e) => grab = e.GetPosition(this);
    void MoveOrb(object s, MouseEventArgs e)
    {
        if (Orb.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed &&
            (e.GetPosition(this) - grab).Length >= SystemParameters.MinimumHorizontalDragDistance)
        {
            Orb.ReleaseMouseCapture();
            DragMove();
        }
    }
    void Cycle(object s, RoutedEventArgs e)
    {
        if (view != View.Panel) Reveal();
        else if (!voiceDraft) Resize(worker == null ? View.Orb : View.Bar);
    }

    void Resize(View next)
    {
        collapse.Stop();
        if (view == View.Bar && worker == null && !voiceDraft)
            Status.Text = speech == null ? "Mic off" : "Listening";
        SizeButton.Content = next == View.Bar ? "＋" : "−";
        if (next == view) return;
        view = next;
        var right = Left + Width;
        var bottom = Top + Height;
        Width = view switch { View.Orb => 48, View.Bar => 292, _ => 340 };
        Height = view == View.Panel ? 410 : 48;
        var area = SystemParameters.WorkArea;
        Left = Math.Clamp(right - Width, area.Left, Math.Max(area.Left, area.Right - Width));
        Top = Math.Clamp(bottom - Height, area.Top, Math.Max(area.Top, area.Bottom - Height));
        Heading.Visibility = Controls.Visibility = view == View.Orb ? Visibility.Collapsed : Visibility.Visible;
        Full.Visibility = view == View.Panel ? Visibility.Visible : Visibility.Collapsed;
        Surface.CornerRadius = new CornerRadius(view == View.Panel ? 22 : 24);
        if (view == View.Panel) { Scroll.ScrollToEnd(); Motion.Enter(Full,6); }
        else if (view == View.Bar) Motion.Enter(Heading,4);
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
        if (e.Key == Key.Escape) { if (voiceDraft) CancelVoice(true); else if (worker != null) Halt(); else Close(); e.Handled = true; }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && Prompt.IsFocused)
        {
            e.Handled = true;
            if (worker == null || asking) Send(s, e);
        }
    }

    void Cancel(object s, RoutedEventArgs e) { if (voiceDraft) CancelVoice(true); else Halt(); }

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
        CancelVoice();
        managed = !managed;
        Prompt.Clear();
        Log.Children.Clear();
        Log.Children.Add(Welcome);
        Welcome.Visibility = Visibility.Visible;
        Mode.Content = managed ? "Managed NOCA  ⇄" : "ChatGPT + NOCA  ⇄";
        Disclosure.Text = managed
            ? "Requests and screen data use the configured NOCA target and model."
            : "Codex can see window content and screenshots and control your desktop.";
        Help.Text = "Voice runs after a short pause. Type and press Send for manual control.";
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
                Help.Text = $"Target · {target}. Each request starts a managed task.";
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

    void Ready(bool completed = false)
    {
        asking = false;
        Submit.Content = "Send";
        Stop.IsEnabled = Mode.IsEnabled = Submit.IsEnabled = Prompt.IsEnabled = true;
        Stop.Visibility = Visibility.Collapsed;
        Status.Text = speech == null ? "Mic off" : "Listening";
        if (!completed) { Resize(View.Panel); return; }
        Resize(View.Bar);
        Status.Text = Log.Children.OfType<TextBox>().LastOrDefault()?.Text.ReplaceLineEndings(" ") ?? "Done";
        collapse.Start();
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
        CancelVoice();
        bool completed = false;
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
                completed = kind == "answer";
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
                if (!closed) Ready(completed);
            }
        }
    }
}
