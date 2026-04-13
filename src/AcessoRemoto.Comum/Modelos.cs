namespace AcessoRemoto.Comum;

/// <summary>
/// Dados de evento de mouse enviados pelo suporte.
/// </summary>
public class DadosMouse
{
    /// <summary>Posição X relativa (0.0 a 1.0)</summary>
    public double X { get; set; }

    /// <summary>Posição Y relativa (0.0 a 1.0)</summary>
    public double Y { get; set; }

    /// <summary>Tipo do evento: Move, LeftDown, LeftUp, RightDown, RightUp, MiddleDown, MiddleUp, Scroll</summary>
    public string Evento { get; set; } = "Move";

    /// <summary>Delta do scroll (positivo = cima, negativo = baixo)</summary>
    public int ScrollDelta { get; set; }
}

/// <summary>
/// Dados de evento de teclado enviados pelo suporte.
/// </summary>
public class DadosTeclado
{
    /// <summary>Código da tecla (Keys enum value)</summary>
    public int CodigoTecla { get; set; }

    /// <summary>true = tecla pressionada, false = tecla liberada</summary>
    public bool Pressionada { get; set; }
}

public static class Configuracao
{
    public const int PortaPadrao = 7890;
    public const int HeartbeatIntervalMs = 5000;
    public const int TimeoutConexaoMs = 15000;

    // Fase 3.5 — H.264
    public const int VersaoProtocoloVideo = 1;
    public const int FpsPadrao = 30;
    public const int BitrateSeedKbps = 500;
    public const int BitrateMaxPadraoKbps = 5000;

    // Transferência de arquivos
    public const int ArquivoTamanhoChunk = 64 * 1024;
    public const long ArquivoTamanhoMaximo = 5L * 1024 * 1024 * 1024;
    public const int ArquivoChunksEmVoo = 16;

    // Reconexão
    public const int ReconexaoGracePeriodoMs = 120_000;
}

// ===== Chat =====
public class DadosChat
{
    public string Remetente { get; set; } = "";
    public string Texto { get; set; } = "";
    public DateTime HoraUtc { get; set; } = DateTime.UtcNow;
}

// ===== Clipboard =====
public class DadosClipboard
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Conteudo { get; set; } = "";
}

// ===== Arquivos =====
public class DadosArquivoInicio
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Nome { get; set; } = "";
    public long Tamanho { get; set; }
    public string HashSha256 { get; set; } = "";
    public int TotalChunks { get; set; }
}

public class DadosArquivoChunk
{
    public string Id { get; set; } = "";
    public int Indice { get; set; }
    public byte[] Dados { get; set; } = Array.Empty<byte>();
}

public class DadosArquivoFim
{
    public string Id { get; set; } = "";
    public bool Sucesso { get; set; }
    public string? Erro { get; set; }
}

public class DadosArquivoCancelar
{
    public string Id { get; set; } = "";
}

public class SolicitacaoDiretorio
{
    public string Caminho { get; set; } = "";
}

public class ItemDiretorio
{
    public string Nome { get; set; } = "";
    public long Tamanho { get; set; }
    public bool EhPasta { get; set; }
    public DateTime DataModificacaoUtc { get; set; }
}

public class RespostaDiretorio
{
    public string Caminho { get; set; } = "";
    public List<ItemDiretorio> Itens { get; set; } = new();
    public string? Erro { get; set; }
}

// ===== Multi-monitor =====
public class DadosMonitor
{
    public int Indice { get; set; }
    public string Nome { get; set; } = "";
    public int Left { get; set; }
    public int Top { get; set; }
    public int Largura { get; set; }
    public int Altura { get; set; }
    public bool EPrimario { get; set; }
}

public class RespostaMonitores
{
    public List<DadosMonitor> Monitores { get; set; } = new();
    public int IndiceAtivo { get; set; }
}

public class SolicitacaoMonitor
{
    public int Indice { get; set; }
}

public class CapacidadesVideo
{
    public int VersaoProtocolo { get; set; } = Configuracao.VersaoProtocoloVideo;
    public int LarguraMax { get; set; }
    public int AlturaMax { get; set; }
    public int FpsMax { get; set; } = Configuracao.FpsPadrao;
    public int BitrateMaxKbps { get; set; } = Configuracao.BitrateMaxPadraoKbps;
    public bool SuportaHardwareDecode { get; set; }
}

public class CabecalhoFrameVideo
{
    public int Numero { get; set; }
    public long EnviadoEm { get; set; }
    public bool EhKeyframe { get; set; }
    public int Largura { get; set; }
    public int Altura { get; set; }
    public bool ConteudoProtegido { get; set; }
    public int TamanhoNal { get; set; }
}

public class DadosAckFrame
{
    public int NumeroFrame { get; set; }
    public long EnviadoEm { get; set; }
    public long RecebidoEm { get; set; }
}

public class EstatisticasVideo
{
    public int BitrateAtualKbps { get; set; }
    public int FpsEfetivo { get; set; }
    public int RttMs { get; set; }
    public double PerdaPercent { get; set; }
    public int KeyframesPorMin { get; set; }
    public bool EncoderHardware { get; set; }
}
