namespace AcessoRemoto.Comum;

/// <summary>
/// Contrato para decoders de vídeo H.264 segmentado.
/// Implementações: DecoderH264 (Windows/Media Foundation) e DecoderH264Android (Android/MediaCodec).
/// Retorna frames como BGRA raw (stride = largura*4) para portabilidade entre plataformas.
/// </summary>
public interface IDecoderVideo : IDisposable
{
    int Largura { get; }
    int Altura { get; }

    /// <summary>
    /// Decodifica um segmento mp4 fragmentado. Retorna 0..N frames BGRA.
    /// </summary>
    List<byte[]> DecodificarBytes(byte[] segmento);
}
