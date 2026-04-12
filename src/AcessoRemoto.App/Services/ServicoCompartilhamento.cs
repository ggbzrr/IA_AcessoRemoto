using AcessoRemoto.Comum;
using AcessoRemoto.App.Video;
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
    public event Action<string>? OnLog;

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

    // Fase 3.5 — loop de captura + encode + envio H.264 segmentado.
    // Cada segmento = ~15 frames mp4 fragmentado decodificavel standalone.
    public async Task EnviarVideoAsync(CancellationToken ct, int bitrateMaxKbps = 2000)
    {
        const int fps = 30;
        const int framesPorSegmento = 15; // ~500ms
        int alvoMsPorFrame = 1000 / fps;

        using var captura = new CapturaDxgi();
        int w = captura.Largura, h = captura.Altura;
        OnLog?.Invoke($"Captura: {captura.ModoCaptura} {w}x{h}");
        if (w <= 0 || h <= 0) { OnLog?.Invoke("Captura falhou: dimensoes invalidas"); return; }

        // Encoder precisa de dimensoes pares para NV12.
        if ((w & 1) != 0) w--;
        if ((h & 1) != 0) h--;

        // Envia negociacao/info inicial.
        var caps = new CapacidadesVideo
        {
            LarguraMax = w,
            AlturaMax = h,
            FpsMax = fps,
            BitrateMaxKbps = bitrateMaxKbps
        };
        await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.NegociarVideo, caps), ct);

        using var encoder = new EncoderH264(w, h, fps, bitrateMaxKbps);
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
                sw.Restart();
                var bgra = captura.CapturarBgra(100);
                if (bgra == null)
                {
                    await Task.Delay(alvoMsPorFrame, ct);
                    continue;
                }

                // Se captura retornou com dimensoes diferentes (GDI fallback em tela com borda impar),
                // ajusta para tamanho par copiando prefixo linha a linha.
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

        // Finaliza segmento residual.
        try { encoder.FinalizarSegmento(); } catch { }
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
