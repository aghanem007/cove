using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using S = Wpf.Ui.Controls.SymbolRegular;

namespace Cove;

public partial class Shell
{
    bool? lastHome;

    void SetupSurface(bool test)
    {
        SidebarButton.Click += (_, _) => Toggle();
        History.Click += (_, _) => Toggle();
        Settings.Click += (_, _) => Panel(true);
        Dismiss.Click += (_, _) => Toggle();
        Drawer.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == Drawer) Toggle(); };
        Ghost.Click += (_, _) => SwapTheme();
        Fresh.Click += (_, _) => Open(new());
        MotionButton.Click += (_, _) => { db.ReducedMotion = !db.ReducedMotion; UpdateMotion(); Save(); };
        ShortcutHelp.Text = "New chat     Ctrl+N\nHistory     Ctrl+B\nSearch web     Ctrl+K\nChoose model     Ctrl+L\nChange theme     Ctrl+Shift+D\nOpen Terra     Ctrl+Alt+Space\nClose panel or stop reply     Esc";
        quick = ActionButton(S.Add20, "New chat   Ctrl+N", () => Open(new()));
        ChatTools.Children.Add(quick);
        ChatTools.Children.Add(ActionButton(S.History20, "History   Ctrl+B", Toggle));
        var terra = ActionButton(S.Mic20, "Open Terra", () => Launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
        terra.Content = new System.Windows.Shapes.Path { Style = (Style)FindResource("Wave") };
        ChatTools.Children.Add(terra);
        ChatTools.Children.Add(ActionButton(S.Settings20, "Settings", () => Panel(true)));
        if (!test) SetupTerra();
        Ribbon.IsVisibleChanged += (_, _) => UpdateRibbon();
        StateChanged += (_, _) => UpdateRibbon();
        SystemParameters.StaticPropertyChanged += SystemMotionChanged;
        Closed += (_, _) => SystemParameters.StaticPropertyChanged -= SystemMotionChanged;
        UpdateMotion();
        Loaded += (_, _) => { Motion.Enter(Hero); Motion.Enter(Footer, 16); };
        Wallpaper.SizeChanged += (_, _) => { Lens.InvalidateVisual(); Footer.InvalidateVisual(); };
        Compose.SizeChanged += (_, _) => Lens.InvalidateVisual();
    }

    void SystemMotionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
            UpdateMotion();
    }

    void UpdateMotion()
    {
        Motion.Reduced = db.ReducedMotion;
        MotionButton.Content = Motion.Enabled ? "Reduce motion" : db.ReducedMotion ? "Use system motion settings" : "Motion disabled by Windows";
        MotionButton.IsEnabled = Motion.Enabled || db.ReducedMotion;
        UpdateRibbon();
    }

    void UpdateRibbon()
    {
        bool active = Motion.Enabled && Ribbon.IsVisible && WindowState != WindowState.Minimized;
        if (active == RibbonTurn.HasAnimatedProperties) return;
        if (active) GlassLoop.Geometry ??= CreateRibbon();
        Emblem.Visibility = ShowIf(!active);
        RibbonScene.Visibility = ShowIf(active);
        RibbonTurn.BeginAnimation(AxisAngleRotation3D.AngleProperty, active
            ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(12)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }

    static MeshGeometry3D CreateRibbon()
    {
        // Sweep a slim, rounded glass strip around a tilted loop. The bank of
        // the strip changes along the path, so it keeps depth even edge-on.
        var mesh = new MeshGeometry3D();
        const int segments = 144, sides = 32;
        var horizontal = new Vector3D(Math.Cos(Math.PI / 6), .5, 0);
        var across = new Vector3D(-.195, .39 * horizontal.X, -Math.Sqrt(1 - .39 * .39));
        var normal = Vector3D.CrossProduct(horizontal, across);
        for (int i = 0; i < segments; i++)
        {
            var (sin, cos) = Math.SinCos(Math.Tau * i / segments);
            var radial = cos * horizontal + sin * across;
            var (bank, flat) = Math.SinCos(.96 * cos + .10 * sin);
            var width = flat * radial + bank * normal;
            var depth = flat * normal - bank * radial;
            for (int j = 0; j < sides; j++)
            {
                var (v, u) = Math.SinCos(Math.Tau * j / sides);
                mesh.Positions.Add((Point3D)(.81 * radial + (.19 + .052 * cos * cos) * u * width + .044 * v * depth));
                mesh.TextureCoordinates.Add(new Point((1 + cos) / 2, (1 + u) / 2));
                int here = i * sides, next = (i + 1) % segments * sides;
                int k = (j + 1) % sides;
                mesh.TriangleIndices.Add(here + j);
                mesh.TriangleIndices.Add(next + j);
                mesh.TriangleIndices.Add(next + k);
                mesh.TriangleIndices.Add(here + j);
                mesh.TriangleIndices.Add(next + k);
                mesh.TriangleIndices.Add(here + k);
            }
        }
        mesh.Freeze();
        return mesh;
    }

    void Toggle()
    {
        if (!drawer) { Panel(false); return; }
        drawer = false;
        Layout();
        FocusInput();
    }

    void Panel(bool preferences)
    {
        menu.IsOpen = false;
        drawer = true;
        DrawerTitle.Text = preferences ? "Settings" : "History";
        Preferences.Visibility = ShowIf(preferences);
        HistoryList.Visibility = ShowIf(!preferences);
        Layout();
        Dismiss.Focus();
        Motion.Enter(Side);
    }

    void ArrangeChat(bool empty)
    {
        Veil.Visibility = ShowIf(!empty);
        Grid.SetRow(Compose, empty ? 1 : 2);
        ChatTitle.Text = empty ? "" : current.Turns[0].content.Split('\n')[0];
        Layout();
        if (lastHome.HasValue && lastHome != empty)
        {
            Motion.Enter(Compose, empty ? 35 : -42);
            Motion.Enter(empty ? (FrameworkElement)Footer : Scroll);
        }
        lastHome = empty;
    }

    static string CompactModel(string id)
    {
        string full = Pretty(id);
        return full.StartsWith("Qwen 3.5 ") ? full.Split('·')[0].Trim() : full;
    }

    double ModelWidth() => Math.Clamp(ActualWidth -
        (current.Turns.Count == 0 ? 290 : ActualWidth < 505 ? 357 : 415), 65, 215);

    void Layout()
    {
        bool empty = current.Turns.Count == 0;
        bool small = ActualHeight < 625;
        bool narrow = ActualWidth < 505;
        Drawer.Visibility = ShowIf(drawer);
        Compose.IsEnabled = Scroll.IsEnabled = Footer.IsEnabled = !drawer;
        Footer.Visibility = ShowIf(empty && !webPreview);
        ChatTools.Visibility = ShowIf(!empty);
        ChatTools.Children[1].Visibility = ShowIf(!narrow);
        ChatTitle.Visibility = ShowIf(!empty && ActualWidth > 630);
        ChatTitle.MaxWidth = Math.Max(80, ActualWidth - 395);
        foreach (Button idea in Ideas.Children)
            idea.Padding = new Thickness(narrow ? 6 : 16,7,narrow ? 6 : 16,7);
        NewLabel.Visibility = HistoryLabel.Visibility = ShowIf(!narrow);
        Headline.FontSize = narrow || small ? 26 : 35;
        Ribbon.Width = small ? 74 : ActualHeight < 700 ? 110 : 136;
        Hero.Margin = new Thickness(0,0,0,small ? 12 : 40);
        Ideas.Margin = new Thickness(0,small ? 5 : 20,0,0);
        Footer.Margin = new Thickness(0,4,0,small ? 12 : 43);
        Compose.Margin = new Thickness(narrow ? 10 : 16,0,narrow ? 10 : 16,small ? 5 : 18);
        Lens.Padding = narrow ? new Thickness(11,12,11,10) : new Thickness(17,15,16,13);
        Input.MaxHeight = small ? 60 : 114;
        PreviewScroll.MaxHeight = Math.Clamp(ActualHeight - (small ? 277 : 350), 138, 355);
        WebLabel.Visibility = ShowIf(!webPreview && ActualWidth >= 620 && empty);
        if (Picker.Content is StackPanel items && items.Children[1] is TextBlock model)
        {
            model.MaxWidth = ModelWidth();
            if (!checking && models.Count > 0)
                model.Text = ModelWidth() < 92 && db.Model.StartsWith("qwen3.5:") ? "Qwen 3.5" : CompactModel(db.Model);
        }
        Lens.InvalidateVisual();
    }
}
