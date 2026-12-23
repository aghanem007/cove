using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cove;

public partial class Terra
{
    // HARNESS builds disable microphone access. These examples never call Send or Connect.
    internal static async Task CheckOverlay(string folder, FrameworkElement frame, Action<bool, string> check)
    {
        var terra = new Terra();
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Shot(string name, FrameworkElement target)
        {
            await Task.Delay(380);
            var size = target.RenderSize;
            var image = new RenderTargetBitmap((int)Math.Ceiling(size.Width * 2),
                (int)Math.Ceiling(size.Height * 2), 192, 192, PixelFormats.Pbgra32);
            image.Render(target);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            enc.Save(file);
        }
        try
        {
            terra.Show();
            terra.SetListening();
            await Shot("terra-listening", terra.Root);
            var area = SystemParameters.WorkArea;
            check(terra.speech == null && terra.worker == null, "no microphone or worker in overlay fixture");
            check(Math.Abs(terra.Left + terra.Width / 2 - area.Left - area.Width / 2) < 2 &&
                  terra.Top < area.Top + 10 && terra.Orb.IsVisible && terra.VoiceStop.IsVisible, "voice is top center");
            terra.Recognized("Example", .95f);
            check(terra.voiceDraft && !terra.Surface.IsVisible && terra.pause.IsEnabled, "voice keeps typing panel hidden");
            Click(terra.VoiceStop);
            check(!terra.pause.IsEnabled && terra.Prompt.Text == "" && !terra.closed, "cancel pending command");
            terra.Recognized("Example", .95f);
            terra.Recognized("stop", .95f);
            check(!terra.pause.IsEnabled && !terra.voiceDraft, "spoken stop cancels pending input");
            terra.Status.Text = ProgressLabel("Opening Calculator");
            await Shot("terra-working", terra.Root);
            terra.SetListening();
            terra.DisplayReply("Yes, this is Windows.");
            var reply = terra.overlay!;
            await Shot("terra-short", (FrameworkElement)reply.Content);
            check(!reply.IsCard && reply.IsVisible && reply.Top > terra.Top + terra.Height &&
                  Math.Abs(reply.Left + reply.Width / 2 - terra.Left - terra.Width / 2) < 2, "plain caption below orb");
            string question = QuestionText("{\"question\":\"Which draft should I use?\"}");
            terra.DisplayReply(question, true);
            check(reply.IsCard && question == "Which draft should I use?", "question uses a separate card");
            terra.RequestReply("I found two versions of the outline.\nThe newer one includes Monday’s edits.\nWhich one should I open?");
            await Shot("terra-question", (FrameworkElement)reply.Content);
            check(reply.Width <= 420 && reply.Height > 70 && !terra.Surface.IsVisible, "long question wraps while orb stays visible");
            check(terra.asking && terra.VoiceLabel.Text == "Which one should I open?", "question updates the pill");
            // Render a sample desktop using only test visuals, never a screen capture.
            var scene = new DrawingVisual();
            using (var dc = scene.RenderOpen())
            {
                var screen = new Rect(0, 0, 1240, 590);
                var window = new Rect(18, 50, 756, 756 * frame.ActualHeight / frame.ActualWidth);
                var control = new Rect(450, 5, 340, 90);
                var card = new Size(reply.Width, reply.Height);
                var position = TerraReply.Position(screen, window, control, card, true);
                dc.DrawRectangle(new ImageBrush(new BitmapImage(new Uri("pack://application:,,,/night.png"))) {
                    Stretch = Stretch.UniformToFill }, null, screen);
                void Draw(FrameworkElement element, Rect bounds, double radius = 0)
                {
                    var brush = new VisualBrush(element) { ViewboxUnits = BrushMappingMode.Absolute,
                        Viewbox = new Rect(element.RenderSize), Stretch = Stretch.Fill };
                    dc.DrawRoundedRectangle(brush, null, bounds, radius, radius);
                }
                Draw(frame, window, 14);
                Draw(terra.Root, control);
                Draw((FrameworkElement)reply.Content, new Rect(position, card));
            }
            var preview = new RenderTargetBitmap(1240, 590, 96, 96, PixelFormats.Pbgra32);
            preview.Render(scene);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(preview));
            using (var file = File.Create(Path.Combine(folder, "terra-desktop.png"))) encoder.Save(file);
            terra.Note("Done.");
            terra.Ready();
            await Task.Delay(80);
            check(!reply.IsCard && reply.Width < 140 && reply.Height < 60 && reply.IsVisible, "short answer after card");
            var desktop = new Rect(0, 0, 1920, 1080);
            var app = new Rect(0, 0, 1250, 850);
            var orb = new Rect(790, 5, 340, 90);
            var size = new Size(400, 130);
            var right = TerraReply.Position(desktop, app, orb, size, true);
            check(right.X > app.Right && right.X + size.Width < desktop.Right, "space on right of app");
            app.X = 670;
            var left = TerraReply.Position(desktop, app, orb, size, true);
            check(left.X > 0 && left.X + size.Width < app.Left, "space on left of app");
            var corner = TerraReply.Position(desktop, desktop, orb, size, true);
            check(corner.X > 1400 && corner.Y > 900 && desktop.Contains(new Rect(corner, size)), "maximized app fallback");
            terra.Mute();
            Click(terra.Orb);
            check(terra.Surface.IsVisible && !reply.IsVisible && !terra.Voice.IsVisible, "orb opens manual input");
            terra.Prompt.Text = "Keep my draft";
            terra.Recognized("other words", .95f);
            check(terra.Prompt.Text == "Keep my draft" && !terra.pause.IsEnabled, "typed text is never submitted by speech");
            await Shot("terra-panel", terra.Root);
            terra.Prompt.Clear();
            Click(terra.SizeButton);
            terra.Mute();
            check(terra.Voice.IsVisible && terra.VoiceLabel.Text == "Mic off", "mute is visible");
            Click(terra.VoiceStop);
            check(terra.closed && !reply.IsVisible, "idle stop ends session");
        }
        finally { if (!terra.closed) terra.Close(); }
    }
}
