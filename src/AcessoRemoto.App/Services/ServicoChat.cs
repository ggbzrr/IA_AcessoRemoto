using AcessoRemoto.Comum;

namespace AcessoRemoto.App.Services;

public class ServicoChat : IDisposable
{
    private readonly ServicoConexao _conexao;
    private readonly string _nomeLocal;
    private readonly List<DadosChat> _historico = new();
    private readonly Action<Mensagem> _handler;
    private bool _disposed;

    public IReadOnlyList<DadosChat> Historico => _historico;
    public string NomeLocal => _nomeLocal;

    public event Action<DadosChat>? OnMensagemRecebida;

    public ServicoChat(ServicoConexao conexao, string nomeLocal)
    {
        _conexao = conexao;
        _nomeLocal = nomeLocal;
        _handler = TratarMensagem;
        _conexao.OnMensagemRecebida += _handler;
    }

    private void TratarMensagem(Mensagem msg)
    {
        if (msg.Tipo != TipoMensagem.MensagemChat) return;
        try
        {
            var dados = msg.PayloadJson<DadosChat>();
            if (dados == null) return;
            // Defesa contra eco do relay (hoje não ecoa, mas protege o futuro).
            if (dados.Remetente == _nomeLocal) return;
            lock (_historico) _historico.Add(dados);
            OnMensagemRecebida?.Invoke(dados);
        }
        catch { }
    }

    public async Task EnviarAsync(string texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return;
        var dados = new DadosChat
        {
            Remetente = _nomeLocal,
            Texto = texto,
            HoraUtc = DateTime.UtcNow
        };
        lock (_historico) _historico.Add(dados);
        OnMensagemRecebida?.Invoke(dados); // eco local imediato
        try
        {
            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.MensagemChat, dados));
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _conexao.OnMensagemRecebida -= _handler;
        lock (_historico) _historico.Clear();
    }
}
