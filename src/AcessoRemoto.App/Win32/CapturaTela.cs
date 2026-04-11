using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AcessoRemoto.App.Win32;

/// <summary>
/// Responsavel por capturar a tela e comprimir como JPEG.
/// </summary>
public static class CapturaTela
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
        IntPtr hdcSrc, int xSrc, int ySrc, int rop);

    private const int SRCCOPY = 0x00CC0020;

    /// <summary>
    /// Captura a tela principal e retorna como bytes JPEG.
    /// </summary>
    public static (byte[] dados, int largura, int altura) CapturarTelaJpeg(int qualidade = 40)
    {
        var bounds = Screen.PrimaryScreen!.Bounds;

        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            var desktopWnd = GetDesktopWindow();
            var desktopDC = GetWindowDC(desktopWnd);

            try
            {
                var imgDC = g.GetHdc();
                try
                {
                    BitBlt(imgDC, 0, 0, bounds.Width, bounds.Height, desktopDC, 0, 0, SRCCOPY);
                }
                finally
                {
                    g.ReleaseHdc(imgDC);
                }
            }
            finally
            {
                ReleaseDC(desktopWnd, desktopDC);
            }
        }

        // Redimensionar para reduzir banda
        int novaLargura = bounds.Width / 2;
        int novaAltura = bounds.Height / 2;

        using var redimensionado = new Bitmap(bitmap, novaLargura, novaAltura);

        using var ms = new MemoryStream();
        var encoder = GetEncoder(ImageFormat.Jpeg);
        var encoderParams = new EncoderParameters(1);
        encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)qualidade);
        redimensionado.Save(ms, encoder!, encoderParams);

        return (ms.ToArray(), bounds.Width, bounds.Height);
    }

    private static ImageCodecInfo? GetEncoder(ImageFormat format)
    {
        return ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(c => c.FormatID == format.Guid);
    }
}
