using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;
using S = Wpf.Ui.Controls.SymbolRegular;

namespace Cove;

public partial class Shell
{
    readonly Dictionary<string, string> metadata = [];
    readonly List<Button> choices = [];
    static (string Heading, string Body) Guide(string id) => id switch
    {
        "qwen3.5:4b-q4_K_M" => ("Fast everyday chat",
            "Start here for drafts, quick questions and small code fixes. Uses the least GPU memory of these Qwen models."),
        "qwen3.5:4b-q8_0" => ("Higher precision",
            "Same 4B model, stored more precisely. Uses more memory and can be slower. You may see little difference in replies."),
        "qwen3.5:9b-q4_K_M" => ("Harder coding & reasoning",
            "Try tricky bugs and multi-step problems. This larger model needs more GPU memory and can take longer to reply."),
        "qwen3.5:27b-q4_K_M" => ("Complex code & deeper reasoning",
            "Try this for complex bugs or design decisions. It shares work between your CPU and GPU, so replies are slower."),
        _ => ("Local chat model", "Try a familiar question to judge speed and quality on this PC.")
    };

    async void Pick()
    {
        if (running != null || checking) return;
        if (menu.IsOpen) { menu.IsOpen = false; return; }
        if (drawer) Toggle();
        await Discover();
        if (models.Count == 0 || running != null || !IsActive) return;
        var stack = new StackPanel { Width = 312 };
        var header = Label("Installed on this PC", 12, "Muted");
        header.Margin = new Thickness(11, 5, 0, 7);
        stack.Children.Add(header);
        var rows = new StackPanel();
        stack.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 188, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var heading = Label("", 14, "CardInk");
        heading.FontWeight = FontWeights.SemiBold;
        var description = Label("", 13, "CardBody");
        description.TextWrapping = TextWrapping.Wrap;
        description.LineHeight = 18; description.Height = 54;
        description.Margin = new Thickness(0, 4, 0, 5);
        var detail = Label("", 12, "CardDetail");
        var card = new StackPanel();
        card.Children.Add(heading); card.Children.Add(description); card.Children.Add(detail);
        var glass = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, .82) };
        glass.GradientStops.Add(new GradientStop(Ink("Tint1").Color, 0));
        glass.GradientStops.Add(new GradientStop(Ink("Tint2").Color, .46));
        glass.GradientStops.Add(new GradientStop(Ink("Tint3").Color, 1));
        var inner = new Border
        {
            Child = card,
            Padding = new Thickness(13, 10, 13, 9),
            CornerRadius = new CornerRadius(12),
            BorderBrush = Ink("Shine"),
            BorderThickness = new Thickness(1),
            Background = glass
        };
        stack.Children.Add(new Border
        {
            Child = inner,
            Height = 124,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Direction = 270, Color = Ink("#33568C").Color, Opacity = .15 },
            Margin = new Thickness(1, 8, 1, 1),
            CornerRadius = new CornerRadius(12),
            Background = Ink("CardBase"),
            BorderThickness = new Thickness(1),
            BorderBrush = Ink("CardEdge")
        });
        choices.Clear();
        void Preview(Button row)
        {
            string id = (string)row.Tag;
            (heading.Text, description.Text) = Guide(id);
            detail.Text = metadata[id];
            foreach (var b in choices) b.Background = b == row ? Ink("Select") : Brushes.Transparent;
            row.BringIntoView();
        }
        foreach (var name in models.Keys)
        {
            var b = ActionButton(name == db.Model ? S.Checkmark20 : S.Cube20, name, () =>
            {
                db.Model = name; Save(); menu.IsOpen = false; Buttons(); FocusInput();
            }, Pretty(name));
            b.Tag = name;
            b.ToolTip = null;
            var guide = Guide(name);
            AutomationProperties.SetHelpText(b, guide.Heading + ". " + guide.Body + " " + metadata[name]);
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Height = 37;
            b.Padding = new Thickness(10, 5, 10, 5);
            ((TextBlock)((StackPanel)b.Content).Children[1]).MaxWidth = 236;
            b.MouseEnter += (_, _) => Preview(b);
            b.GotKeyboardFocus += (_, _) => Preview(b);
            b.FocusVisualStyle = null;
            choices.Add(b); rows.Children.Add(b);
        }
        menu.Child = new Border
        {
            Background = Ink("Glass"),
            BorderBrush = Ink("Edge"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(17),
            Padding = new Thickness(8),
            Child = stack
        };
        stack.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { menu.IsOpen = false; FocusInput(); e.Handled = true; }
            if (e.Key is Key.Down or Key.Up or Key.Tab)
            {
                int step = e.Key == Key.Up || e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1;
                int i = choices.FindIndex(b => b.IsKeyboardFocused);
                choices[(i + step + choices.Count) % choices.Count].Focus();
                e.Handled = true;
            }
        };
        var selected = choices.First(b => (string)b.Tag == db.Model);
        Preview(selected);
        menu.IsOpen = true;
        selected.Focus();
    }
}
