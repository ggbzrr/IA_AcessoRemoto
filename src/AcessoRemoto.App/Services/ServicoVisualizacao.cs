using System.Drawing;
using AcessoRemoto.Comum;
using AcessoRemoto.App.Video;

namespace AcessoRemoto.App.Services;

public class ServicoVisualizacao
{
    private readonly ServicoConexao _conexao;
    private readonly DecoderH264 _decoder = new();
    private int _frameCount;
    private DateTime _ultimoFps = DateTime.UtcNow;
    private DateTime _ultimoMouseMove = DateTime.MinValue;

    public bool Conectado { get; private set; }
    public int TelaRemotaLargura { get; private set; }
    public int TelaRemotaAltura { get; private set; }

    public event Action<Bitmap>? OnFrameRecebido;
    public event Action<int>? OnFpsAtualizado;
    public event Action<int, int>? OnResolucaoAtualizada;
    public event Action? OnClienteDesconectou;
    public event Action? OnSessaoAceita;
    public event Action<string>? OnSessaoRecusada;
    public event Action<string>? OnLog;
    private int _segmentosRecebidos;

    public ServicoVisualizacao(ServicoConexao conexao)
    {
        _conexao = conexao;
        _conexao.OnMensagemRecebida += TratarMensagem;
        _conexao.OnDesconectado += () =>
        {
            Conectado = false;
            OnClienteDesconectou?.Invoke();
        };
    }

    public async Task ConectarComoSuporteAsync(string codigo, CancellationToken ct)
    {
        await _conexao.EnviarAsync(
            Mensagem.DeTexto(TipoMensagem.ConectarSuporte, codigo), ct);
    }

    private void TratarMensagem(Mensagem msg)
    {
        try
        {
            switch (msg.Tipo)
            {
                case TipoMensagem.SessaoAceita:
                    Conectado = true;
                    OnSessaoAceita?.Invoke();
                    break;

                case TipoMensagem.SessaoRecusada:
                    OnSessaoRecusada?.Invoke(msg.PayloadTexto);
                    break;

                case TipoMensagem.NegociarVideo:
                    var caps = msg.PayloadJson<CapacidadesVideo>();
                    if (caps != null)
                    {
                        TelaRemotaLargura = caps.LarguraMax;
                        TelaRemotaAltura = caps.AlturaMax;
                        OnResolucaoAtualizada?.Invoke(caps.LarguraMax, caps.AlturaMax);
                        OnLog?.Invoke($"Negociado video {caps.LarguraMax}x{caps.AlturaMax}@{caps.FpsMax} ate {caps.BitrateMaxKbps}kbps");
                    }
                    break;

                case TipoMensagem.FrameVideo:
                    TratarFrameVideo(msg.Payload);
                    break;

                case TipoMensagem.Desconectar:
                    Conectado = false;
                    OnClienteDesconectou?.Invoke();
                    break;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ServicoVisualizacao.TratarMensagem erro: {ex.Message}");
        }
    }

    private void TratarFrameVideo(byte[] segmento)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var bitmaps = _decoder.Decodificar(segmento);
        sw.Stop();
        _segmentosRecebidos++;
        if (_segmentosRecebidos % 4 == 0)
            OnLog?.Invoke($"Seg #{_segmentosRecebidos} {segmento.Length / 1024}KB -> {bitmaps.Count} frames ({sw.ElapsedMilliseconds}ms)");
        if (_decoder.Largura > 0 && (_decoder.Largura != TelaRemotaLargura || _decoder.Altura != TelaRemotaAltura))
        {
            TelaRemotaLargura = _decoder.Largura;
            TelaRemotaAltura = _decoder.Altura;
            OnResolucaoAtualizada?.Invoke(TelaRemotaLargura, TelaRemotaAltura);
        }
        foreach (var bmp in bitmaps)
        {
            OnFrameRecebido?.Invoke(bmp);
            ContarFps();
        }
    }

    public async Task EnviarEventoMouseAsync(DadosMouse dados)
    {
        if (!Conectado) return;

        if (dados.Evento == "Move")
        {
            var agora = DateTime.UtcNow;
            if ((agora - _ultimoMouseMove).TotalMilliseconds < 16)
                return;
            _ultimoMouseMove = agora;
        }

        try
        {
            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoMouse, dados));
        }
        catch { }
    }

    public async Task EnviarEventoTecladoAsync(DadosTeclado dados)
    {
        if (!Conectado) return;
        try
        {
            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoTeclado, dados));
        }
        catch { }
    }

    public static (double x, double y)? CalcularPosicaoRelativa(
        int mouseX, int mouseY, int imgW, int imgH, int boxW, int boxH)
    {
        double ratioX = (double)boxW / imgW;
        double ratioY = (double)boxH / imgH;
        double ratio = Math.Min(ratioX, ratioY);

        int realW = (int)(imgW * ratio);
        int realH = (int)(imgH * ratio);
        int offsetX = (boxW - realW) / 2;
        int offsetY = (boxH - realH) / 2;

        if (mouseX < offsetX || mouseX >= offsetX + realW ||
            mouseY < offsetY || mouseY >= offsetY + realH)
            return null;

        double relX = (double)(mouseX - offsetX) / realW;
        double relY = (double)(mouseY - offsetY) / realH;

        return (Math.Clamp(relX, 0, 1), Math.Clamp(relY, 0, 1));
    }

    private void ContarFps()
    {
        _frameCount++;
        var agora = DateTime.UtcNow;
        if ((agora - _ultimoFps).TotalSeconds >= 1)
        {
            var fps = _frameCount;
            _frameCount = 0;
            _ultimoFps = agora;
            OnFpsAtualizado?.Invoke(fps);
        }
    }
}
