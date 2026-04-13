using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.Services;

public class ServicoTransferenciaArquivos : IDisposable
{
    private readonly ServicoConexao _conexao;
    private readonly Action<Mensagem> _handler;
    private readonly ConcurrentDictionary<string, TransferenciaEnvio> _envios = new();
    private readonly ConcurrentDictionary<string, TransferenciaRecebimento> _recebimentos = new();
    private bool _disposed;

    public string PastaDownloads { get; }

    public event Action<DadosArquivoInicio>? OnEnvioIniciado;
    public event Action<string, long, long, string>? OnProgresso;
    public event Action<string, string?, bool, string?>? OnEnvioConcluido;
    public event Action<string, string?, bool, string?>? OnRecebimentoConcluido;
    public event Action<RespostaDiretorio>? OnDiretorioRecebido;
    public event Action<string>? OnLog;

    public ServicoTransferenciaArquivos(ServicoConexao conexao)
    {
        _conexao = conexao;
        PastaDownloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads", "AcessoRemoto");
        Directory.CreateDirectory(PastaDownloads);

        _handler = TratarMensagem;
        _conexao.OnMensagemRecebida += _handler;
    }

    private class TransferenciaEnvio
    {
        public string Id = "";
        public volatile bool CanceladoRemoto;
    }

    private class TransferenciaRecebimento
    {
        public string Id = "";
        public string CaminhoPart = "";
        public string CaminhoFinal = "";
        public long Tamanho;
        public long BytesRecebidos;
        public string HashEsperado = "";
        public IncrementalHash Hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public FileStream? Stream;
    }

    // ===== Envio =====
    public async Task EnviarArquivoAsync(string caminhoLocal, CancellationToken ct)
    {
        var fi = new FileInfo(caminhoLocal);
        if (!fi.Exists) throw new FileNotFoundException(caminhoLocal);
        if (fi.Length > Configuracao.ArquivoTamanhoMaximo)
            throw new InvalidOperationException($"Arquivo excede {Configuracao.ArquivoTamanhoMaximo / (1024L * 1024 * 1024)} GB");

        // Hash SHA-256 fail-fast-friendly (tamanho já validado)
        string hashHex;
        using (var fs = File.OpenRead(caminhoLocal))
        {
            var bytesHash = await SHA256.HashDataAsync(fs, ct);
            hashHex = Convert.ToHexString(bytesHash);
        }

        var totalChunks = (int)((fi.Length + Configuracao.ArquivoTamanhoChunk - 1) / Configuracao.ArquivoTamanhoChunk);
        var inicio = new DadosArquivoInicio
        {
            Nome = Path.GetFileName(caminhoLocal),
            Tamanho = fi.Length,
            HashSha256 = hashHex,
            TotalChunks = Math.Max(1, totalChunks)
        };

        var envio = new TransferenciaEnvio { Id = inicio.Id };
        _envios[inicio.Id] = envio;
        OnEnvioIniciado?.Invoke(inicio);
        OnLog?.Invoke($"Enviando {inicio.Nome} ({fi.Length / 1024} KB)");

        try
        {
            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.ArquivoInicio, inicio), ct);

            using var fs = File.OpenRead(caminhoLocal);
            var buffer = new byte[Configuracao.ArquivoTamanhoChunk];
            long enviados = 0;
            int indice = 0;
            while (enviados < fi.Length)
            {
                ct.ThrowIfCancellationRequested();
                if (envio.CanceladoRemoto) throw new OperationCanceledException("Cancelado pelo receptor");

                int lido = await fs.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
                if (lido <= 0) break;
                var framing = MontarFramingChunk(inicio.Id, indice, buffer, lido);
                await _conexao.EnviarAsync(Mensagem.DeBytes(TipoMensagem.ArquivoChunk, framing), ct);
                enviados += lido;
                indice++;
                OnProgresso?.Invoke(inicio.Id, enviados, fi.Length, "envio");
            }

