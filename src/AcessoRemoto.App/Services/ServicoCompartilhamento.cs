using AcessoRemoto.Comum;
using AcessoRemoto.App.Win32;

namespace AcessoRemoto.App.Services;

public class ServicoCompartilhamento
{
    private readonly ServicoConexao _conexao;
    private bool _suporteConectado;

    public string? CodigoSessao { get; private set; }
    public bool SuporteConectado => _suporteConectado;

    public event Action<string>? OnCodigoRecebido;
    public event Action? OnSuporteConectou;
    public event Action? OnSuporteDesconectou;
    public event Func<Task<bool>>? OnSolicitacaoConexao;

    public ServicoCompartilhamento(ServicoConexao conexao)
    {
        _conexao = conexao;
        _conexao.OnMensagemRecebida += TratarMensagem;
        _conexao.OnDesconectado += () =>
        {
            _suporteConectado = false;
            OnSuporteDesconectou?.Invoke();
        };
    }

    public async Task RegistrarAsync(CancellationToken ct)
    {
        await _conexao.EnviarAsync(Mensagem.Simples(TipoMensagem.RegistrarCliente), ct);
    }

    private async void TratarMensagem(Mensagem msg)
    {
        try
        {
            switch (msg.Tipo)
            {
                case TipoMensagem.CodigoSessao:
                    CodigoSessao = msg.PayloadTexto;
                    OnCodigoRecebido?.Invoke(CodigoSessao);
                    break;

                case TipoMensagem.SolicitacaoConexao:
                    var aceitar = OnSolicitacaoConexao != null && await OnSolicitacaoConexao.Invoke();
                    var resposta = aceitar ? "aceitar" : "recusar";
                    await _conexao.EnviarAsync(
                        Mensagem.DeTexto(TipoMensagem.RespostaConexao, resposta));
                    break;

                case TipoMensagem.SessaoAceita:
                    _suporteConectado = true;
                    OnSuporteConectou?.Invoke();
                    break;

                case TipoMensagem.EventoMouse:
                    TratarEventoMouse(msg);
                    break;

                case TipoMensagem.EventoTeclado:
                    TratarEventoTeclado(msg);
                    break;

                case TipoMensagem.Desconectar:
                    _suporteConectado = false;
                    OnSuporteDesconectou?.Invoke();
                    break;
            }
        }
        catch (Exception ex)
        {
            _conexao.Protocolo?.ToString(); // keep reference alive
            System.Diagnostics.Debug.WriteLine($"ServicoCompartilhamento.TratarMensagem erro: {ex.Message}");
        }
    }

    public async Task EnviarFramesAsync(CancellationToken ct,
        int qualidade = Configuracao.QualidadeJpegPadrao,
        int intervaloMs = Configuracao.IntervaloCapturaMs)
    {
        while (!ct.IsCancellationRequested && _suporteConectado)
        {
            try
            {
                var (dados, largura, altura) = CapturaTela.CapturarTelaJpeg(qualidade);

                var info = new InfoFrame
                {
                    LarguraOriginal = largura,
                    AlturaOriginal = altura,
                    Qualidade = qualidade
                };
                await _conexao.EnviarAsync(
                    Mensagem.DeJson(TipoMensagem.SolicitarFrame, info), ct);
                await _conexao.EnviarAsync(
                    Mensagem.DeBytes(TipoMensagem.FrameTela, dados), ct);

                await Task.Delay(intervaloMs, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception) { await Task.Delay(1000, ct); }
        }
    }

    private void TratarEventoMouse(Mensagem mensagem)
    {
        var dados = mensagem.PayloadJson<DadosMouse>();
        if (dados == null) return;

        switch (dados.Evento)
        {
            case "Move": SimuladorEntrada.MoverMouse(dados.X, dados.Y); break;
            case "LeftDown": SimuladorEntrada.MouseDown(dados.X, dados.Y, "Left"); break;
            case "LeftUp": SimuladorEntrada.MouseUp(dados.X, dados.Y, "Left"); break;
            case "RightDown": SimuladorEntrada.MouseDown(dados.X, dados.Y, "Right"); break;
            case "RightUp": SimuladorEntrada.MouseUp(dados.X, dados.Y, "Right"); break;
            case "Scroll": SimuladorEntrada.ScrollMouse(dados.ScrollDelta); break;
        }
    }

    private void TratarEventoTeclado(Mensagem mensagem)
    {
        var dados = mensagem.PayloadJson<DadosTeclado>();
        if (dados == null) return;
        SimuladorEntrada.SimularTecla(dados.CodigoTecla, dados.Pressionada);
    }
}
