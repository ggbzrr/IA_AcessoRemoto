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
    public const int QualidadeJpegMinima = 15;
}

/// <summary>
/// Configuração de captura de tela, compartilhada entre thread UI (sliders) e thread de envio.
/// Thread-safe via lock interno. O auto-ajuste usa QualidadeAlvo como teto e QualidadeJpegMinima como piso.
/// </summary>
public class ConfiguracaoCaptura
{
    private readonly object _lock = new();
    private int _qualidadeAlvo = Configuracao.QualidadeJpegPadrao;
    private int _qualidadeAtual = Configuracao.QualidadeJpegPadrao;
    private int _intervaloMs = Configuracao.IntervaloCapturaMs;
    private double _escala = 0.5;
    private bool _delta = true;

    public int QualidadeAlvo    { get { lock (_lock) return _qualidadeAlvo; } }
    public int QualidadeAtual   { get { lock (_lock) return _qualidadeAtual; } }
    public int IntervaloMs      { get { lock (_lock) return _intervaloMs; } }
    public double Escala        { get { lock (_lock) return _escala; } }
    public bool DeltaHabilitado { get { lock (_lock) return _delta; } }

    public void AtualizarDoUI(int? alvo = null, int? intervalo = null, double? escala = null, bool? delta = null)
    {
        lock (_lock)
        {
            if (alvo is int a)
            {
                _qualidadeAlvo = Math.Clamp(a, Configuracao.QualidadeJpegMinima, 95);
                if (_qualidadeAtual > _qualidadeAlvo) _qualidadeAtual = _qualidadeAlvo;
            }
            if (intervalo is int i) _intervaloMs = Math.Max(1, i);
            if (escala is double e) _escala = Math.Clamp(e, 0.1, 1.0);
            if (delta is bool d)    _delta = d;
        }
    }

    public void AjustarQualidadeAuto(int passo)
    {
        lock (_lock)
        {
            var minimo = Math.Min(Configuracao.QualidadeJpegMinima, _qualidadeAlvo);
            _qualidadeAtual = Math.Clamp(_qualidadeAtual + passo, minimo, _qualidadeAlvo);
        }
    }
}
