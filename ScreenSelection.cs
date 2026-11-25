using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Island;

internal sealed class ScreenSelection : Window
{
    private readonly BitmapSource screenshot;
    private readonly Canvas overlay = new();
    private readonly Rectangle outline = new()
    {
        Stroke = Brushes.White, StrokeThickness = 1.5, Fill = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
        Visibility = Visibility.Collapsed
    };
    private readonly bool pickColor;
    private Point? start;
    public BitmapSource? Selection { get; private set; }
    public string? HexColor { get; private set; }

    public ScreenSelection(ScreenRectangle bounds, bool pickColor)
    {
        this.pickColor = pickColor;
        screenshot = Capture(bounds);
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Black;
        Topmost = true;
        Cursor = Cursors.Cross;
        Width = 300;
        Height = 200;
        Content = new Grid
        {
            Children = { new Image { Source = screenshot, Stretch = Stretch.Fill }, overlay }
        };
        overlay.Children.Add(outline);
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            DesktopPlacement.ConfigureToolWindow(handle, activate: true);
            DesktopPlacement.PlaceOverlay(handle, new IntPtr(-1), bounds);
        };
        Loaded += (_, _) => DesktopPlacement.PlaceOverlay(new WindowInteropHelper(this).Handle, new IntPtr(-1), bounds);
        KeyDown += (_, args) => { if (args.Key == Key.Escape) DialogResult = false; };
        MouseLeftButtonDown += BeginSelection;
        MouseMove += ResizeSelection;
        MouseLeftButtonUp += CompleteSelection;
    }

    private void BeginSelection(object sender, MouseButtonEventArgs e)
    {
        Point p = e.GetPosition(overlay);
        if (!pickColor)
        {
            start = p;
            CaptureMouse();
            outline.Visibility = Visibility.Visible;
            DrawOutline(new Rect(p, p));
            return;
        }

        int x = PixelX(p.X), y = PixelY(p.Y);
        byte[] pixel = new byte[4];
        var rgb = new FormatConvertedBitmap(screenshot, PixelFormats.Bgra32, null, 0);
        rgb.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        HexColor = $"#{pixel[2]:X2}{pixel[1]:X2}{pixel[0]:X2}";
        DialogResult = true;
    }

    private void ResizeSelection(object sender, MouseEventArgs e)
    {
        if (start is { } p)
            DrawOutline(new Rect(p, e.GetPosition(overlay)));
    }

    private void DrawOutline(Rect rect)
    {
        Canvas.SetLeft(outline, rect.Left);
        Canvas.SetTop(outline, rect.Top);
        outline.Width = rect.Width;
        outline.Height = rect.Height;
    }

    private void CompleteSelection(object sender, MouseButtonEventArgs e)
    {
        if (start is not { } p)
            return;
        ReleaseMouseCapture();
        start = null;
        var rect = new Rect(p, e.GetPosition(overlay));
        int x = PixelX(rect.Left), y = PixelY(rect.Top);
        int width = PixelX(rect.Right) - x + 1, height = PixelY(rect.Bottom) - y + 1;
        if (width < 4 || height < 4)
        {
            DialogResult = false;
            return;
        }
        Selection = new CroppedBitmap(screenshot, new Int32Rect(x, y, width, height));
        DialogResult = true;
    }

    private int PixelX(double value) => Math.Clamp((int)(value * screenshot.PixelWidth / overlay.ActualWidth), 0, screenshot.PixelWidth - 1);
    private int PixelY(double value) => Math.Clamp((int)(value * screenshot.PixelHeight / overlay.ActualHeight), 0, screenshot.PixelHeight - 1);

    private static BitmapSource Capture(ScreenRectangle bounds)
    {
        IntPtr desktop = GetDC(IntPtr.Zero);
        IntPtr memory = CreateCompatibleDC(desktop);
        IntPtr bitmap = CreateCompatibleBitmap(desktop, bounds.Width, bounds.Height);
        IntPtr previous = SelectObject(memory, bitmap);
        try
        {
            if (bitmap == IntPtr.Zero || !BitBlt(memory, 0, 0, bounds.Width, bounds.Height, desktop, bounds.Left, bounds.Top, 0x40CC0020))
                throw new InvalidOperationException("Не удалось получить изображение экрана.");
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally
        {
            SelectObject(memory, previous);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, desktop);
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height,
        IntPtr source, int sourceX, int sourceY, uint operation);
}
