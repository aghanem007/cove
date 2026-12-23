using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Cove;

// Keep replies independent of the microphone window so the desktop underneath stays usable.
internal sealed class TerraReply : Window
{
    const int StyleIndex = -20, TransparentInput = 0x20, NoActivate = 0x08000000;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetStyle(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetStyle(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Bounds bounds);
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }

    readonly DispatcherTimer lifetime = new();
    readonly TextBlock message = new() {
        Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.Medium,
        TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
        LineHeight = 25, LineStackingStrategy = LineStackingStrategy.BlockLineHeight
    };
    readonly Border box = new() { CornerRadius = new CornerRadius(18) };
    internal bool IsCard { get; private set; }

    public TerraReply(Terra terra)
    {
        Owner = terra;
        Title = "Terra reply";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = ShowInTaskbar = Focusable = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = terra.FontFamily;
        box.Child = message;
        Content = box;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            SetStyle(handle, StyleIndex, GetStyle(handle, StyleIndex) | TransparentInput | NoActivate);
        };
        lifetime.Tick += (_, _) => Dismiss();
        Closed += (_, _) => lifetime.Stop();
    }

    public void Dismiss()
    {
        lifetime.Stop();
        Hide();
        message.Text = "";
    }

    Rect ActiveBounds()
    {
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero || handle == new WindowInteropHelper(Owner).Handle ||
            !GetWindowRect(handle, out var b) || b.Right <= b.Left || b.Bottom <= b.Top) return Rect.Empty;
        var dpi = VisualTreeHelper.GetDpi(Owner);
        return new Rect(b.Left / dpi.DpiScaleX, b.Top / dpi.DpiScaleY,
            (b.Right - b.Left) / dpi.DpiScaleX, (b.Bottom - b.Top) / dpi.DpiScaleY);
    }

    internal static Point Position(Rect area, Rect app, Rect orb, Size size, bool card)
    {
        const double gap = 18;
        double x = orb.Left + (orb.Width - size.Width) / 2;
        double y = orb.Bottom + 14;
        if (card)
        {
            if (app.IsEmpty || !app.IntersectsWith(area))
                return new Point(area.Right - size.Width - gap, area.Bottom - size.Height - gap);
            if (app.Right + size.Width + 2 * gap <= area.Right) x = app.Right + gap;
            else if (app.Left - size.Width - 2 * gap >= area.Left) x = app.Left - gap - size.Width;
            else return new Point(area.Right - size.Width - gap, area.Bottom - size.Height - gap);
            y = app.Top + (app.Height - size.Height) / 2;
        }
        else if (y + size.Height > area.Bottom - gap) y = orb.Top - size.Height - 14;
        return new Point(Math.Clamp(x, area.Left + gap, area.Right - size.Width - gap),
                         Math.Clamp(y, area.Top + gap, area.Bottom - size.Height - gap));
    }

    public void Present(string text, bool needsReply)
    {
        lifetime.Stop();
        var area = SystemParameters.WorkArea;
        if (area.Width < 160 || area.Height < 160) return;
        IsCard = needsReply || text.Length > 84 || text.Count(c => c == '\n') >= 2;
        message.Text = text.Length > 620 ? text[..619] + "…" : text;
        message.TextAlignment = IsCard ? TextAlignment.Left : TextAlignment.Center;
        message.MaxHeight = Math.Min(area.Height - 90, IsCard ? 200 : 75);
        message.Effect = IsCard ? null : new DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 1 };
        box.Background = IsCard ? new SolidColorBrush(Color.FromArgb(246, 15, 15, 19)) : null;
        box.Padding = IsCard ? new Thickness(18, 12, 18, 14) : new Thickness(10);
        box.Effect = IsCard ? null : new DropShadowEffect { BlurRadius = 7, ShadowDepth = 1, Opacity = 1 };
        double limit = Math.Min(area.Width - 40, IsCard ? 420 : 580);
        // Setting Width can force a second layout at the old height. Snapshot both first.
        double padding = box.Padding.Left + box.Padding.Right;
        message.Measure(new Size(limit - padding, double.PositiveInfinity));
        var measured = message.DesiredSize;
        Width = Math.Min(limit, Math.Ceiling(measured.Width + padding));
        Height = Math.Ceiling(measured.Height + box.Padding.Top + box.Padding.Bottom);
        var point = Position(area, ActiveBounds(), new Rect(Owner.Left, Owner.Top, Owner.Width, Owner.Height),
                             new Size(Width, Height), IsCard);
        Left = point.X;
        Top = point.Y;
        if (!IsVisible) Show();
        Motion.Enter(box, 4);
        if (needsReply) return;
        lifetime.Interval = TimeSpan.FromSeconds(Math.Clamp(3 + text.Length / 13d, 5, 20));
        lifetime.Start();
    }
}
