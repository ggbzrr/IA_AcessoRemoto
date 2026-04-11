using System.Security.Cryptography.X509Certificates;
using AcessoRemoto.Comum;
using AcessoRemoto.Servidor;

try { Console.Title = "Acesso Remoto - Servidor Relay"; } catch { }
Console.WriteLine("===========================================");
Console.WriteLine("   ACESSO REMOTO - SERVIDOR RELAY");
Console.WriteLine("===========================================");
Console.WriteLine();

var porta = Configuracao.PortaPadrao;

if (args.Length > 0 && int.TryParse(args[0], out var portaArg))
    porta = portaArg;

// Carregar ou gerar certificado TLS
var certPath = args.Length > 1 ? args[1] : "cert.pfx";
X509Certificate2 certificado;
try
{
    certificado = TlsHelper.GerarOuCarregarCertificado(certPath);
    Console.WriteLine($"[SERVIDOR] Certificado TLS: {certPath}");
    Console.WriteLine($"[SERVIDOR] Thumbprint: {certificado.GetCertHashString()}");
}
catch (Exception ex)
{
    Console.WriteLine($"[SERVIDOR] Erro ao carregar certificado: {ex.Message}");
    return;
}

var cts = new CancellationTokenSource();

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
    Console.WriteLine("\n[SERVIDOR] Encerrando...");
};

var servidor = new ServidorRelay(porta, certificado);

try
{
    await servidor.IniciarAsync(cts.Token);
}
catch (OperationCanceledException)
{
    Console.WriteLine("[SERVIDOR] Encerrado com sucesso.");
}
catch (Exception ex)
{
    Console.WriteLine($"[SERVIDOR] Erro fatal: {ex.Message}");
}
