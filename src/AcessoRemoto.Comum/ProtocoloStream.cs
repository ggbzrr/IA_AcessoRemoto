using System.Net.Sockets;

namespace AcessoRemoto.Comum;

/// <summary>
/// Lê e escreve mensagens do protocolo sobre um NetworkStream.
/// </summary>
public class ProtocoloStream : IDisposable
{
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _escritaLock = new(1, 1);
    private bool _disposed;

    public ProtocoloStream(NetworkStream stream)
    {
        _stream = stream;
    }

    public async Task EnviarAsync(Mensagem mensagem, CancellationToken ct = default)
    {
        await _escritaLock.WaitAsync(ct);
        try
        {
            var dados = mensagem.Serializar();
            await _stream.WriteAsync(dados, ct);
            await _stream.FlushAsync(ct);
        }
        finally
        {
            _escritaLock.Release();
        }
    }

    public async Task<Mensagem?> ReceberAsync(CancellationToken ct = default)
    {
        try
        {
            // Ler tipo (1 byte)
            var headerTipo = new byte[1];
            if (!await LerExatoAsync(headerTipo, 0, 1, ct))
                return null;

            var tipo = (TipoMensagem)headerTipo[0];

            // Ler tamanho (4 bytes big-endian)
            var headerTamanho = new byte[4];
            if (!await LerExatoAsync(headerTamanho, 0, 4, ct))
                return null;

            if (BitConverter.IsLittleEndian)
                Array.Reverse(headerTamanho);
            var tamanho = BitConverter.ToInt32(headerTamanho, 0);

            if (tamanho < 0 || tamanho > 10 * 1024 * 1024) // Máximo 10 MB por mensagem
                return null;

            // Ler payload
            var payload = new byte[tamanho];
            if (tamanho > 0 && !await LerExatoAsync(payload, 0, tamanho, ct))
                return null;

            return new Mensagem { Tipo = tipo, Payload = payload };
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    private async Task<bool> LerExatoAsync(byte[] buffer, int offset, int count, CancellationToken ct)
    {
        int totalLido = 0;
        while (totalLido < count)
        {
            int lido = await _stream.ReadAsync(buffer.AsMemory(offset + totalLido, count - totalLido), ct);
            if (lido == 0)
                return false; // Conexão fechada
            totalLido += lido;
        }
        return true;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _escritaLock.Dispose();
            _stream.Dispose();
        }
    }
}
