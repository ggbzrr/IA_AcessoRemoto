namespace AcessoRemoto.App.Video;

// Converte BGRA (4 bytes por pixel) -> NV12 (plano Y full + plano UV intercalado 2x2 subsampled).
// Formula BT.601 limited range. CPU puro e unsafe. Nao e zero-copy mas compila sempre.
internal static unsafe class ConversorNv12
{
    public static int TamanhoNv12(int w, int h) => w * h * 3 / 2;

    public static void BgraParaNv12(byte[] bgra, int width, int height, byte[] nv12)
    {
        // BGRA stride = width*4, height linhas. NV12: Y = width*height, UV = width*height/2.
        int ySize = width * height;

        fixed (byte* pSrc0 = bgra)
        fixed (byte* pDst0 = nv12)
        {
            byte* pY = pDst0;
            byte* pUV = pDst0 + ySize;

            for (int y = 0; y < height; y++)
            {
                byte* srcRow = pSrc0 + y * width * 4;
                byte* yRow = pY + y * width;
                for (int x = 0; x < width; x++)
                {
                    byte b = srcRow[x * 4 + 0];
                    byte g = srcRow[x * 4 + 1];
                    byte r = srcRow[x * 4 + 2];
                    // Y = 0.257R + 0.504G + 0.098B + 16
                    int yv = ((66 * r + 129 * g + 25 * b + 128) >> 8) + 16;
                    yRow[x] = (byte)(yv < 0 ? 0 : yv > 255 ? 255 : yv);
                }
            }

            // UV plane: 2x2 subsampled, interleaved U,V
            int halfW = width / 2;
            int halfH = height / 2;
            for (int uy = 0; uy < halfH; uy++)
            {
                byte* srcRow = pSrc0 + (uy * 2) * width * 4;
                byte* uvRow = pUV + uy * width;
                for (int ux = 0; ux < halfW; ux++)
                {
                    int sx = ux * 2 * 4;
                    byte b = srcRow[sx + 0];
                    byte g = srcRow[sx + 1];
                    byte r = srcRow[sx + 2];
                    // U = -0.148R - 0.291G + 0.439B + 128
                    int u = ((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128;
                    // V = 0.439R - 0.368G - 0.071B + 128
                    int v = ((112 * r - 94 * g - 18 * b + 128) >> 8) + 128;
                    uvRow[ux * 2 + 0] = (byte)(u < 0 ? 0 : u > 255 ? 255 : u);
                    uvRow[ux * 2 + 1] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
                }
            }
        }
    }

    public static void Nv12ParaBgra(byte[] nv12, int width, int height, byte[] bgra)
    {
        int ySize = width * height;
        int halfW = width / 2;

        fixed (byte* pSrc0 = nv12)
        fixed (byte* pDst0 = bgra)
        {
            byte* pY = pSrc0;
            byte* pUV = pSrc0 + ySize;

            for (int y = 0; y < height; y++)
            {
                byte* yRow = pY + y * width;
                byte* uvRow = pUV + (y / 2) * width;
                byte* dstRow = pDst0 + y * width * 4;
                for (int x = 0; x < width; x++)
                {
                    int Y = yRow[x] - 16;
                    int U = uvRow[(x / 2) * 2 + 0] - 128;
                    int V = uvRow[(x / 2) * 2 + 1] - 128;
                    if (Y < 0) Y = 0;

                    int c = 298 * Y;
                    int r = (c + 409 * V + 128) >> 8;
                    int g = (c - 100 * U - 208 * V + 128) >> 8;
                    int b = (c + 516 * U + 128) >> 8;

                    dstRow[x * 4 + 0] = (byte)(b < 0 ? 0 : b > 255 ? 255 : b);
                    dstRow[x * 4 + 1] = (byte)(g < 0 ? 0 : g > 255 ? 255 : g);
                    dstRow[x * 4 + 2] = (byte)(r < 0 ? 0 : r > 255 ? 255 : r);
                    dstRow[x * 4 + 3] = 255;
                }
            }
        }
    }
}
