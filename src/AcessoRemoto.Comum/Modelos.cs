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

/// <summary>
/// Informações do frame de tela.
/// </summary>
public class InfoFrame
{
    public int LarguraOriginal { get; set; }
    public int AlturaOriginal { get; set; }
    public int Qualidade { get; set; }
}

/// <summary>
/// Constantes de configuração padrão.
/// </summary>
public static class Configuracao
{
    public const int PortaPadrao = 7890;
    public const int QualidadeJpegPadrao = 40;
    public const int IntervaloCapturaMs = 150; // ~6-7 FPS
    public const int HeartbeatIntervalMs = 5000;
    public const int TimeoutConexaoMs = 15000;
}
