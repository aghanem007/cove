using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Cove;

// Draw the lens under its children so text and icons always render at native resolution.
public sealed class Glass : Border
{
    public static readonly DependencyProperty SceneProperty = DependencyProperty.Register(
        nameof(Scene), typeof(Image), typeof(Glass), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Image? Scene { get => (Image?)GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    Point? highlight;

    public Glass()
    {
        MouseMove += (_, e) =>
        {
            if (!Motion.Enabled) return;
            var p = e.GetPosition(this);
            if (highlight is Point old && (p-old).Length < 4) return;
            highlight = p;
            InvalidateVisual();
        };
        MouseLeave += (_, _) => { highlight = null; InvalidateVisual(); };
        IsKeyboardFocusWithinChanged += (_, _) => InvalidateVisual();
    }

    static Color Hex(string value) => (Color)ColorConverter.ConvertFromString(value);
    static LinearGradientBrush Vertical(params (double offset, string color)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(.5,0), EndPoint = new Point(.5,1) };
        foreach (var (offset, color) in stops) b.GradientStops.Add(new GradientStop(Hex(color),offset));
        b.Freeze();
        return b;
    }

    static readonly Brush Face = Vertical((0,"#55FFFFFF"),(.035,"#14FFFFFF"),(.25,"#07FFFFFF"),
        (.7,"#00000000"),(.92,"#0AFFE6CE"),(1,"#3EFFF1DB"));
    static readonly Brush Edge = Vertical((0,"#ECFFFFFF"),(.16,"#66F0F3FF"),(.55,"#408F9099"),
        (.85,"#64FFFFFF"),(1,"#D8FFE8CD"));
    static readonly Brush Shade = Vertical((0,"#330F1222"),(.5,"#20161014"),(1,"#35201B1B"));

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 8 || h < 8) return;
        var box = new Rect(1,1,w-2,h-2);
        var r = Math.Min(CornerRadius.TopLeft, Math.Min(w,h)/2-1);
        var shape = new RectangleGeometry(box,r,r);
        if (Scene is { Source: not null, ActualWidth: > 0, ActualHeight: > 0 } scene && IsVisible &&
            Window.GetWindow(this) == Window.GetWindow(scene))
        {
            // Sample concentric slices of the wallpaper. The offset increases near the lip.
            var origin = TranslatePoint(new Point(), scene);
            for (int i = 0; i < 6; i++)
            {
                double inset = i * 1.15, bend = Math.Pow(1 - i / 5d, 2) * 10;
                var area = box;
                area.Inflate(-inset,-inset);
                if (area.IsEmpty) break;
                var texture = new ImageBrush(scene.Source) {
                    Stretch = Stretch.Fill, Opacity = .85,
                    Viewbox = new Rect((origin.X+area.X-bend)/scene.ActualWidth,
                        (origin.Y+area.Y-bend)/scene.ActualHeight,
                        (area.Width+2*bend)/scene.ActualWidth, (area.Height+2*bend)/scene.ActualHeight)
                };
                dc.DrawRoundedRectangle(texture,null,area,Math.Max(0,r-inset),Math.Max(0,r-inset));
            }
        }
        dc.DrawGeometry(Background,null,shape);
        if (Scene != null)
        {
            for (int i = 1; i <= 5; i++)
            {
                double inset = i * 1.35;
                var layer = box;
                layer.Inflate(-inset,-inset);
                if (layer.IsEmpty) break;
                dc.DrawRoundedRectangle(null,new Pen(new SolidColorBrush(Color.FromArgb(
                    (byte)(28 / i),255,247,232)),1.5),layer,Math.Max(0,r-inset),Math.Max(0,r-inset));
            }
        }
        dc.DrawGeometry(Face,new Pen(Shade,2),shape);
        dc.PushClip(shape);
        void Glint(Point p, double width, double height, string color)
        {
            var brush = new RadialGradientBrush(Hex(color), Colors.Transparent);
            dc.DrawEllipse(brush,null,p,width,height);
        }
        Glint(new Point(r*.39,r*.22),r*1.45,r*.68,"#9DEAF1FF");
        Glint(new Point(w-r*.44,h-r*.24),r*1.8,r*.73,"#85FFD4A2");
        if (highlight is Point pointer && Motion.Enabled)
            Glint(new Point(pointer.X,pointer.Y<h/2?0:h),100,40,"#38E4EEFF");
        dc.Pop();
        dc.DrawGeometry(null,new Pen(Edge,1.1),shape);
        if (IsKeyboardFocusWithin)
            dc.DrawGeometry(null,new Pen((Brush)FindResource("CoveAccent"),.4),shape);
    }
}

static class Motion
{
    public static bool Reduced { get; set; }
    public static bool Enabled => SystemParameters.ClientAreaAnimation && !Reduced && !SystemParameters.HighContrast;
    public static DoubleAnimation Ease(double from, double to, int ms = 240) =>
        new(from,to,TimeSpan.FromMilliseconds(ms)) {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
    public static void Enter(FrameworkElement element, double distance = 10)
    {
        if (!Enabled) return;
        var move = new TranslateTransform();
        element.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.YProperty,Ease(distance,0,310));
        element.BeginAnimation(UIElement.OpacityProperty,Ease(0,1,180));
    }
}
