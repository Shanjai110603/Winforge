using System.Drawing;
using System.Runtime.InteropServices;

namespace WinForge.Core.Media;

[StructLayout(LayoutKind.Sequential)]
public struct Win32Point
{
    public int X;
    public int Y;
}

public record ScreenColorResult(
    int X,
    int Y,
    byte R,
    byte G,
    byte B,
    string Hex,
    string RgbString,
    string HslString,
    string CmykString)
{
    public string FormattedSummary => $"{Hex} | {RgbString} | {HslString}";
}

public interface IScreenColorPickerService
{
    ScreenColorResult SampleColorAtCursor();
    ScreenColorResult SampleColorAt(int x, int y);
}

public class ScreenColorPickerService : IScreenColorPickerService
{
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Win32Point lpPoint);

    public ScreenColorResult SampleColorAtCursor()
    {
        if (GetCursorPos(out var pt))
        {
            return SampleColorAt(pt.X, pt.Y);
        }

        return SampleColorAt(0, 0);
    }

    public ScreenColorResult SampleColorAt(int x, int y)
    {
        try
        {
            using var bmp = new Bitmap(1, 1);
            using var gfx = Graphics.FromImage(bmp);
            gfx.CopyFromScreen(x, y, 0, 0, new Size(1, 1));
            var color = bmp.GetPixel(0, 0);

            return ConvertColor(x, y, color.R, color.G, color.B);
        }
        catch
        {
            // Fallback
            return ConvertColor(x, y, 0, 0, 0);
        }
    }

    public static ScreenColorResult ConvertColor(int x, int y, byte r, byte g, byte b)
    {
        string hex = $"#{r:X2}{g:X2}{b:X2}";
        string rgbStr = $"rgb({r}, {g}, {b})";

        // Convert RGB to HSL
        double rf = r / 255.0;
        double gf = g / 255.0;
        double bf = b / 255.0;

        double max = Math.Max(rf, Math.Max(gf, bf));
        double min = Math.Min(rf, Math.Min(gf, bf));
        double delta = max - min;

        double h = 0;
        double s = 0;
        double l = (max + min) / 2.0;

        if (delta != 0)
        {
            s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);

            if (max == rf)
            {
                h = (gf - bf) / delta + (gf < bf ? 6 : 0);
            }
            else if (max == gf)
            {
                h = (bf - rf) / delta + 2;
            }
            else
            {
                h = (rf - gf) / delta + 4;
            }

            h /= 6;
        }

        int hue = (int)Math.Round(h * 360.0);
        int sat = (int)Math.Round(s * 100.0);
        int lig = (int)Math.Round(l * 100.0);
        string hslStr = $"hsl({hue}, {sat}%, {lig}%)";

        // Convert RGB to CMYK
        double k = 1.0 - Math.Max(rf, Math.Max(gf, bf));
        double c = k < 1.0 ? (1.0 - rf - k) / (1.0 - k) : 0;
        double m = k < 1.0 ? (1.0 - gf - k) / (1.0 - k) : 0;
        double yCol = k < 1.0 ? (1.0 - bf - k) / (1.0 - k) : 0;

        int cyan = (int)Math.Round(c * 100.0);
        int magenta = (int)Math.Round(m * 100.0);
        int yellow = (int)Math.Round(yCol * 100.0);
        int black = (int)Math.Round(k * 100.0);
        string cmykStr = $"cmyk({cyan}%, {magenta}%, {yellow}%, {black}%)";

        return new ScreenColorResult(
            X: x,
            Y: y,
            R: r,
            G: g,
            B: b,
            Hex: hex,
            RgbString: rgbStr,
            HslString: hslStr,
            CmykString: cmykStr);
    }
}
