using AcessoRemoto.Comum;

namespace AcessoRemoto.App.Services;

public class ServicoVisualizacao
{
    private readonly ServicoConexao _conexao;
    private int _frameCount;
    private DateTime _ultimoFps = DateTime.UtcNow;
    private DateTime _ultimoMouseMove = DateTime.MinValue;

    public bool Conectado { get; private set; }
    public int TelaRemotaLargura { get; private set; }
    public int TelaRemotaAltura { get; private set; }

    public event Action<byte[]>? OnFrameRecebido;
    public event Action<int>? OnFpsAtualizado;
    public event Action<int, int>? OnResolucaoAtualizada;
    public event Action? OnClienteDesconectou;
    public event Action? OnSessaoAceita;
    public event Action<string>? OnSessaoRecusada;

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

                case TipoMensagem.SolicitarFrame:
                    var info = msg.PayloadJson<InfoFrame>();
                    if (info != null)
                    {
                        TelaRemotaLargura = info.LarguraOriginal;
                        TelaRemotaAltura = info.AlturaOriginal;
                        OnResolucaoAtualizada?.Invoke(info.LarguraOriginal, info.AlturaOriginal);
                    }
                    break;

                case TipoMensagem.FrameTela:
                    OnFrameRecebido?.Invoke(msg.Payload);
                    ContarFps();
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
