using System.Security.Cryptography;
using System.Text.Json;

namespace AcessoRemoto.App.Services;

public class ServicoAcessoAutonomo
{
    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private const int Iteracoes = 100_000;

    private readonly string _caminho;
    private ConfigAutonoma? _config;

    public bool Habilitado => _config?.Habilitado == true;

    public ServicoAcessoAutonomo()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AcessoRemoto");
        Directory.CreateDirectory(dir);
        _caminho = Path.Combine(dir, "autonomo.json");
        Carregar();
    }

    private void Carregar()
    {
        try
        {
            if (File.Exists(_caminho))
                _config = JsonSerializer.Deserialize<ConfigAutonoma>(File.ReadAllText(_caminho));
        }
        catch { _config = null; }
    }

    private void Salvar()
    {
        File.WriteAllText(_caminho, JsonSerializer.Serialize(_config));
    }

    public void DefinirSenha(string senha)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(senha, salt, Iteracoes, HashAlgorithmName.SHA256, HashBytes);
        _config = new ConfigAutonoma
        {
            Habilitado = true,
            SaltBase64 = Convert.ToBase64String(salt),
            HashBase64 = Convert.ToBase64String(hash)
        };
        Salvar();
    }

    public void Desabilitar()
    {
        _config = new ConfigAutonoma { Habilitado = false };
        Salvar();
    }

    public bool VerificarSenha(string senha)
    {
        if (_config == null || !_config.Habilitado) return false;
        try
        {
            var salt = Convert.FromBase64String(_config.SaltBase64);
            var esperado = Convert.FromBase64String(_config.HashBase64);
            var hash = Rfc2898DeriveBytes.Pbkdf2(senha, salt, Iteracoes, HashAlgorithmName.SHA256, HashBytes);
            return CryptographicOperations.FixedTimeEquals(hash, esperado);
        }
        catch { return false; }
    }

    private class ConfigAutonoma
    {
        public bool Habilitado { get; set; }
        public string SaltBase64 { get; set; } = "";
        public string HashBase64 { get; set; } = "";
    }
}
