using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace OpenA50.UI;

/// <summary>运行时画出来的图标，不使用原版程序里的品牌素材。</summary>
public static class AppIcon
{
    public static readonly Icon Tray = Draw(32);
    public static readonly BitmapSource Window = ToBitmapSource(Draw(64));

    /// <summary>存成 PNG（系统通知用）。</summary>
    public static void SavePng(string path, int size)
    {
        using var bmp = DrawBitmap(size);
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static Icon Draw(int size)
    {
        using var bmp = DrawBitmap(size);
        return Icon.FromHandle(bmp.GetHicon());
    }

    private static Bitmap DrawBitmap(int size)
    {
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            float pad = size * 0.06f, d = size - 2 * pad;
            using var bg = new SolidBrush(Color.FromArgb(255, 255, 106, 0));
            using (var path = RoundedRect(pad, pad, d, d, size * 0.22f)) g.FillPath(bg, path);
            // 简化的耳机轮廓
            using var pen = new Pen(Color.White, size * 0.09f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float m = size * 0.26f;
            g.DrawArc(pen, m, m, size - 2 * m, size - 2 * m, 180, 180);
            using var white = new SolidBrush(Color.White);
            float cupW = size * 0.15f, cupH = size * 0.26f, cupY = size * 0.48f;
            g.FillRectangle(white, m - cupW / 2, cupY, cupW, cupH);
            g.FillRectangle(white, size - m - cupW / 2, cupY, cupW, cupH);
        }
        return bmp;
    }

    private static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        p.AddArc(x, y, r * 2, r * 2, 180, 90);
        p.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
        p.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90);
        p.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static BitmapSource ToBitmapSource(Icon icon)
    {
        var src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, System.Windows.Int32Rect.Empty,
            BitmapSizeOptions.FromEmptyOptions());
        src.Freeze();
        return src;
    }
}
