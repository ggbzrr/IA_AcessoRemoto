using System.Text;
using System.Text.Json;

namespace AcessoRemoto.Comum;

/// <summary>
/// Mensagem do protocolo de comunicação.
/// Formato: [TipoMensagem (1 byte)] [Tamanho payload (4 bytes big-endian)] [Payload (N bytes)]
/// </summary>
public class Mensagem
{
    public TipoMensagem Tipo { get; set; }
    public byte[] Payload { get; set; } = [];

    public string PayloadTexto
    {
        get => Encoding.UTF8.GetString(Payload);
        set => Payload = Encoding.UTF8.GetBytes(value);
    }

    public T? PayloadJson<T>() =>
        JsonSerializer.Deserialize<T>(Payload);

    public static Mensagem DeJson<T>(TipoMensagem tipo, T dados) => new()
    {
        Tipo = tipo,
        Payload = JsonSerializer.SerializeToUtf8Bytes(dados)
    };

    public static Mensagem DeTexto(TipoMensagem tipo, string texto) => new()
    {
        Tipo = tipo,
        Payload = Encoding.UTF8.GetBytes(texto)
    };

    public static Mensagem DeBytes(TipoMensagem tipo, byte[] dados) => new()
    {
        Tipo = tipo,
        Payload = dados
    };

    public static Mensagem Simples(TipoMensagem tipo) => new()
    {
        Tipo = tipo,
        Payload = []
    };

    public byte[] Serializar()
    {
        var buffer = new byte[1 + 4 + Payload.Length];
        buffer[0] = (byte)Tipo;
        var tamanho = BitConverter.GetBytes(Payload.Length);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(tamanho);
        Buffer.BlockCopy(tamanho, 0, buffer, 1, 4);
        Buffer.BlockCopy(Payload, 0, buffer, 5, Payload.Length);
        return buffer;
    }
}
