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
        ["Text"] = ("#1B2940", "#EDF2FC"),
        ["Body"] = ("#203048", "#DFE7F6"),
        ["Control"] = ("#384559", "#CBDAF0"),
        ["Label"] = ("#344259", "#D5DFF2"),
        ["Muted"] = ("#576783", "#A7B8D4"),
        ["Faint"] = ("#697991", "#A6B5CC"),
        ["Hint"] = ("#77859C", "#A0AFC7"),
        ["Paper"] = ("#FCFDFF", "#11151E"),
        ["Rim"] = ("#FFFFFF", "#222C40"),
        ["Compose"] = ("#FFFFFF", "#1C2535"),
        ["Stroke"] = ("#D6E1F2", "#364661"),
        ["Accent"] = ("#345BC3", "#9AB6FF"),
        ["Action"] = ("#3457BA", "#5476DB"),
        ["Error"] = ("#91452F", "#FFAE94"),
        ["Code"] = ("#EAF0FA", "#1C2638"),
        ["Inline"] = ("#E7EFF9", "#293956"),
        ["Bubble"] = ("#E9EFFC", "#253553"),
        ["Link"] = ("#3958A4", "#A4BEFF"),
        ["Chip"] = ("#BFFFFFFF", "#CA253146"),
        ["ChipEdge"] = ("#DFE6F1", "#394862"),
        ["New"] = ("#CCFFFFFF", "#902F405C"),
        ["NewEdge"] = ("#F8FFFFFF", "#444F6B"),
        ["Glass"] = ("#FAFCFEFF", "#FD192130"),
        ["Edge"] = ("#CBD7EB", "#394963"),
        ["Select"] = ("#E6EEFC", "#304565"),
        ["CardInk"] = ("#244689", "#B4CEFF"),
        ["CardBody"] = ("#394E6E", "#DBE6FC"),
        ["CardDetail"] = ("#566F92", "#A4BADB"),
        ["Tint1"] = ("#E3E2F4FF", "#E52E4661"),
        ["Tint2"] = ("#C5F1F7FF", "#E124334B"),
        ["Tint3"] = ("#DADFE6FF", "#ED2D3254"),
        ["Shine"] = ("#E6FFFFFF", "#22D8EAFF"),
        ["CardBase"] = ("#7EFEFFFF", "#CC152034"),
        ["CardEdge"] = ("#D8E4F6", "#425577"),
        ["Ghost"] = ("#506AB1", "#D4E2FF"),
        ["GhostEye"] = ("#FFFFFF", "#212C4E"),
        ["GhostBlush"] = ("#C3D9FF", "#8A9DE5"),
        ["Status"] = ("#249775", "#58DAAD"),
        ["Caption"] = ("#293C57", "#E5EDFC"),
        ["Pressed"] = ("#B9CEE9", "#475F81"),
        ["Hover"] = ("#DDE8FA", "#32425D"),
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
        static LinearGradientBrush Wash(params string[] colors)
        {
            var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(.72, 1) };
            for (int i = 0; i < colors.Length; i++)
                fill.GradientStops.Add(new GradientStop(ColorOf(colors[i]), (double)i / (colors.Length - 1)));
            return fill;
        }
        Frame.Background = dark ? Wash("#192936", "#1C2336", "#202442") : Wash("#DAEBF7", "#E7E9FA", "#C8DBF1");
        Side.Background = dark ? Wash("#3517304E", "#18192343", "#32273758", "#300A3046") :
            Wash("#8AFFFFFF", "#33C9E2FC", "#30D6CFFA", "#72D2F4FB");
        var glow = new RadialGradientBrush { Center = new Point(.52, .48), RadiusX = .52, RadiusY = .58 };
        glow.GradientStops.Add(new GradientStop(ColorOf(dark ? "#203153" : "#DCEBFC"), 0));
        glow.GradientStops.Add(new GradientStop(ColorOf(dark ? "#80223152" : "#60E1EAFD"), .55));
        glow.GradientStops.Add(new GradientStop(ColorOf(dark ? "#0011151E" : "#00EDF4FF"), 1));
        Home.Background = glow;
        string hint = dark ? "Switch to light mode" : "Switch to dark mode";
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
