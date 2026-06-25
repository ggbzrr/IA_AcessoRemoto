using System.Threading.Channels;
using AcessoRemoto.Comum;
using AcessoRemoto.App.Video;
using AcessoRemoto.App.Win32;

namespace AcessoRemoto.App.Services;

public class ServicoCompartilhamento
{
    private readonly ServicoConexao _conexao;
    private readonly ServicoAcessoAutonomo? _autonomo;
    private ServicoClipboard? _clipboard;
    private bool _suporteConectado;
    private volatile int _indiceMonitorAlvo;
    private volatile bool _trocarMonitor;
    private string? _senhaRecebida;

    // Canal dedicado para eventos de input — desacopla da thread de rede
    private readonly Channel<Mensagem> _filaInput = Channel.CreateBounded<Mensagem>(
        new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });
    private CancellationTokenSource? _ctsInput;
    private Task? _workerInput;

    public string? CodigoSessao { get; private set; }
    public bool SuporteConectado => _suporteConectado;

    public event Action<string>? OnCodigoRecebido;
    public event Action? OnSuporteConectou;
    public event Action? OnSuporteDesconectou;
    public event Func<Task<bool>>? OnSolicitacaoConexao;
    public event Action<string>? OnLog;

    public ServicoCompartilhamento(ServicoConexao conexao, ServicoAcessoAutonomo? autonomo = null)
    {
        _conexao = conexao;
        _autonomo = autonomo;
        _conexao.OnMensagemRecebida += TratarMensagem;
        _conexao.OnDesconectado += () =>
        {
            _suporteConectado = false;
            PararClipboard();
            PararWorkerInput();
            OnSuporteDesconectou?.Invoke();
        };
    }

    private void IniciarClipboard()
    {
        if (_clipboard != null) return;
        try
        {
            _clipboard = new ServicoClipboard();
            _clipboard.OnClipboardLocalMudou += async dados =>
            {
                try { await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.ClipboardTexto, dados)); }
                catch { }
            };
            _clipboard.OnLog += s => OnLog?.Invoke(s);
        }
        catch (Exception ex) { OnLog?.Invoke($"Clipboard init erro: {ex.Message}"); }
    }

    private void PararClipboard()
    {
        try { _clipboard?.Dispose(); } catch { }
        _clipboard = null;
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
                    bool aceitar;
                    if (_autonomo != null && _autonomo.Habilitado && _senhaRecebida != null
                        && _autonomo.VerificarSenha(_senhaRecebida))
                    {
                        aceitar = true;
                        OnLog?.Invoke("Aceito automaticamente via senha autonoma");
                    }
                    else
                    {
                        aceitar = OnSolicitacaoConexao != null && await OnSolicitacaoConexao.Invoke();
                    }
                    _senhaRecebida = null;
                    var resposta = aceitar ? "aceitar" : "recusar";
                    await _conexao.EnviarAsync(
                        Mensagem.DeTexto(TipoMensagem.RespostaConexao, resposta));
                    break;

                case TipoMensagem.SenhaAutonoma:
                    _senhaRecebida = msg.PayloadTexto;
                    break;

                case TipoMensagem.SessaoAceita:
                    _suporteConectado = true;
                    IniciarClipboard();
                    IniciarWorkerInput();
                    OnSuporteConectou?.Invoke();
                    break;

                case TipoMensagem.ClipboardTexto:
                    var dadosClip = msg.PayloadJson<DadosClipboard>();
                    if (dadosClip != null) _clipboard?.AplicarClipboardRemoto(dadosClip);
                    break;

                case TipoMensagem.SelecionarMonitor:
                    var solMon = msg.PayloadJson<SolicitacaoMonitor>();
                    if (solMon != null)
                    {
                        _indiceMonitorAlvo = solMon.Indice;
                        _trocarMonitor = true;
                    }
                    break;

                case TipoMensagem.EventoMouse:
                    _filaInput.Writer.TryWrite(msg);
                    break;

                case TipoMensagem.EventoTeclado:
                    _filaInput.Writer.TryWrite(msg);
                    break;

                case TipoMensagem.Desconectar:
                    _suporteConectado = false;
                    PararClipboard();
                    OnSuporteDesconectou?.Invoke();
                    break;
            }
        }
        catch (Exception ex)
        {
            OnLog?.Invoke($"TratarMensagem erro: {ex.Message}");
        }
    }

    // Fase 3.5 — loop de captura + encode + envio H.264 segmentado.
    // Cada segmento = ~15 frames mp4 fragmentado decodificavel standalone.
    public async Task EnviarVideoAsync(CancellationToken ct, int bitrateMaxKbps = 2000)
    {
        const int fps = 30;
        const int framesPorSegmento = 2;
        int alvoMsPorFrame = 1000 / fps;

        CapturaDxgi? captura = null;
        EncoderH264? encoder = null;
        try
        {
            captura = new CapturaDxgi(_indiceMonitorAlvo);
            int w = captura.Largura, h = captura.Altura;
            OnLog?.Invoke($"Captura: {captura.ModoCaptura} {w}x{h}");
            if (w <= 0 || h <= 0) { OnLog?.Invoke("Captura falhou: dimensoes invalidas"); return; }
            if ((w & 1) != 0) w--;
            if ((h & 1) != 0) h--;

            SimuladorEntrada.DefinirMonitorAlvo(captura.Left, captura.Top, w, h);

            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.NegociarVideo,
                new CapacidadesVideo { LarguraMax = w, AlturaMax = h, FpsMax = fps, BitrateMaxKbps = bitrateMaxKbps }), ct);

            var infoMon = new RespostaMonitores
            {
                Monitores = CapturaDxgi.ListarMonitores(),
                IndiceAtivo = _indiceMonitorAlvo
            };
            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.InfoMonitores, infoMon), ct);

            encoder = new EncoderH264(w, h, fps, bitrateMaxKbps);
            OnLog?.Invoke($"Encoder H.264 {w}x{h}@{fps} {bitrateMaxKbps}kbps");

            var sw = new System.Diagnostics.Stopwatch();
            var swSeg = new System.Diagnostics.Stopwatch();
            swSeg.Start();
            int numeroSegmento = 0;
            long totalBytesEnviados = 0;

            while (!ct.IsCancellationRequested && _suporteConectado)
            {
                try
                {
                    if (_trocarMonitor)
                    {
                        _trocarMonitor = false;
                        // Descartar eventos de input pendentes com coordenadas do monitor anterior
                        while (_filaInput.Reader.TryRead(out _)) { }
                        var nova = new CapturaDxgi(_indiceMonitorAlvo);
                        if (nova.Largura <= 0 || nova.Altura <= 0)
                        {
                            nova.Dispose();
                            OnLog?.Invoke($"Monitor {_indiceMonitorAlvo} invalido, mantendo atual");
                            await _conexao.EnviarAsync(Mensagem.DeTexto(TipoMensagem.Erro, "Monitor invalido"));
                        }
                        else
                        {
                            try { encoder.FinalizarSegmento(); } catch { }
                            encoder.Dispose();
                            captura.Dispose();
                            captura = nova;
                            w = captura.Largura & ~1;
                            h = captura.Altura & ~1;
                            encoder = new EncoderH264(w, h, fps, bitrateMaxKbps);
                            SimuladorEntrada.DefinirMonitorAlvo(captura.Left, captura.Top, w, h);
                            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.NegociarVideo,
                                new CapacidadesVideo { LarguraMax = w, AlturaMax = h, FpsMax = fps, BitrateMaxKbps = bitrateMaxKbps }));
                            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.InfoMonitores,
                                new RespostaMonitores { Monitores = CapturaDxgi.ListarMonitores(), IndiceAtivo = _indiceMonitorAlvo }));
                            OnLog?.Invoke($"Trocado para monitor {_indiceMonitorAlvo} ({w}x{h})");
                            continue;
                        }
                    }

                    sw.Restart();
                    var bgra = captura.CapturarBgra(100);
                    if (bgra == null)
                    {
                        await Task.Delay(alvoMsPorFrame, ct);
                        continue;
                    }

                    if (captura.Largura != w || captura.Altura != h)
                        bgra = AjustarParaTamanhoPar(bgra, captura.Largura, captura.Altura, w, h);

                    encoder.EscreverFrameBgra(bgra);

                    if (encoder.FramesNoSegmento >= framesPorSegmento)
                    {
                        var segmento = encoder.FinalizarSegmento();
                        if (segmento != null && segmento.Length > 0)
                        {
                            numeroSegmento++;
                            totalBytesEnviados += segmento.Length;
                            await _conexao.EnviarAsync(Mensagem.DeBytes(TipoMensagem.FrameVideo, segmento), ct);
                            if (numeroSegmento % 4 == 0)
                            {
                                double secs = swSeg.Elapsed.TotalSeconds;
                                int kbps = secs > 0 ? (int)(totalBytesEnviados * 8 / 1000 / secs) : 0;
                                OnLog?.Invoke($"Seg #{numeroSegmento} {segmento.Length / 1024}KB ~{kbps}kbps");
                            }
                        }
                    }

                    sw.Stop();
                    int wait = alvoMsPorFrame - (int)sw.ElapsedMilliseconds;
                    if (wait > 0) await Task.Delay(wait, ct);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    OnLog?.Invoke($"EnviarVideo erro: {ex.Message}");
                    await Task.Delay(500, ct);
                }
            }
        }
        finally
        {
            try { encoder?.FinalizarSegmento(); } catch { }
            try { encoder?.Dispose(); } catch { }
            try { captura?.Dispose(); } catch { }
        }
    }

    private static byte[] AjustarParaTamanhoPar(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = new byte[dstW * dstH * 4];
        int srcRow = srcW * 4;
        int dstRow = dstW * 4;
        int copyRow = Math.Min(srcRow, dstRow);
        int copyH = Math.Min(srcH, dstH);
        for (int y = 0; y < copyH; y++)
            Buffer.BlockCopy(src, y * srcRow, dst, y * dstRow, copyRow);
        return dst;
    }

    private void IniciarWorkerInput()
    {
        PararWorkerInput();
        _ctsInput = new CancellationTokenSource();
        _workerInput = Task.Run(() => LoopInputAsync(_ctsInput.Token));
    }

    private void PararWorkerInput()
    {
        try { _ctsInput?.Cancel(); } catch { }
        _ctsInput = null;
        _workerInput = null;
    }

    private async Task LoopInputAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var msg in _filaInput.Reader.ReadAllAsync(ct))
            {
                try
                {
                    if (msg.Tipo == TipoMensagem.EventoMouse)
                        TratarEventoMouse(msg);
                    else if (msg.Tipo == TipoMensagem.EventoTeclado)
                        TratarEventoTeclado(msg);
                }
                catch (Exception ex) { OnLog?.Invoke($"Erro input: {ex.Message}"); }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { OnLog?.Invoke($"LoopInput encerrado: {ex.Message}"); }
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
