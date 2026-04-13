using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using AcessoRemoto.Comum;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;

namespace AcessoRemoto.App.Video;

internal sealed class DecoderH264 : IDecoderVideo
{
    public int Largura { get; private set; }
    public int Altura { get; private set; }

    private static bool _mfStartupChamado;

    public DecoderH264()
    {
        if (!_mfStartupChamado)
        {
            MFStartup().CheckError();
            _mfStartupChamado = true;
        }
    }

    // Decodifica um segmento mp4 inteiro, retornando todos os frames.
    // Cada frame vem como Bitmap BGRA; o chamador assume ownership (Dispose).
    public List<Bitmap> Decodificar(byte[] segmentoMp4)
    {
        var resultado = new List<Bitmap>();
        if (segmentoMp4.Length == 0) return resultado;

        IMFSourceReader? reader = null;
        try
        {
            using var attrs = MFCreateAttributes(1);
            attrs.Set(SourceReaderAttributeKeys.EnableVideoProcessing, true);

            using var ms = new MemoryStream(segmentoMp4, writable: false);
            reader = MFCreateSourceReaderFromByteStream(ms, attrs);

            // Configura saida em RGB32 (BGRA no layout little-endian do Windows).
            using var outType = MFCreateMediaType();
            outType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            outType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
            reader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, outType);

            // Descobre tamanho real a partir do tipo atual.
            using (var curType = reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream))
            {
                MFGetAttributeSize(curType, MediaTypeAttributeKeys.FrameSize, out var wOut, out var hOut).CheckError();
                Largura = (int)wOut;
                Altura = (int)hOut;
            }

            reader.SetStreamSelection(SourceReaderIndex.FirstVideoStream, true);

            int stride = Largura * 4;

            while (true)
            {
                var sample = reader.ReadSample(
                    SourceReaderIndex.FirstVideoStream,
                    SourceReaderControlFlag.None,
                    out int streamIdx, out SourceReaderFlag flags, out long ts);

                if ((flags & SourceReaderFlag.EndOfStream) != 0) break;
                if (sample == null) continue;

                try
                {
                    using var buffer = sample.ConvertToContiguousBuffer();
                    buffer.Lock(out IntPtr src, out _, out int cur);
                    try
                    {
                        var bmp = new Bitmap(Largura, Altura, PixelFormat.Format32bppArgb);
                        var data = bmp.LockBits(
                            new Rectangle(0, 0, Largura, Altura),
                            ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                        try
                        {
                            // RGB32 do MF tem stride = width*4 (top-down). Copia linha a linha.
                            int dstStride = data.Stride;
                            unsafe
                            {
                                byte* s = (byte*)src;
                                byte* d = (byte*)data.Scan0;
                                for (int y = 0; y < Altura; y++)
                                {
                                    byte* sr = s + y * stride;
                                    byte* dr = d + y * dstStride;
                                    Buffer.MemoryCopy(sr, dr, dstStride, stride);
                                    // MF RGB32 deixa byte de alpha zerado — forca 0xFF pra render em PictureBox.
                                    for (int x = 3; x < stride; x += 4) dr[x] = 255;
                                }
                            }
                        }
                        finally { bmp.UnlockBits(data); }
                        resultado.Add(bmp);
                    }
                    finally { buffer.Unlock(); }
                }
                finally { sample.Dispose(); }
            }
        }
        catch
        {
            // Segmento corrompido — devolve o que tiver decodificado.
        }
        finally
        {
            reader?.Dispose();
        }
        return resultado;
    }

    public List<byte[]> DecodificarBytes(byte[] segmento)
    {
        var bitmaps = Decodificar(segmento);
        var lista = new List<byte[]>(bitmaps.Count);
        foreach (var bmp in bitmaps)
        {
            try
            {
                var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var bytes = new byte[bmp.Width * bmp.Height * 4];
                    Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                    lista.Add(bytes);
                }
                finally { bmp.UnlockBits(data); }
            }
            finally { bmp.Dispose(); }
        }
        return lista;
    }

    public void Dispose() { }
}