            await _conexao.EnviarAsync(
                Mensagem.DeJson(TipoMensagem.ArquivoFim,
                    new DadosArquivoFim { Id = inicio.Id, Sucesso = true }), ct);
            OnEnvioConcluido?.Invoke(inicio.Id, caminhoLocal, true, null);
            OnLog?.Invoke($"Envio concluído: {inicio.Nome}");
        }
        catch (Exception ex)
        {
            try
            {
                await _conexao.EnviarAsync(
                    Mensagem.DeJson(TipoMensagem.ArquivoFim,
                        new DadosArquivoFim { Id = inicio.Id, Sucesso = false, Erro = ex.Message }));
            }
            catch { }
            OnEnvioConcluido?.Invoke(inicio.Id, caminhoLocal, false, ex.Message);
            OnLog?.Invoke($"Envio falhou: {ex.Message}");
            throw;
        }
        finally
        {
            _envios.TryRemove(inicio.Id, out _);
        }
    }

    private static byte[] MontarFramingChunk(string id, int indice, byte[] dados, int tamanho)
    {
        var idBytes = Encoding.UTF8.GetBytes(id);
        if (idBytes.Length > 255) throw new InvalidOperationException("ID muito longo");
        var framing = new byte[1 + idBytes.Length + 4 + tamanho];
        framing[0] = (byte)idBytes.Length;
        Buffer.BlockCopy(idBytes, 0, framing, 1, idBytes.Length);
        BinaryPrimitives.WriteInt32BigEndian(framing.AsSpan(1 + idBytes.Length, 4), indice);
        Buffer.BlockCopy(dados, 0, framing, 1 + idBytes.Length + 4, tamanho);
        return framing;
    }

    private static (string id, int indice, byte[] dados) ParseFramingChunk(byte[] framing)
    {
        int idLen = framing[0];
        var id = Encoding.UTF8.GetString(framing, 1, idLen);
        int indice = BinaryPrimitives.ReadInt32BigEndian(framing.AsSpan(1 + idLen, 4));
        int dadosLen = framing.Length - (1 + idLen + 4);
        var dados = new byte[dadosLen];
        Buffer.BlockCopy(framing, 1 + idLen + 4, dados, 0, dadosLen);
        return (id, indice, dados);
    }

    // ===== Listagem =====
    public async Task SolicitarDiretorioAsync(string caminhoRemoto)
    {
        await _conexao.EnviarAsync(
            Mensagem.DeJson(TipoMensagem.ListarDiretorio,
                new SolicitacaoDiretorio { Caminho = caminhoRemoto }));
    }

    public void CancelarTransferencia(string id)
    {
        if (_envios.TryGetValue(id, out var envio)) envio.CanceladoRemoto = true;
        try
        {
            _ = _conexao.EnviarAsync(
                Mensagem.DeJson(TipoMensagem.ArquivoCancelar, new DadosArquivoCancelar { Id = id }));
        }
        catch { }
    }

    // ===== Handler =====
    private void TratarMensagem(Mensagem msg)
    {
        try
        {
            switch (msg.Tipo)
            {
                case TipoMensagem.ArquivoInicio:
                    TratarArquivoInicio(msg);
                    break;
                case TipoMensagem.ArquivoChunk:
                    TratarArquivoChunk(msg);
                    break;
                case TipoMensagem.ArquivoFim:
                    TratarArquivoFim(msg);
                    break;
                case TipoMensagem.ArquivoCancelar:
                    TratarArquivoCancelar(msg);
                    break;
                case TipoMensagem.ListarDiretorio:
                    TratarListarDiretorio(msg);
                    break;
                case TipoMensagem.RespostaDiretorio:
                    var resp = msg.PayloadJson<RespostaDiretorio>();
                    if (resp != null) OnDiretorioRecebido?.Invoke(resp);
                    break;
            }
        }
        catch (Exception ex)
        {
            OnLog?.Invoke($"Transferencia erro: {ex.Message}");
        }
    }

    private void TratarArquivoInicio(Mensagem msg)
    {
        var inicio = msg.PayloadJson<DadosArquivoInicio>();
        if (inicio == null) return;

        if (inicio.Tamanho > Configuracao.ArquivoTamanhoMaximo)
        {
            _ = _conexao.EnviarAsync(
                Mensagem.DeJson(TipoMensagem.ArquivoCancelar, new DadosArquivoCancelar { Id = inicio.Id }));
            OnLog?.Invoke($"Rejeitado {inicio.Nome}: tamanho {inicio.Tamanho} excede limite");
            return;
        }

        // Sanitizar nome
        var nomeSeguro = Path.GetFileName(inicio.Nome);
        var invalidos = Path.GetInvalidFileNameChars();
        foreach (var c in invalidos) nomeSeguro = nomeSeguro.Replace(c, '_');
        nomeSeguro = nomeSeguro.Trim();
        if (string.IsNullOrEmpty(nomeSeguro) || nomeSeguro == "." || nomeSeguro == "..")
            nomeSeguro = "arquivo_" + Guid.NewGuid().ToString("N")[..8];

        // Resolver duplicata
        var baseNome = Path.GetFileNameWithoutExtension(nomeSeguro);
        var ext = Path.GetExtension(nomeSeguro);
        var candidato = Path.Combine(PastaDownloads, nomeSeguro);
        int n = 1;
        while (File.Exists(candidato))
        {
            candidato = Path.Combine(PastaDownloads, $"{baseNome}_{n}{ext}");
            n++;
        }
        var caminhoFinal = candidato;
        var caminhoPart = caminhoFinal + ".part";

        var rec = new TransferenciaRecebimento
        {
            Id = inicio.Id,
            CaminhoPart = caminhoPart,
            CaminhoFinal = caminhoFinal,
            Tamanho = inicio.Tamanho,
            HashEsperado = inicio.HashSha256,
            Stream = File.Create(caminhoPart)
        };
        _recebimentos[inicio.Id] = rec;
        OnLog?.Invoke($"Recebendo {Path.GetFileName(caminhoFinal)} ({inicio.Tamanho / 1024} KB)");
    }

    private void TratarArquivoChunk(Mensagem msg)
    {
        var (id, _, dados) = ParseFramingChunk(msg.Payload);
        if (!_recebimentos.TryGetValue(id, out var rec) || rec.Stream == null) return;

        rec.Stream.Write(dados, 0, dados.Length);
        rec.Hash.AppendData(dados);
        rec.BytesRecebidos += dados.Length;
        OnProgresso?.Invoke(id, rec.BytesRecebidos, rec.Tamanho, "recebimento");
    }

    private void TratarArquivoFim(Mensagem msg)
    {
        var fim = msg.PayloadJson<DadosArquivoFim>();
        if (fim == null) return;
        if (!_recebimentos.TryRemove(fim.Id, out var rec)) return;

        try
        {
            rec.Stream?.Dispose();
            if (!fim.Sucesso)
            {
                try { File.Delete(rec.CaminhoPart); } catch { }
                OnRecebimentoConcluido?.Invoke(fim.Id, null, false, fim.Erro);
                return;
            }

            var hashLocal = Convert.ToHexString(rec.Hash.GetHashAndReset());
            if (!hashLocal.Equals(rec.HashEsperado, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(rec.CaminhoPart); } catch { }
                OnRecebimentoConcluido?.Invoke(fim.Id, null, false, "Hash inválido");
                OnLog?.Invoke("Hash inválido — arquivo descartado");
                return;
            }

            File.Move(rec.CaminhoPart, rec.CaminhoFinal);
            OnRecebimentoConcluido?.Invoke(fim.Id, rec.CaminhoFinal, true, null);
            OnLog?.Invoke($"Recebido: {Path.GetFileName(rec.CaminhoFinal)}");
        }
        finally
        {
            rec.Hash.Dispose();
        }
    }

    private void TratarArquivoCancelar(Mensagem msg)
    {
        var c = msg.PayloadJson<DadosArquivoCancelar>();
        if (c == null) return;
        if (_recebimentos.TryRemove(c.Id, out var rec))
        {
            try { rec.Stream?.Dispose(); } catch { }
            try { File.Delete(rec.CaminhoPart); } catch { }
            rec.Hash.Dispose();
            OnLog?.Invoke($"Recebimento {c.Id} cancelado");
        }
        if (_envios.TryGetValue(c.Id, out var envio))
            envio.CanceladoRemoto = true;
    }

    private void TratarListarDiretorio(Mensagem msg)
    {
        var sol = msg.PayloadJson<SolicitacaoDiretorio>();
        if (sol == null) return;
        var resposta = new RespostaDiretorio { Caminho = sol.Caminho };
        try
        {
            if (string.IsNullOrEmpty(sol.Caminho))
            {
                foreach (var drv in DriveInfo.GetDrives())
                {
                    resposta.Itens.Add(new ItemDiretorio
                    {
                        Nome = drv.Name,
                        EhPasta = true,
                        DataModificacaoUtc = DateTime.UtcNow
                    });
                }
            }
            else
            {
                var di = new DirectoryInfo(sol.Caminho);
                if (!di.Exists)
                {
                    resposta.Erro = "Diretório não existe";
                }
                else
                {
                    foreach (var item in di.EnumerateFileSystemInfos())
                    {
                        try
                        {
                            resposta.Itens.Add(new ItemDiretorio
                            {
                                Nome = item.Name,
                                EhPasta = (item.Attributes & FileAttributes.Directory) != 0,
                                Tamanho = item is FileInfo f ? f.Length : 0,
                                DataModificacaoUtc = item.LastWriteTimeUtc
                            });
                        }
                        catch { }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            resposta.Erro = ex.Message;
        }

        _ = _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.RespostaDiretorio, resposta));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _conexao.OnMensagemRecebida -= _handler;
        foreach (var rec in _recebimentos.Values)
        {
            try { rec.Stream?.Dispose(); } catch { }
            try { File.Delete(rec.CaminhoPart); } catch { }
            rec.Hash.Dispose();
        }
        _recebimentos.Clear();
        _envios.Clear();
    }
}
