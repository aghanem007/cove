using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using Path = System.Windows.Shapes.Path;

namespace Cove;

public partial class Shell
{
    void BuildCaption()
    {
        const string expand = "M1.5,1.5 H11.5 V11.5 H1.5 Z";
        const string restore = "M1.5,3.5 H9.5 V11.5 H1.5 Z M3.5,3.5 V1.5 H11.5 V9.5 H9.5";
        Button Add(string title, string shape, Action action)
        {
            var mark = new Path
            {
                Data = Geometry.Parse(shape),
                Width = 13,
                Height = 13,
                StrokeThickness = 1.25,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            };
            mark.SetResourceReference(Path.StrokeProperty, "CoveCaption");
            var button = new Button { Content = mark, ToolTip = title, Style = (Style)FindResource("CaptionControl") };
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            AutomationProperties.SetName(button, title);
            button.Click += (_, _) => action();
            SystemButtons.Children.Add(button);
            return button;
        }
        Add("Minimize", "M1,6.5 H12", () => SystemCommands.MinimizeWindow(this));
        var maximize = Add("Maximize", expand, () =>
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        });
        Add("Close", "M1.5,1.5 L11.5,11.5 M11.5,1.5 L1.5,11.5", Close);
        StateChanged += (_, _) =>
        {
            bool full = WindowState == WindowState.Maximized;
            Frame.Margin = new Thickness(full ? 8 : 0);
            ((Path)maximize.Content).Data = Geometry.Parse(full ? restore : expand);
            string title = full ? "Restore" : "Maximize";
            maximize.ToolTip = title;
            AutomationProperties.SetName(maximize, title);
        };
    }
}
