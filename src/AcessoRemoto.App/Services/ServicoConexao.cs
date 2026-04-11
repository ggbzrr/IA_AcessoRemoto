using System.Net.Sockets;
using System.Security.Authentication;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.Services;

public class ServicoConexao : IDisposable
{
    private TcpClient? _tcpClient;
    private ProtocoloStream? _protocolo;
    private CancellationTokenSource? _cts;

    public bool Conectado { get; private set; }
    public ProtocoloStream? Protocolo => _protocolo;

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

        Conectado = true;
    }

    public async Task EnviarAsync(Mensagem mensagem, CancellationToken? ct = null)
    {
        if (_protocolo == null) return;
        await _protocolo.EnviarAsync(mensagem, ct ?? _cts?.Token ?? default);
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
        _cts?.Cancel();
        try { _protocolo?.Dispose(); } catch { }
        try { _tcpClient?.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _protocolo = null;
        _tcpClient = null;
        _cts = null;
    }

    public void Dispose() => Desconectar();
}
