using System.Diagnostics;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;

// Passo 0 da Fase 3.5 — spike isolado.
//
// Valida cadeia Media Foundation + Vortice + H.264 SinkWriter alimentando
// um padrao procedural em NV12. Se out.mp4 tocar no VLC, o stack MF esta OK.
//
// Nota sobre DXGI Desktop Duplication (parte B do spike): a maquina de dev
// e um notebook Optimus (NVIDIA GTX 1650 + Intel Xe) em modo muxless — o
// adapter NVIDIA expoe "output fake" sem DDA real e a Intel nao enumera
// outputs via IDXGIFactory1. Validacao de DDA fica para a maquina alvo.

const int DurationSeconds = 5;
const int Fps = 30;
const int Width = 1280;
const int Height = 720;
const int BitrateKbps = 4000;
const string OutputFile = "out.mp4";

Console.WriteLine("== MF SinkWriter spike (padrao procedural NV12) ==");
Console.WriteLine($"Output: {Width}x{Height} @ {Fps}fps, {BitrateKbps}kbps, {DurationSeconds}s");

MFStartup().CheckError();
try
{
    using var attributes = MFCreateAttributes(2);
    attributes.Set(SinkWriterAttributeKeys.ReadwriteEnableHardwareTransforms, true);
    attributes.Set(SinkWriterAttributeKeys.LowLatency, true);

    using var sinkWriter = MFCreateSinkWriterFromURL(OutputFile, null, attributes);

    // Output: H.264 baseline
    using var outType = MFCreateMediaType();
    outType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
    outType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
    outType.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)(BitrateKbps * 1000));
    outType.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
    MFSetAttributeSize(outType, MediaTypeAttributeKeys.FrameSize, (uint)Width, (uint)Height).CheckError();
    MFSetAttributeRatio(outType, MediaTypeAttributeKeys.FrameRate, (uint)Fps, 1u).CheckError();
    MFSetAttributeRatio(outType, MediaTypeAttributeKeys.PixelAspectRatio, 1u, 1u).CheckError();
    int streamIndex = sinkWriter.AddStream(outType);

    // Input: NV12 (formato nativo do encoder H.264 via MF)
    using var inType = MFCreateMediaType();
    inType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
    inType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
    inType.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
    MFSetAttributeSize(inType, MediaTypeAttributeKeys.FrameSize, (uint)Width, (uint)Height).CheckError();
    MFSetAttributeRatio(inType, MediaTypeAttributeKeys.FrameRate, (uint)Fps, 1u).CheckError();
    MFSetAttributeRatio(inType, MediaTypeAttributeKeys.PixelAspectRatio, 1u, 1u).CheckError();
    sinkWriter.SetInputMediaType(streamIndex, inType, null);

    sinkWriter.BeginWriting();

    int totalFrames = DurationSeconds * Fps;
    long frameDurationHns = 10_000_000L / Fps;
    long pts = 0;
    int bufSize = Width * Height * 3 / 2;
    var pixels = new byte[bufSize];
    var sw = Stopwatch.StartNew();

    for (int frame = 0; frame < totalFrames; frame++)
    {
        PreencherPadraoNv12(pixels, Width, Height, frame);

        using var mfBuffer = MFCreateMemoryBuffer(bufSize);
        mfBuffer.Lock(out IntPtr destPtr, out _, out _);
        try
        {
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, destPtr, bufSize);
        }
        finally
        {
            mfBuffer.Unlock();
        }
        mfBuffer.CurrentLength = bufSize;

        using var sample = MFCreateSample();
        sample.AddBuffer(mfBuffer);
        sample.SampleTime = pts;
        sample.SampleDuration = frameDurationHns;
        sinkWriter.WriteSample(streamIndex, sample);

        pts += frameDurationHns;
        if ((frame + 1) % Fps == 0)
            Console.WriteLine($"  {frame + 1}/{totalFrames} frames ({sw.Elapsed.TotalSeconds:F1}s)");
    }

    sinkWriter.Finalize();

    var info = new FileInfo(OutputFile);
    Console.WriteLine();
    Console.WriteLine($"OK! {info.FullName}");
    Console.WriteLine($"Tamanho: {info.Length / 1024.0:F1} KB  ({info.Length * 8.0 / 1000.0 / DurationSeconds:F0} kbps real)");
    Console.WriteLine($"Tempo encode: {sw.Elapsed.TotalSeconds:F2}s");
    Console.WriteLine();
    Console.WriteLine("Abra out.mp4 no VLC. Se tocar um gradiente animado, o stack MF esta OK.");
}
finally
{
    MFShutdown().CheckError();
}

static void PreencherPadraoNv12(byte[] buf, int w, int h, int frame)
{
    byte bias = (byte)((frame * 4) & 0xFF);

    // Y plane (w*h): luma gradient animado
    int yi = 0;
    for (int y = 0; y < h; y++)
    {
        int rowBase = (y * 255 / h + bias) & 0xFF;
        for (int x = 0; x < w; x++)
        {
            int col = (x * 255 / w) & 0xFF;
            buf[yi++] = (byte)((rowBase + col) >> 1);
        }
    }

    // UV plane intercalado (subsampled 2x2)
    int uvi = w * h;
    int hw = w / 2;
    int hh = h / 2;
    for (int y = 0; y < hh; y++)
    {
        for (int x = 0; x < hw; x++)
        {
            buf[uvi++] = (byte)((x * 255 / hw + bias) & 0xFF);
            buf[uvi++] = (byte)((y * 255 / hh + (bias >> 1)) & 0xFF);
        }
    }
}
