using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading.Channels;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.Services;

public class ServicoConexao : IDisposable
{
    private TcpClient? _tcpClient;
    private ProtocoloStream? _protocolo;
    private CancellationTokenSource? _cts;

    private Channel<Mensagem>? _filaAlta;
    private Channel<Mensagem>? _filaBaixa;
    private Task? _workerEnvio;

    public bool Conectado { get; private set; }
    public ProtocoloStream? Protocolo => _protocolo;

    // Token de reconexão recebido do servidor (Parte 2)
    public string? TokenReconexao { get; internal set; }

    public event Action<string>? OnLog;
    public event Action<Mensagem>? OnMensagemRecebida;
    public event Action? OnDesconectado;

    public async Task ConectarAsync(string servidor, int porta, CancellationToken ct)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _tcpClient = new TcpClient();
        await _tcpClient.ConnectAsync(servidor, porta, _cts.Token);

        var networkStream = _tcpClient.GetStream();
        try
        {
            var sslStream = await TlsHelper.EnvolverComoClienteAsync(
                networkStream, servidor, ConfiguracaoTls.ThumbprintServidor, _cts.Token);
            _protocolo = new ProtocoloStream(sslStream);
        }
        catch (AuthenticationException)
        {
            _tcpClient.Dispose();
            throw new Exception(
                "Servidor não reconhecido - thumbprint inválido. " +
                "Verifique o thumbprint em ConfiguracaoTls.cs");
        }

        _filaAlta = Channel.CreateUnbounded<Mensagem>(new UnboundedChannelOptions { SingleReader = true });
        _filaBaixa = Channel.CreateUnbounded<Mensagem>(new UnboundedChannelOptions { SingleReader = true });
        _workerEnvio = Task.Run(() => LoopEnvioAsync(_cts.Token));

        Conectado = true;
    }

    // Prioriza vídeo, controle, chat e metadados; ArquivoChunk vai na baixa.
    private static bool EhBaixaPrioridade(TipoMensagem t) => t == TipoMensagem.ArquivoChunk;

    public Task EnviarAsync(Mensagem mensagem, CancellationToken? ct = null)
    {
        if (_filaAlta == null || _filaBaixa == null) return Task.CompletedTask;
        var fila = EhBaixaPrioridade(mensagem.Tipo) ? _filaBaixa : _filaAlta;
        fila.Writer.TryWrite(mensagem);
        return Task.CompletedTask;
    }

    private async Task LoopEnvioAsync(CancellationToken ct)
    {
        var alta = _filaAlta!.Reader;
        var baixa = _filaBaixa!.Reader;
        try
        {
            while (!ct.IsCancellationRequested && _protocolo != null)
            {
                if (alta.TryRead(out var m) || baixa.TryRead(out m))
                {
                    try { await _protocolo.EnviarAsync(m, ct); }
                    catch (Exception ex)
                    {
                        OnLog?.Invoke($"Erro envio: {ex.Message}");
                        break;
                    }
                    continue;
                }

                // Aguarda qualquer fila ter dados.
                var tAlta = alta.WaitToReadAsync(ct).AsTask();
                var tBaixa = baixa.WaitToReadAsync(ct).AsTask();
                await Task.WhenAny(tAlta, tBaixa);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { OnLog?.Invoke($"Worker envio: {ex.Message}"); }
    }

    public async Task IniciarRecebimentoAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _protocolo != null)
            {
                var mensagem = await _protocolo.ReceberAsync(ct);
                if (mensagem == null)
                {
                    OnLog?.Invoke("Conexão com servidor perdida.");
                    break;
                }

                if (mensagem.Tipo == TipoMensagem.Heartbeat)
                    continue;

                if (mensagem.Tipo == TipoMensagem.TokenReconexao)
                {
                    TokenReconexao = mensagem.PayloadTexto;
                    continue;
                }

                OnMensagemRecebida?.Invoke(mensagem);

                if (mensagem.Tipo == TipoMensagem.Desconectar)
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            OnLog?.Invoke($"Erro: {ex.Message}");
        }
        finally
        {
            OnDesconectado?.Invoke();
        }
    }

    public void Desconectar()
    {
        Conectado = false;
        try { _filaAlta?.Writer.TryComplete(); } catch { }
        try { _filaBaixa?.Writer.TryComplete(); } catch { }
        _cts?.Cancel();
        try { _protocolo?.Dispose(); } catch { }
        try { _tcpClient?.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _protocolo = null;
        _tcpClient = null;
        _cts = null;
        _filaAlta = null;
        _filaBaixa = null;
    }

    public void Dispose() => Desconectar();
}
