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

var cts = new CancellationTokenSource();

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
    Console.WriteLine("\n[SERVIDOR] Encerrando...");
};

var servidor = new ServidorRelay(porta);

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
