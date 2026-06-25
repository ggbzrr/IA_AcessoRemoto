using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AcessoRemoto.Comum;

namespace AcessoRemoto.Servidor;

/// <summary>
/// Representa uma sessão de acesso remoto com um código único.
/// </summary>
public class Sessao
{
    public string Codigo { get; set; } = "";
    public string TokenReconexao { get; set; } = Guid.NewGuid().ToString("N");
    public TcpClient? Cliente { get; set; }
    public ProtocoloStream? StreamCliente { get; set; }
    public TcpClient? Suporte { get; set; }
    public ProtocoloStream? StreamSuporte { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public CancellationTokenSource Cts { get; set; } = new();
}

/// <summary>
/// Servidor relay que gerencia sessões entre clientes e suporte.
/// </summary>
public class ServidorRelay
{
    private readonly ConcurrentDictionary<string, Sessao> _sessoes = new();
    private readonly ConcurrentDictionary<string, int> _conexoesPorIp = new();
    private readonly int _porta;
    private readonly X509Certificate2? _certificado;
    private TcpListener? _listener;

    public const int MaxSessoesSimultaneas = 500;
    public const int MaxConexoesPorIp = 5;
    public const int RateLimitMsgPorSeg = 120;

    private static bool EhMensagemWhitelist(TipoMensagem t) =>
        t == TipoMensagem.FrameVideo
        || t == TipoMensagem.AckFrame
        || t == TipoMensagem.EventoMouse
        || t == TipoMensagem.EventoTeclado
        || t == TipoMensagem.ArquivoChunk
        || t == TipoMensagem.ArquivoInfo
        || t == TipoMensagem.ArquivoConfirmacao
        || t == TipoMensagem.Heartbeat
        || t == TipoMensagem.ClipboardTexto
        || t == TipoMensagem.MensagemChat;

    public ServidorRelay(int porta = Configuracao.PortaPadrao, X509Certificate2? certificado = null)
    {
        _porta = porta;
        _certificado = certificado;
    }

