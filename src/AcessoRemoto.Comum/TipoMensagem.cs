namespace AcessoRemoto.Comum;

/// <summary>
/// Tipos de mensagem trocadas entre cliente, suporte e servidor relay.
/// </summary>
public enum TipoMensagem : byte
{
    // Controle de sessão
    RegistrarCliente = 1,
    CodigoSessao = 2,
    ConectarSuporte = 3,
    SessaoAceita = 4,
    SessaoRecusada = 5,
    SolicitacaoConexao = 6,
    RespostaConexao = 7,
    Desconectar = 8,
    Heartbeat = 9,

    // Dados de tela
    FrameTela = 20,
    SolicitarFrame = 21,

    // Controle remoto
    EventoMouse = 30,
    EventoTeclado = 31,

    // Chat
    MensagemChat = 40,

    // Erros
    Erro = 99
}
