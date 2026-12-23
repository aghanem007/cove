using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using Wpf.Ui.Appearance;

namespace Cove;

public partial class Shell
{
    // Mutable brushes also update existing FlowDocuments and any streaming text.
    static readonly Dictionary<string, (string Day, string Night)> Palette = new()
    {
        ["Text"] = ("#20232D", "#F7F6F4"),
        ["Body"] = ("#242630", "#EFEFF2"),
        ["Control"] = ("#292C36", "#F2F1EF"),
        ["Label"] = ("#30313B", "#EEEEF1"),
        ["Muted"] = ("#545967", "#C3C4CB"),
        ["Faint"] = ("#575A64", "#BEBDC4"),
        ["Hint"] = ("#5C606A", "#C8C7CB"),
        ["Paper"] = ("#F6F5F5", "#17181E"),
        ["Rim"] = ("#FFFFFF", "#222C40"),
        ["Compose"] = ("#B3FFFFFF", "#A226262C"),
        ["Stroke"] = ("#280E1422", "#26FFFFFF"),
        ["Accent"] = ("#87491F", "#FFC58E"),
        ["Action"] = ("#8A512A", "#8D623D"),
        ["Error"] = ("#91452F", "#FFAE94"),
        ["Code"] = ("#EBEBEF", "#292A32"),
        ["Inline"] = ("#D7DFEE", "#373844"),
        ["Bubble"] = ("#CDFDFEFF", "#CB36363F"),
        ["Link"] = ("#774626", "#F4C79A"),
        ["Chip"] = ("#ADFFFFFF", "#22FFFFFF"),
        ["ChipEdge"] = ("#302E3034", "#38FFFFFF"),
        ["New"] = ("#CCFFFFFF", "#902F405C"),
        ["NewEdge"] = ("#F8FFFFFF", "#444F6B"),
        ["Glass"] = ("#FAF7F7FA", "#F526262D"),
        ["Edge"] = ("#B4B8BE", "#61616C"),
        ["Select"] = ("#DADDE4", "#44444F"),
        ["CardInk"] = ("#74431A", "#F8CDA4"),
        ["CardBody"] = ("#353342", "#ECEBED"),
        ["CardDetail"] = ("#504F59", "#C5C5CB"),
        ["Tint1"] = ("#FDF8F2", "#403730"),
        ["Tint2"] = ("#EDF0F7", "#303039"),
        ["Tint3"] = ("#FAFBFF", "#333948"),
        ["Shine"] = ("#E6FFFFFF", "#22D8EAFF"),
        ["CardBase"] = ("#F4F4F5", "#303040"),
        ["CardEdge"] = ("#D0D0D4", "#565761"),
        ["Ghost"] = ("#506AB1", "#D4E2FF"),
        ["GhostEye"] = ("#FFFFFF", "#212C4E"),
        ["GhostBlush"] = ("#C3D9FF", "#8A9DE5"),
        ["Status"] = ("#249775", "#58DAAD"),
        ["Caption"] = ("#20222A", "#F8F8F9"),
        ["Pressed"] = ("#5FA2ABBD", "#45FFFFFF"),
        ["Hover"] = ("#26000000", "#1EFFFFFF"),
    };
    static readonly Dictionary<string, SolidColorBrush> BrushesByName = new();
    static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    static SolidColorBrush Ink(string key) => BrushesByName.TryGetValue(key, out var brush)
        ? brush : new SolidColorBrush(ColorOf(key));

    void ApplyTheme()
    {
        var dark = db.Dark;
        ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light,
            Wpf.Ui.Controls.WindowBackdropType.None, false);
        var resources = Application.Current.Resources;
        foreach (var (name, pair) in Palette)
        {
            var color = ColorOf(dark ? pair.Night : pair.Day);
            if (BrushesByName.TryGetValue(name, out var brush)) brush.Color = color;
            else BrushesByName[name] = new SolidColorBrush(color);
            resources["Cove" + name] = new SolidColorBrush(color);
        }
        Wallpaper.Source = new System.Windows.Media.Imaging.BitmapImage(
            new Uri(dark ? "pack://application:,,,/night.png" : "pack://application:,,,/day.png"));
        Lens.InvalidateVisual();
        Footer.InvalidateVisual();
        string hint = dark ? "Switch to light mode" : "Switch to dark mode";
        Ghost.Content = hint;
        Ghost.ToolTip = hint + "   Ctrl+Shift+D";
        AutomationProperties.SetName(Ghost, hint);
        AutomationProperties.SetHelpText(Ghost, "Change Cove's color theme. Ctrl+Shift+D");
    }
    void SwapTheme()
    {
        menu.IsOpen = false;
        db.Dark = !db.Dark;
        ApplyTheme();
        Save();
    }
}