    public async Task IniciarAsync(CancellationToken ct)
    {
        _listener = new TcpListener(IPAddress.Any, _porta);
        _listener.Start();

        // Limpar sessões expiradas periodicamente
        _ = LimparSessoesExpiradas(ct);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var tcpClient = await _listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => TratarConexaoAsync(tcpClient, ct), ct);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _listener.Stop();
        }
    }

    private async Task TratarConexaoAsync(TcpClient tcpClient, CancellationToken ct)
    {
        var endpoint = tcpClient.Client.RemoteEndPoint?.ToString() ?? "desconhecido";
        var ip = (tcpClient.Client.RemoteEndPoint as IPEndPoint)?.Address?.ToString() ?? "?";

        int atual = _conexoesPorIp.AddOrUpdate(ip, 1, (_, v) => v + 1);
        if (atual > MaxConexoesPorIp)
        {
            Console.WriteLine($"[SERVIDOR] Limite por IP atingido: {ip}");
            _conexoesPorIp.AddOrUpdate(ip, 0, (_, v) => Math.Max(0, v - 1));
            tcpClient.Dispose();
            return;
        }

        try
        {
            var networkStream = tcpClient.GetStream();
            Stream streamFinal = networkStream;

            if (_certificado != null)
            {
                try
                {
                    streamFinal = await TlsHelper.EnvolverComoServidorAsync(networkStream, _certificado, ct);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[SERVIDOR] Falha TLS com {endpoint}: {ex.Message}");
                    tcpClient.Dispose();
                    return;
                }
            }

            var stream = new ProtocoloStream(streamFinal);
            var mensagem = await stream.ReceberAsync(ct);
            if (mensagem == null)
            {
                tcpClient.Dispose();
                return;
            }

            switch (mensagem.Tipo)
            {
                case TipoMensagem.RegistrarCliente:
                    await RegistrarClienteAsync(tcpClient, stream, ct);
                    break;

                case TipoMensagem.ConectarSuporte:
                    await ConectarSuporteAsync(tcpClient, stream, mensagem, ct);
                    break;

                default:
                    Console.WriteLine($"[SERVIDOR] Mensagem inesperada: {mensagem.Tipo}");
                    tcpClient.Dispose();
                    break;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SERVIDOR] Erro ao tratar conexão de {endpoint}: {ex.Message}");
            tcpClient.Dispose();
        }
        finally
        {
            _conexoesPorIp.AddOrUpdate(ip, 0, (_, v) => Math.Max(0, v - 1));
        }
    }

    private async Task RegistrarClienteAsync(TcpClient tcpClient, ProtocoloStream stream, CancellationToken ct)
    {
        if (_sessoes.Count >= MaxSessoesSimultaneas)
        {
            await stream.EnviarAsync(Mensagem.DeTexto(TipoMensagem.Erro, "Limite de sessões atingido"), ct);
            tcpClient.Dispose();
            return;
        }
        string codigo;
        Sessao sessao;
        do
        {
            codigo = GerarCodigo();
            sessao = new Sessao
            {
                Codigo = codigo,
                Cliente = tcpClient,
                StreamCliente = stream
            };
        }
        while (!_sessoes.TryAdd(codigo, sessao));

        // Enviar código da sessão para o cliente
        await stream.EnviarAsync(Mensagem.DeTexto(TipoMensagem.CodigoSessao, codigo), ct);
        await stream.EnviarAsync(Mensagem.DeTexto(TipoMensagem.TokenReconexao, sessao.TokenReconexao), ct);

        // Manter conexão viva com heartbeat
        _ = ManterConexaoVivaAsync(sessao, isCliente: true, ct);
    }

    private async Task ConectarSuporteAsync(TcpClient tcpClient, ProtocoloStream stream, Mensagem mensagem, CancellationToken ct)
    {
        var payload = mensagem.PayloadTexto.Trim();
        string codigo;
        string? senhaAutonoma = null;
        var sep = payload.IndexOf('|');
        if (sep >= 0)
        {
            codigo = payload.Substring(0, sep).Trim();
            senhaAutonoma = payload.Substring(sep + 1);
        }
        else
        {
            codigo = payload;
        }

        if (!_sessoes.TryGetValue(codigo, out var sessao) || sessao.Cliente == null)
        {
            await stream.EnviarAsync(Mensagem.DeTexto(TipoMensagem.SessaoRecusada, "Código inválido ou sessão expirada"), ct);
            tcpClient.Dispose();
            return;
        }

        if (sessao.Suporte != null)
        {
            await stream.EnviarAsync(Mensagem.DeTexto(TipoMensagem.SessaoRecusada, "Sessão já possui um suporte conectado"), ct);
            tcpClient.Dispose();
            return;
        }

        // Notificar o cliente que suporte quer conectar
        try
        {
            if (senhaAutonoma != null)
            {
                await sessao.StreamCliente!.EnviarAsync(
                    Mensagem.DeTexto(TipoMensagem.SenhaAutonoma, senhaAutonoma), ct);
            }
            await sessao.StreamCliente!.EnviarAsync(
                Mensagem.Simples(TipoMensagem.SolicitacaoConexao), ct);
        }
        catch
        {
            await stream.EnviarAsync(Mensagem.DeTexto(TipoMensagem.SessaoRecusada, "Cliente desconectado"), ct);
            RemoverSessao(codigo);
            tcpClient.Dispose();
            return;
        }

        // Aguardar resposta do cliente (aceitar/recusar)
        var resposta = await sessao.StreamCliente!.ReceberAsync(ct);
        if (resposta == null || resposta.Tipo != TipoMensagem.RespostaConexao || resposta.PayloadTexto != "aceitar")
        {
            await stream.EnviarAsync(Mensagem.DeTexto(TipoMensagem.SessaoRecusada, "Cliente recusou a conexão"), ct);
            tcpClient.Dispose();
            return;
        }

        // Conexão aceita
        sessao.Suporte = tcpClient;
        sessao.StreamSuporte = stream;

        await stream.EnviarAsync(Mensagem.Simples(TipoMensagem.SessaoAceita), ct);
        await sessao.StreamCliente!.EnviarAsync(Mensagem.Simples(TipoMensagem.SessaoAceita), ct);

        // Iniciar relay bidirecional
        await RelayBidirecionalAsync(sessao, ct);
    }

    private async Task RelayBidirecionalAsync(Sessao sessao, CancellationToken ct)
    {
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, sessao.Cts.Token);
        var linkedToken = linkedCts.Token;

        var tarefaClienteParaSuporte = RelayUnidirecionalAsync(
            sessao.StreamCliente!, sessao.StreamSuporte!, "Cliente->Suporte", sessao.Codigo, linkedToken);

        var tarefaSuporteParaCliente = RelayUnidirecionalAsync(
            sessao.StreamSuporte!, sessao.StreamCliente!, "Suporte->Cliente", sessao.Codigo, linkedToken);

        try
        {
            await Task.WhenAny(tarefaClienteParaSuporte, tarefaSuporteParaCliente);
        }
        catch { }
        finally
        {
            // Notificar lado sobrevivente com Desconectar antes de fechar
            try
            {
                if (sessao.StreamCliente != null)
                    await sessao.StreamCliente.EnviarAsync(
                        Mensagem.Simples(TipoMensagem.Desconectar), CancellationToken.None);
            }
            catch { }
            try
            {
                if (sessao.StreamSuporte != null)
                    await sessao.StreamSuporte.EnviarAsync(
                        Mensagem.Simples(TipoMensagem.Desconectar), CancellationToken.None);
            }
            catch { }

            await sessao.Cts.CancelAsync();
            RemoverSessao(sessao.Codigo);
        }
    }

    private static async Task RelayUnidirecionalAsync(
        ProtocoloStream origem, ProtocoloStream destino, string direcao, string codigo, CancellationToken ct)
    {
        var janelaInicio = DateTime.UtcNow;
        int contadorNaoWhitelist = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var mensagem = await origem.ReceberAsync(ct);
                if (mensagem == null)
                    break;

                if (!EhMensagemWhitelist(mensagem.Tipo))
                {
                    var agora = DateTime.UtcNow;
                    if ((agora - janelaInicio).TotalSeconds >= 1)
                    {
                        janelaInicio = agora;
                        contadorNaoWhitelist = 0;
                    }
                    if (++contadorNaoWhitelist > RateLimitMsgPorSeg)
                    {
                        Console.WriteLine($"[SERVIDOR] Rate limit {direcao} ({codigo}) — encerrando");
                        break;
                    }
                }

                if (mensagem.Tipo == TipoMensagem.Heartbeat)
                    continue;

                if (mensagem.Tipo == TipoMensagem.Desconectar)
                {
                    try { await destino.EnviarAsync(mensagem, ct); } catch { }
                    break;
                }

                await destino.EnviarAsync(mensagem, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.WriteLine($"[SERVIDOR] Erro no relay {direcao} ({codigo}): {ex.Message}");
        }
    }

    private async Task ManterConexaoVivaAsync(Sessao sessao, bool isCliente, CancellationToken ct)
    {
        var stream = isCliente ? sessao.StreamCliente! : sessao.StreamSuporte!;
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, sessao.Cts.Token);

        try
        {
            while (!linkedCts.Token.IsCancellationRequested)
            {
                await Task.Delay(Configuracao.HeartbeatIntervalMs, linkedCts.Token);

                // Se o suporte já conectou, o heartbeat é gerenciado pelo relay
                if (sessao.Suporte != null)
                    break;

                try
                {
                    await stream.EnviarAsync(Mensagem.Simples(TipoMensagem.Heartbeat), linkedCts.Token);
                }
                catch
                {
                    // Cliente caiu antes do suporte chegar — remover sessão fantasma imediatamente
                    RemoverSessao(sessao.Codigo);
                    break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { /* erro inesperado no heartbeat — não confundir com cancelamento */ }
    }

    private static string GerarCodigo()
    {
        // Gera código de 6 dígitos usando gerador criptográfico
        var numero = RandomNumberGenerator.GetInt32(100000, 999999);
        return numero.ToString();
    }

    private void RemoverSessao(string codigo)
    {
        if (_sessoes.TryRemove(codigo, out var sessao))
        {
            try { sessao.Cliente?.Dispose(); } catch { }
            try { sessao.Suporte?.Dispose(); } catch { }
            try { sessao.Cts.Cancel(); sessao.Cts.Dispose(); } catch { }
        }
    }

    private async Task LimparSessoesExpiradas(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(5), ct);

            var expiradas = _sessoes
                .Where(s => s.Value.Suporte == null &&
                            DateTime.UtcNow - s.Value.CriadoEm > TimeSpan.FromMinutes(30))
                .Select(s => s.Key)
                .ToList();

            foreach (var codigo in expiradas)
                RemoverSessao(codigo);
        }
    }
}
