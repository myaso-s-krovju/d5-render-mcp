using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static partial class Program
{
    private static object ReadAssetLibraryImage(RenderWindow window)
    {
        var library = FindAssetLibrary(window) ?? throw new InvalidOperationException("Open the D5 Assets library first.");
        var handle = new nint(library.Current.NativeWindowHandle);
        var bounds = library.Current.BoundingRectangle;
        var guard = new[] { 0.02, 0.25, 0.50, 0.75, 0.98 };
        bool IsVisible() => ForegroundInput.IsForeground(handle) && guard.All(y => guard.All(x =>
            ForegroundInput.HasViewAt(handle, handle, window.Pid, new Point(bounds.Left + bounds.Width * x, bounds.Top + bounds.Height * y))));
        if (bounds.IsEmpty || bounds.Width > 4096 || bounds.Height > 4096 || !IsVisible())
        {
            throw new InvalidOperationException("Bring the complete D5 Assets window into view before capturing it.");
        }
        var image = CapturePreview((int)bounds.Left + 2, (int)bounds.Top + 2, (int)bounds.Width - 4, (int)bounds.Height - 4);
        if (!IsVisible() || library.Current.BoundingRectangle != bounds)
        {
            throw new InvalidOperationException("The D5 Assets window moved during capture.");
        }
        return new { window = WindowInfo(window), preview_width = image.PixelWidth, preview_height = image.PixelHeight, preview_png = EncodePng(image) };
    }

    private static object ReadViewportImage(RenderWindow window)
    {
        var scene = ReadScenes(window);
        var viewport = ReadStable(() => FindPlacementViewport(window));
        var editor = InputHandle(window);
        if (!ForegroundInput.ShowEditor(editor, viewport.Handle))
        {
            throw new InvalidOperationException("Bring the D5 editor to the foreground before capturing its view.");
        }

        var bounds = viewport.Bounds;
        var library = FindAssetLibrary(window);
        if (library is not null)
        {
            var overlap = Rect.Intersect(bounds, library.Current.BoundingRectangle);
            if (!overlap.IsEmpty)
            {
                var candidates = new[]
                {
                    new Rect(bounds.Left, bounds.Top, overlap.Left - bounds.Left, bounds.Height),
                    new Rect(overlap.Right, bounds.Top, bounds.Right - overlap.Right, bounds.Height),
                    new Rect(bounds.Left, bounds.Top, bounds.Width, overlap.Top - bounds.Top),
                    new Rect(bounds.Left, overlap.Bottom, bounds.Width, bounds.Bottom - overlap.Bottom),
                };
                bounds = candidates.MaxBy(rect => rect.Width * rect.Height);
            }
        }
        int left = (int)Math.Ceiling(bounds.Left) + 2;
        int top = (int)Math.Ceiling(bounds.Top) + 2;
        int width = (int)Math.Floor(bounds.Right) - left - 2;
        int height = (int)Math.Floor(bounds.Bottom) - top - 2;
        if (width < 240 || height < 180 || width > 8192 || height > 8192)
        {
            throw new InvalidOperationException("The D5 visible viewport has an unsupported size. Clear overlapping windows and resize it.");
        }
        var guard = new[] { 0.02, 0.25, 0.50, 0.75, 0.98 };
        bool ViewVisible() => ForegroundInput.ShowEditor(editor, viewport.Handle) && guard.All(y => guard.All(x =>
            ForegroundInput.HasViewAt(editor, viewport.Handle, window.Pid, new Point(left + width * x, top + height * y))));
        if (!ViewVisible())
        {
            throw new InvalidOperationException("A window covers the D5 viewport. Clear the view and retry.");
        }
        var image = CapturePreview(left, top, width, height);
        var after = ReadScenes(window);
        if (scene.ProjectTitle != after.ProjectTitle || scene.ActiveScene != after.ActiveScene
            || ReadStable(() => FindPlacementViewport(window)).Id != viewport.Id || !ViewVisible())
        {
            throw new InvalidOperationException("The D5 scene or window changed during capture. Read a fresh view.");
        }

        var relative = new { x = (left - viewport.Bounds.Left) / viewport.Bounds.Width,
            y = (top - viewport.Bounds.Top) / viewport.Bounds.Height,
            width = width / viewport.Bounds.Width, height = height / viewport.Bounds.Height };
        return new { window = WindowInfo(window), project_title = scene.ProjectTitle, active_scene = scene.ActiveScene,
            viewport_id = viewport.Id, preview_width = image.PixelWidth, preview_height = image.PixelHeight,
            preview_region_in_viewport = relative, preview_png = EncodePng(image) };
    }

    private static BitmapSource CapturePreview(int x, int y, int width, int height)
    {
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        nint previous = 0;
        try
        {
            if (screen == 0 || memory == 0 || bitmap == 0)
            {
                throw new InvalidOperationException("Windows could not allocate a bitmap for the D5 preview.");
            }
            previous = SelectObject(memory, bitmap);
            if (previous == 0 || previous == new nint(-1) || !BitBlt(memory, 0, 0, width, height, screen, x, y, 0x00CC0020))
            {
                throw new InvalidOperationException("Windows did not return pixels from the D5 viewport.");
            }
            var captured = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            double scale = Math.Min(1, Math.Min(1280.0 / width, 900.0 / height));
            var scaled = new TransformedBitmap(captured, new ScaleTransform(scale, scale));
            var preview = new FormatConvertedBitmap(scaled, PixelFormats.Bgr32, null, 0);
            var pixels = new byte[preview.PixelWidth * preview.PixelHeight * 4];
            preview.CopyPixels(pixels, preview.PixelWidth * 4, 0);
            if (!pixels.Where((_, index) => index % 4 != 3).Any(channel => channel > 8))
            {
                throw new InvalidOperationException("The captured D5 frame is black. Wait for the viewport to finish drawing.");
            }
            return BitmapSource.Create(preview.PixelWidth, preview.PixelHeight, 96, 96, PixelFormats.Bgr32, null,
                pixels, preview.PixelWidth * 4);
        }
        finally
        {
            if (previous != 0 && previous != new nint(-1)) SelectObject(memory, previous);
            if (bitmap != 0) DeleteObject(bitmap);
            if (memory != 0) DeleteDC(memory);
            if (screen != 0) ReleaseDC(0, screen);
        }
    }

    private static string EncodePng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return Convert.ToBase64String(buffer.ToArray());
    }

    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint target, int x, int y, int width, int height,
        nint source, int sourceX, int sourceY, uint operation);
}
