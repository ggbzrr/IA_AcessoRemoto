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

    public Task EnviarFramesAsync(CancellationToken ct,
        int qualidade = Configuracao.QualidadeJpegPadrao,
        int intervaloMs = Configuracao.IntervaloCapturaMs)
    {
        var config = new ConfiguracaoCaptura();
        config.AtualizarDoUI(alvo: qualidade, intervalo: intervaloMs);
        return EnviarFramesAsync(ct, config);
    }

    public async Task EnviarFramesAsync(CancellationToken ct, ConfiguracaoCaptura config)
    {
        CapturaTela.ResetarHash();
        var sw = new System.Diagnostics.Stopwatch();

        while (!ct.IsCancellationRequested && _suporteConectado)
        {
            try
            {
                int qAtual   = config.QualidadeAtual;
                double esc   = config.Escala;
                int iv       = config.IntervaloMs;
                bool usarDelta = config.DeltaHabilitado;

                sw.Restart();
                var resultado = CapturaTela.CapturarTelaJpegConfig(qAtual, esc, usarDelta);

                if (resultado == null)
                {
                    await Task.Delay(iv, ct);
                    continue;
                }

                var (dados, largura, altura) = resultado.Value;

                var info = new InfoFrame
                {
                    LarguraOriginal = largura,
                    AlturaOriginal = altura,
                    Qualidade = qAtual
                };
                await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.SolicitarFrame, info), ct);
                await _conexao.EnviarAsync(Mensagem.DeBytes(TipoMensagem.FrameTela, dados), ct);

                sw.Stop();

                if (sw.ElapsedMilliseconds > iv)
                    config.AjustarQualidadeAuto(-5);
                else if (sw.ElapsedMilliseconds < iv / 2)
                    config.AjustarQualidadeAuto(+2);

                var espera = Math.Max(0, iv - (int)sw.ElapsedMilliseconds);
                if (espera > 0)
                    await Task.Delay(espera, ct);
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
