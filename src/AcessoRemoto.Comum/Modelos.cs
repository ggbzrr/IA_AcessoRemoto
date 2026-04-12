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
