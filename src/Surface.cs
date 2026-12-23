using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
        UpdateMotion();
        Loaded += (_, _) => { Motion.Enter(Hero); Motion.Enter(Footer, 16); };
        Wallpaper.SizeChanged += (_, _) => { Lens.InvalidateVisual(); Footer.InvalidateVisual(); };
        Compose.SizeChanged += (_, _) => Lens.InvalidateVisual();
    }

    void UpdateMotion()
    {
        Motion.Reduced = db.ReducedMotion;
        MotionButton.Content = Motion.Enabled ? "Reduce motion" : db.ReducedMotion ? "Use system motion settings" : "Motion disabled by Windows";
        MotionButton.IsEnabled = Motion.Enabled || db.ReducedMotion;
        var drift = new TranslateTransform();
        Emblem.RenderTransform = drift;
        if (Motion.Enabled)
            drift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0,-5,TimeSpan.FromSeconds(3.8)) {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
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
        Emblem.Width = small ? 74 : ActualHeight < 700 ? 110 : 136;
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
