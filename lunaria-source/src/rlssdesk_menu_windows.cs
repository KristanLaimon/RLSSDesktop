using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

internal static class SideswipeMenu {
    private delegate bool WindowVisitor(IntPtr window, IntPtr data);
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowVisitor visitor, IntPtr data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);

    private static int Main(string[] args) {
        int gamePid;
        if (args.Length != 1 || !int.TryParse(args[0], out gamePid) || gamePid <= 0) return 1;

        SetProcessDPIAware();
        try {
            var engine = OcrEngine.TryCreateFromLanguage(new Language("es-MX")) ??
                OcrEngine.TryCreateFromLanguage(new Language("en-US")) ?? OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) throw new InvalidOperationException("Windows OCR language unavailable");

            while (Console.ReadLine() != null) {
                Console.WriteLine(RecognizeHeader(gamePid, engine));
            }
            return 0;
        } catch (Exception error) {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static string RecognizeHeader(int gamePid, OcrEngine engine) {
        using (var header = CaptureHeader(gamePid)) {
            if (header == null) return "menu";

            var bounds = new Rectangle(0, 0, header.Width, header.Height);
            var pixels = new byte[header.Width * header.Height * 4];
            var locked = header.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(locked.Scan0, pixels, 0, pixels.Length); }
            finally { header.UnlockBits(locked); }

            using (var writer = new DataWriter()) {
                writer.WriteBytes(pixels);
                using (var bitmap = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8,
                    header.Width, header.Height, BitmapAlphaMode.Ignore)) {
                    var recognition = engine.RecognizeAsync(bitmap);
                    while (recognition.Status == AsyncStatus.Started) Thread.Sleep(10);
                    foreach (var line in recognition.GetResults().Lines) {
                        string title = Regex.Replace(line.Text.ToUpperInvariant(), @"^\W+", "");
                        switch (title) {
                            case "ROCKET PASS": case "SEASON PASS": case "PASE DE TEMPORADA":
                                return "season_pass";
                            case "TIENDA": case "TIENDA DE OBJETOS": case "ITEM SHOP": case "SHOP": case "STORE":
                                return "store";
                            case "GARAJE": case "GARAGE": case "CALCOMANÍAS": case "CALCOMANIAS": case "DECALS":
                            case "RUEDAS": case "WHEELS": case "ADORNOS": case "TOPPERS":
                            case "IMPULSOS": case "BOOST": case "BOOSTS": case "ANTENAS": case "ANTENNAS":
                            case "EXPLOSIONES DE GOL": case "GOAL EXPLOSIONS":
                                return "garage";
                        }
                    }
                }
            }
        }
        return "menu";
    }

    private static Bitmap CaptureHeader(int gamePid) {
        IntPtr window = IntPtr.Zero;
        int width = 0, height = 0;
        EnumWindows(delegate(IntPtr candidate, IntPtr ignored) {
            int owner;
            Rect rect;
            GetWindowThreadProcessId(candidate, out owner);
            if (owner != gamePid || !IsWindowVisible(candidate) || IsIconic(candidate) ||
                !GetClientRect(candidate, out rect) || rect.Right < 320 || rect.Bottom < 180)
                return true;
            window = candidate;
            width = rect.Right;
            height = rect.Bottom;
            return false;
        }, IntPtr.Zero);
        if (window == IntPtr.Zero) return null;

        using (var frame = new Bitmap(width, height)) {
            using (var graphics = Graphics.FromImage(frame)) {
                const uint ClientOnly = 1, RenderFullContent = 2;
                IntPtr dc = graphics.GetHdc();
                try { if (!PrintWindow(window, dc, ClientOnly | RenderFullContent)) return null; }
                finally { graphics.ReleaseHdc(dc); }
            }

            // Restrict OCR to the title and customization tabs in the upper-left corner.
            var title = new Rectangle(width * 3 / 100, 0, width * 30 / 100, height / 5);
            var header = new Bitmap(640, 640 * title.Height / title.Width);
            using (var graphics = Graphics.FromImage(header)) {
                graphics.DrawImage(frame, new Rectangle(0, 0, header.Width, header.Height), title, GraphicsUnit.Pixel);
            }
            return header;
        }
    }
}
