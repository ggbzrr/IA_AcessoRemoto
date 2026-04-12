using System.Diagnostics;
using AcessoRemoto.App.Video;

// Smoke test round-trip EncoderH264 -> DecoderH264.

const int W = 1280, H = 720, FPS = 30, N = 15;
Console.WriteLine($"Round-trip H.264 {W}x{H}, {N} frames");

var sw = Stopwatch.StartNew();
byte[]? segmento;

using (var enc = new EncoderH264(W, H, FPS, 2000))
{
    var bgra = new byte[W * H * 4];
    for (int f = 0; f < N; f++)
    {
        PreencherBgra(bgra, W, H, f);
        enc.EscreverFrameBgra(bgra);
    }
    segmento = enc.FinalizarSegmento();
}

sw.Stop();
Console.WriteLine($"Encode: {sw.Elapsed.TotalSeconds:F2}s, segmento={segmento?.Length ?? 0} bytes");

if (segmento == null || segmento.Length == 0) { Console.WriteLine("FAIL encoder"); return 1; }

sw.Restart();
var dec = new DecoderH264();
var bitmaps = dec.Decodificar(segmento);
sw.Stop();

Console.WriteLine($"Decode: {sw.Elapsed.TotalSeconds:F2}s, {bitmaps.Count} frames ({dec.Largura}x{dec.Altura})");
if (bitmaps.Count == 0) { Console.WriteLine("FAIL decoder"); return 2; }

var p = bitmaps[^1].GetPixel(W / 2, H / 2);
Console.WriteLine($"Pixel central: R={p.R} G={p.G} B={p.B}");
foreach (var b in bitmaps) b.Dispose();
Console.WriteLine("OK round-trip");
return 0;

static void PreencherBgra(byte[] buf, int w, int h, int frame)
{
    int bias = (frame * 8) & 0xFF;
    for (int y = 0; y < h; y++)
    {
        int row = y * w * 4;
        for (int x = 0; x < w; x++)
        {
            int i = row + x * 4;
            buf[i + 0] = (byte)((x + bias) & 0xFF);
            buf[i + 1] = (byte)((y + bias) & 0xFF);
            buf[i + 2] = (byte)(((x + y) / 2 + bias) & 0xFF);
            buf[i + 3] = 255;
        }
    }
}
