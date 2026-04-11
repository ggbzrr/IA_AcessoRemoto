using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AcessoRemoto.Comum;

public static class TlsHelper
{
    private static readonly SslProtocols ProtocolosPermitidos = SslProtocols.Tls12 | SslProtocols.Tls13;

    /// <summary>
    /// Wrap do lado CLIENTE: envolve NetworkStream com SslStream.
    /// Valida certificado do servidor por thumbprint (opcional).
    /// </summary>
    public static async Task<SslStream> EnvolverComoClienteAsync(
        NetworkStream networkStream, string targetHost,
        string? thumbprintEsperado = null, CancellationToken ct = default)
    {
        var sslStream = new SslStream(networkStream, leaveInnerStreamOpen: false,
            (sender, cert, chain, errors) =>
            {
                if (!string.IsNullOrEmpty(thumbprintEsperado) && cert != null)
                    return cert.GetCertHashString()
                        .Equals(thumbprintEsperado, StringComparison.OrdinalIgnoreCase);

                // Sem thumbprint: aceitar qualquer certificado (modo dev/self-signed)
                return true;
            });

        await sslStream.AuthenticateAsClientAsync(
            new SslClientAuthenticationOptions
            {
                TargetHost = targetHost,
                EnabledSslProtocols = ProtocolosPermitidos
            }, ct);

        return sslStream;
    }

    /// <summary>
    /// Wrap do lado SERVIDOR: envolve NetworkStream com SslStream usando certificado.
    /// </summary>
    public static async Task<SslStream> EnvolverComoServidorAsync(
        NetworkStream networkStream, X509Certificate2 certificado,
        CancellationToken ct = default)
    {
        var sslStream = new SslStream(networkStream, leaveInnerStreamOpen: false);

        await sslStream.AuthenticateAsServerAsync(
            new SslServerAuthenticationOptions
            {
                ServerCertificate = certificado,
                ClientCertificateRequired = false,
                EnabledSslProtocols = ProtocolosPermitidos
            }, ct);

        return sslStream;
    }

    /// <summary>
    /// Carrega certificado do disco ou gera auto-assinado e salva como PFX.
    /// Garante que o thumbprint persiste entre restarts do servidor.
    /// </summary>
    public static X509Certificate2 GerarOuCarregarCertificado(string caminhoPfx)
    {
        if (File.Exists(caminhoPfx))
        {
            return X509CertificateLoader.LoadPkcs12FromFile(caminhoPfx, null);
        }

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=AcessoRemoto",
            rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(5));

        var pfxBytes = cert.Export(X509ContentType.Pfx);
        File.WriteAllBytes(caminhoPfx, pfxBytes);

        // Reimportar do PFX para garantir que a chave privada esta acessivel
        return X509CertificateLoader.LoadPkcs12(pfxBytes, null);
    }
}
