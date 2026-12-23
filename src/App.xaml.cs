using System.Windows;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Cove;

public partial class App : Application
{
    EventWaitHandle? activate;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
#if HARNESS
        bool test = true;
        bool offline = e.Args is ["--offline-test", _];
        bool live = e.Args is ["--study", "--allow-web", _];
        if (!(offline || live) || !Directory.Exists(e.Args[^1]))
        {
            Shutdown(1);
            return;
        }
#else
        bool test = false;
#endif
        activate = new EventWaitHandle(false, EventResetMode.AutoReset,
            test ? "Cove.LocalChat.Checks" : "Cove.LocalChat.Desktop", out var first);
        if (!first) { activate.Set(); Shutdown(); return; }
        Shell window;
        try { window = new Shell(test); }
        catch (Exception ex)
        {
            MessageBox.Show("Could not start Cove. Saved conversations were left intact.\n" + ex.Message);
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(activate, (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
            window.Input.Focus();
        }), null, Timeout.Infinite, false);
        window.Show();
    }
}

public record Turn(string role, string content, string model, string note = "", SearchTrace? Search = null);
public class ThreadData
{
    public List<Turn> Turns { get; set; } = [];
}
public class Library
{
    public string Model { get; set; } = "qwen3.5:4b-q4_K_M";
    public List<ThreadData> Chats { get; set; } = [];
    public bool Dark { get; set; } = true;
    public bool ReducedMotion { get; set; }
    public bool Collapsed { get; set; }
}
class Vault(string path)
{
    public Library Load() => File.Exists(path)
        ? JsonSerializer.Deserialize<Library>(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser))!
        : new();
    public void Save(Library data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path + ".tmp", ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(data), null, DataProtectionScope.CurrentUser));
        File.Move(path + ".tmp", path, true);
    }
}
