using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Island;

internal readonly record struct SnapGrid(ScreenRectangle Area, int Step, int TopInset, int SideInset)
{
    public int CenterX => Area.Left + Area.Width / 2;
    public int FirstY => Area.Top + TopInset;

    public ScreenPoint Clamp(ScreenPoint point, int halfWidth, int height)
    {
        int xMin = Area.Left + halfWidth + SideInset;
        int xMax = Area.Right - halfWidth - SideInset;
        int yMax = Area.Bottom - height - SideInset;
        return new ScreenPoint(
            xMax < xMin ? CenterX : Math.Clamp(point.X, xMin, xMax),
            Math.Clamp(point.Y, FirstY, Math.Max(FirstY, yMax)));
    }

    public ScreenPoint Nearest(ScreenPoint point, int halfWidth, int height)
    {
        int x = CenterX + Step * (int)Math.Round((double)(point.X - CenterX) / Step);
        int y = FirstY + Step * (int)Math.Round((double)(point.Y - FirstY) / Step);
        return Clamp(new ScreenPoint(x, y), halfWidth, height);
    }
}

internal sealed class SnapGridWindow : Window
{
    private readonly GridSurface surface = new();
    private IntPtr handle;
    private ScreenRectangle? displayedArea;

    // The drag grid is a visual overlay on the main island window.
    protected override AutomationPeer? OnCreateAutomationPeer() => null;

    public SnapGridWindow(bool topmost)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = topmost;
        Width = Height = 1;
        Content = surface;
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            DesktopPlacement.ConfigureToolWindow(handle, clickThrough: true);
        };
    }

    public void Update(IntPtr island, SnapGrid grid, ScreenPoint target, int width, int height, bool showTarget,
        int roundness, double fadeInMilliseconds, bool compact)
    {
        if (!IsVisible)
        {
            if (fadeInMilliseconds > 0)
                BeginAnimation(OpacityProperty, IslandMotion.Ease(0, 1, TimeSpan.FromMilliseconds(fadeInMilliseconds)));
            Show();
        }
        const int previewPadding = 8;
        int left = target.X - width / 2;
        var area = compact ? new ScreenRectangle
        {
            Left = left - previewPadding,
            Top = target.Y - previewPadding,
            Right = left + width + previewPadding,
            Bottom = target.Y + height + previewPadding
        } : grid.Area;
        if (!displayedArea.Equals(area))
        {
            DesktopPlacement.PlaceOverlay(handle, island, area);
            displayedArea = area;
        }
        IslandMotion.ApplyRenderMode(handle, compact);
        surface.Update(grid, target, width, height, showTarget, roundness, compact);
    }

    public void FadeOut(double milliseconds)
    {
        double start = Opacity;
        Opacity = 0;
        BeginAnimation(OpacityProperty, IslandMotion.Ease(start, 0, TimeSpan.FromMilliseconds(milliseconds)));
    }

    private sealed class GridSurface : FrameworkElement
    {
        private static readonly Brush Dots = new SolidColorBrush(Color.FromArgb(130, 255, 255, 255));
        private static readonly Brush Tint = new SolidColorBrush(Color.FromArgb(46, 0, 0, 0));
        private static readonly Brush TargetFill = new SolidColorBrush(Color.FromArgb(37, 255, 255, 255));
        private static readonly Pen Guides = new(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1);
        private static readonly Pen TargetOutline = new(Brushes.White, 1);

        private SnapGrid grid;
        private ScreenPoint target;
        private int width;
        private int height;
        private bool showTarget;
        private bool compact;
        private int roundness;
        private (SnapGrid Grid, int Height, DpiScale Dpi, Size Size)? backdropKey;
        private DrawingGroup? backdrop;

        public void Update(SnapGrid next, ScreenPoint point, int capsuleWidth, int capsuleHeight, bool targetVisible,
            int cornerRoundness, bool compactPreview)
        {
            if (grid == next && target == point && width == capsuleWidth && height == capsuleHeight &&
                showTarget == targetVisible && roundness == cornerRoundness && compact == compactPreview)
                return;
            grid = next;
            target = point;
            width = capsuleWidth;
            height = capsuleHeight;
            showTarget = targetVisible;
            roundness = cornerRoundness;
            compact = compactPreview;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (grid.Step == 0)
                return;

            var dpi = VisualTreeHelper.GetDpi(this);
            double step = grid.Step / dpi.DpiScaleX;
            double centerX = (grid.CenterX - grid.Area.Left) / dpi.DpiScaleX;
            double firstY = grid.TopInset / dpi.DpiScaleY;
            double x = (target.X - grid.Area.Left) / dpi.DpiScaleX;
            double y = (target.Y - grid.Area.Top) / dpi.DpiScaleY;
            double w = width / dpi.DpiScaleX;
            double h = height / dpi.DpiScaleY;
            if (compact)
            {
                DrawTarget(drawingContext, (ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
                return;
            }
            var key = (grid, height, dpi, RenderSize);
            if (backdrop is null || !key.Equals(backdropKey))
            {
                backdropKey = key;
                backdrop = new DrawingGroup();
                using (var background = backdrop.Open())
                {
                    background.DrawRectangle(Tint, null, new Rect(RenderSize));
                    for (double row = firstY; row < ActualHeight; row += step)
                        for (double column = centerX % step; column < ActualWidth; column += step)
                            background.DrawEllipse(Dots, null, new Point(column, row + h / 2), 1.15, 1.15);
                }
                backdrop.Freeze();
            }
            drawingContext.DrawDrawing(backdrop);

            if (!showTarget)
                return;

            drawingContext.DrawLine(Guides, new Point(x, 0), new Point(x, ActualHeight));
            drawingContext.DrawLine(Guides, new Point(0, y + h / 2), new Point(ActualWidth, y + h / 2));
            DrawTarget(drawingContext, x - w / 2, y, w, h);
        }

        private void DrawTarget(DrawingContext drawingContext, double x, double y, double width, double height)
        {
            double radius = height / 2 * roundness / 100 + 4;
            drawingContext.DrawRoundedRectangle(TargetFill, TargetOutline,
                new Rect(x - 4, y - 4, width + 8, height + 8), radius, radius);
        }
    }
}
