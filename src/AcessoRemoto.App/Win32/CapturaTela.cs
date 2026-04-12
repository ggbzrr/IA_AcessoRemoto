using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AcessoRemoto.App.Win32;

/// <summary>
/// Captura de tela com compressão JPEG, escala configurável e detecção de delta (hash amostrado).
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

    private static int _hashAnterior;

    /// <summary>Reseta o hash de delta. Chamar no início de cada nova sessão de envio.</summary>
    public static void ResetarHash() => _hashAnterior = 0;

    /// <summary>
    /// Captura a tela principal com qualidade/escala configuráveis.
    /// Se <paramref name="usarDelta"/> for true, retorna null quando a tela não mudou desde a última chamada.
    /// </summary>
    public static (byte[] dados, int largura, int altura)? CapturarTelaJpegConfig(
        int qualidade, double escala, bool usarDelta)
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
                finally { g.ReleaseHdc(imgDC); }
            }
            finally { ReleaseDC(desktopWnd, desktopDC); }
        }

        if (usarDelta)
        {
            var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var lockBits = bitmap.LockBits(rect, ImageLockMode.ReadOnly, bitmap.PixelFormat);
            int hash = 17;
            try
            {
                unsafe
                {
                    byte* ptr = (byte*)lockBits.Scan0;
                    int totalBytes = lockBits.Stride * lockBits.Height;
                    for (int i = 0; i < totalBytes; i += 100)
                        hash = HashCode.Combine(hash, ptr[i]);
                }
            }
            finally { bitmap.UnlockBits(lockBits); }

            if (hash == _hashAnterior)
                return null;

            _hashAnterior = hash;
        }

        int novaLargura = Math.Max(1, (int)(bounds.Width * escala));
        int novaAltura = Math.Max(1, (int)(bounds.Height * escala));

        using var redimensionado = new Bitmap(bitmap, novaLargura, novaAltura);

        using var ms = new MemoryStream();
        var encoder = GetEncoder(ImageFormat.Jpeg);
        var encoderParams = new EncoderParameters(1);
        encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)qualidade);
        redimensionado.Save(ms, encoder!, encoderParams);

        return (ms.ToArray(), bounds.Width, bounds.Height);
    }

    /// <summary>Wrapper legado: mantém compatibilidade com chamadores que só passam qualidade.</summary>
    public static (byte[] dados, int largura, int altura) CapturarTelaJpeg(int qualidade = 40)
        => CapturarTelaJpegConfig(qualidade, 0.5, false)!.Value;

    private static ImageCodecInfo? GetEncoder(ImageFormat format)
    {
        return ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(c => c.FormatID == format.Guid);
    }
}
