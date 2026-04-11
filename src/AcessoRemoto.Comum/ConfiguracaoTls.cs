namespace AcessoRemoto.Comum;

/// <summary>
/// =====================================================
///  CONFIGURACAO TLS - THUMBPRINT DO SERVIDOR
/// =====================================================
///
///  QUANDO TROCAR DE SERVIDOR:
///  1. Instale o servidor na nova VM
///  2. Na primeira execucao ele gera cert.pfx e imprime o thumbprint no console
///  3. Copie o thumbprint e cole na constante abaixo
///  4. Recompile o App
///
///  Para ver o thumbprint de um servidor ja rodando:
///    ssh -i "chave.key" ubuntu@IP "sudo journalctl -u acesso-remoto -n 20"
///    Procure: [SERVIDOR] Thumbprint: XXXXXXXXXXXX...
///
///  Se o thumbprint estiver errado, o App mostrara:
///  "Servidor nao reconhecido - thumbprint invalido"
/// =====================================================
/// </summary>
public static class ConfiguracaoTls
{
    /// <summary>
    /// Thumbprint (SHA1) do certificado do servidor.
    /// Valor preenchido apos deploy do servidor na VM.
    /// </summary>
    public const string ThumbprintServidor = "C4269C596175A9690AA98AD0FAE441F00A78022F";
}
