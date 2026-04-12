using System.Runtime.InteropServices;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;

namespace AcessoRemoto.App.Video;

// Encoder H.264 baseado em Media Foundation SinkWriter.
// Abordagem segmentada: cada segmento e um mp4 fragmentado curto (ex: 15 frames / 500ms).
// SinkWriter sempre comeca com keyframe, entao cada segmento e decodificavel
// standalone no outro lado via SourceReader — elimina a necessidade de implementar
// IMFByteStream custom ou parsear NAL units manualmente.
internal sealed class EncoderH264 : IDisposable
{
    public int Largura { get; }
    public int Altura { get; }
    public int Fps { get; }
    public int BitrateKbps { get; private set; }

    private readonly byte[] _nv12Buffer;
    private readonly int _nv12Size;

    private IMFSinkWriter? _sink;
    private int _streamIndex;
    private string? _tempFile;
    private long _pts;
    private int _framesNoSegmento;

    private static bool _mfStartupChamado;

    public EncoderH264(int largura, int altura, int fps, int bitrateKbps)
    {
        Largura = largura;
        Altura = altura;
        Fps = fps;
        BitrateKbps = bitrateKbps;
        _nv12Size = ConversorNv12.TamanhoNv12(largura, altura);
        _nv12Buffer = new byte[_nv12Size];

        if (!_mfStartupChamado)
        {
            MFStartup().CheckError();
            _mfStartupChamado = true;
        }
    }

    public void AjustarBitrate(int kbps)
    {
        BitrateKbps = Math.Clamp(kbps, 100, 50_000);
    }

    private void IniciarSegmento()
    {
        _tempFile = Path.Combine(Path.GetTempPath(), $"ar_enc_{Guid.NewGuid():N}.mp4");
        _pts = 0;
        _framesNoSegmento = 0;

        using var attrs = MFCreateAttributes(2);
        attrs.Set(SinkWriterAttributeKeys.ReadwriteEnableHardwareTransforms, true);
        attrs.Set(SinkWriterAttributeKeys.LowLatency, true);

        _sink = MFCreateSinkWriterFromURL(_tempFile, null, attrs);

        using var outType = MFCreateMediaType();
        outType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        outType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
        outType.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)(BitrateKbps * 1000));
        outType.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
        MFSetAttributeSize(outType, MediaTypeAttributeKeys.FrameSize, (uint)Largura, (uint)Altura).CheckError();
        MFSetAttributeRatio(outType, MediaTypeAttributeKeys.FrameRate, (uint)Fps, 1u).CheckError();
        MFSetAttributeRatio(outType, MediaTypeAttributeKeys.PixelAspectRatio, 1u, 1u).CheckError();
        _streamIndex = _sink.AddStream(outType);

        using var inType = MFCreateMediaType();
        inType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        inType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
        inType.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
        MFSetAttributeSize(inType, MediaTypeAttributeKeys.FrameSize, (uint)Largura, (uint)Altura).CheckError();
        MFSetAttributeRatio(inType, MediaTypeAttributeKeys.FrameRate, (uint)Fps, 1u).CheckError();
        MFSetAttributeRatio(inType, MediaTypeAttributeKeys.PixelAspectRatio, 1u, 1u).CheckError();
        _sink.SetInputMediaType(_streamIndex, inType, null);

        _sink.BeginWriting();
    }

    // Escreve um frame BGRA no segmento atual. Inicia segmento se necessario.
    public void EscreverFrameBgra(byte[] bgra)
    {
        if (_sink == null) IniciarSegmento();

        ConversorNv12.BgraParaNv12(bgra, Largura, Altura, _nv12Buffer);

        using var buf = MFCreateMemoryBuffer(_nv12Size);
        buf.Lock(out IntPtr dst, out _, out _);
        try
        {
            Marshal.Copy(_nv12Buffer, 0, dst, _nv12Size);
        }
        finally { buf.Unlock(); }
        buf.CurrentLength = _nv12Size;

        using var sample = MFCreateSample();
        sample.AddBuffer(buf);
        long frameDurHns = 10_000_000L / Fps;
        sample.SampleTime = _pts;
        sample.SampleDuration = frameDurHns;
        _sink!.WriteSample(_streamIndex, sample);

        _pts += frameDurHns;
        _framesNoSegmento++;
    }

    public int FramesNoSegmento => _framesNoSegmento;

    // Finaliza o segmento atual, retorna os bytes do mp4 e limpa o temp file.
    public byte[]? FinalizarSegmento()
    {
        if (_sink == null || _framesNoSegmento == 0) return null;
        try
        {
            _sink.Finalize();
        }
        catch { }
        _sink.Dispose();
        _sink = null;

        byte[]? bytes = null;
        try
        {
            if (_tempFile != null && File.Exists(_tempFile))
                bytes = File.ReadAllBytes(_tempFile);
        }
        catch { }
        finally
        {
            try { if (_tempFile != null) File.Delete(_tempFile); } catch { }
            _tempFile = null;
        }
        _framesNoSegmento = 0;
        _pts = 0;
        return bytes;
    }

    public void Dispose()
    {
        try { _sink?.Dispose(); } catch { }
        _sink = null;
        try { if (_tempFile != null && File.Exists(_tempFile)) File.Delete(_tempFile); } catch { }
    }
}
