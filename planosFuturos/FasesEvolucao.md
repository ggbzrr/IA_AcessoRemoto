# Analise de Capacidade da VM Oracle Cloud

---

## Specs da VM Atual

| Recurso | Valor | Observacao |
|---------|-------|-----------|
| **CPU** | 1 core / 2 threads | AMD EPYC 7551 (1 vCPU Oracle = 1 core + HyperThreading) |
| **RAM Total** | 954 MB (~1 GB) | Oracle Always Free tier = minimo possivel |
| **RAM Disponivel** | ~530 MB | Servidor relay usando 38 MB (VmRSS) |
| **Disco** | 174 GB (171 GB livre) | Muito mais que suficiente |
| **Rede** | ~480 Mbps (estimado) | Oracle Always Free = 0.48 Gbps de bandwidth de rede |
| **OS** | Ubuntu 24.04 LTS x86_64 | |
| **File Descriptors** | 65.536 (LimitNOFILE) | Cada sessao TCP = 2 FDs (cliente + suporte) |
| **Swap** | 0 MB | SEM SWAP configurado! |

---

## Consumo Por Sessao Ativa

O servidor relay e um **puro encaminhador** — nao armazena frames, apenas repassa mensagens entre cliente e suporte. Isso e muito eficiente:

### Memoria por sessao
| Item | Consumo |
|------|---------|
| Objeto Sessao (codigo, refs, CTS) | ~150 bytes |
| 2x TcpClient + NetworkStream | ~8 KB cada = 16 KB |
| 2x ProtocoloStream (SemaphoreSlim + buffers) | ~4 KB |
| 3x CancellationTokenSource | ~500 bytes |
| Buffers de leitura TCP (.NET interno) | ~8 KB |
| **Total por sessao** | **~30 KB** |

### Bandwidth por sessao
| Tipo de dados | Consumo | Direcao |
|---------------|---------|---------|
| Frames JPEG (qualidade 40%, 6.7 FPS) | 50-100 KB/s | Cliente → Relay → Suporte |
| Eventos mouse/teclado | < 1 KB/s | Suporte → Relay → Cliente |
| Heartbeat (5s intervalo) | < 0.1 KB/s | Bidirecional |
| **Total por sessao** | **~50-100 KB/s** | Ambas direcoes somadas |

### CPU por sessao
- 2 tasks async (relay bidirecional) — quase zero CPU quando aguardando I/O
- Pico de CPU: deserializar header da mensagem (5 bytes) + repassar payload
- Estimativa: **< 0.1% CPU por sessao ativa**

---

## Limites de Capacidade da VM

### Cenario 1: Limite por MEMORIA (recurso mais escasso)

```
RAM disponivel para sessoes:  ~490 MB (530 MB - 40 MB do processo base)
Consumo por sessao:           ~30 KB
Sessoes teoricas:             490.000 KB / 30 KB = ~16.000 sessoes

MAS: .NET runtime, GC pressure, buffers internos do OS...
Estimativa realista:          ~5.000-8.000 sessoes simultaneas
```

**Memoria NAO sera o gargalo** para uso normal.

### Cenario 2: Limite por BANDWIDTH (recurso critico!)

```
Bandwidth Oracle Always Free:  ~480 Mbps = ~60 MB/s
Consumo por sessao ativa:      ~100 KB/s (pior caso)

Sessoes simultaneas maximas:   60.000 KB/s / 100 KB/s = ~600 sessoes

COM margem de seguranca (70%): ~420 sessoes simultaneas
```

**BANDWIDTH E O GARGALO PRINCIPAL.**

### Cenario 3: Limite por CPU

```
1 core + 2 threads
Async I/O = CPU quase ociosa (o relay nao processa frames, so repassa)
Estimativa: CPU aguenta ~2.000-5.000 sessoes antes de saturar
```

**CPU NAO sera gargalo** (relay e puro I/O forwarding).

### Cenario 4: Limite por File Descriptors

```
LimitNOFILE = 65.536
FDs por sessao: 2 (socket cliente + socket suporte)
FDs do sistema: ~20

Sessoes maximas: (65.536 - 20) / 2 = ~32.750 sessoes
```

**File descriptors NAO serao gargalo.**

---

## Resumo: Quantas sessoes a VM aguenta?

| Recurso | Limite de sessoes | Gargalo? |
|---------|-------------------|----------|
| RAM (954 MB) | ~5.000-8.000 | Nao |
| **Bandwidth (~480 Mbps)** | **~420-600** | **SIM - PRINCIPAL** |
| CPU (1 core/2 threads) | ~2.000-5.000 | Nao |
| File Descriptors (65.536) | ~32.750 | Nao |

### Resposta direta:

| Sessoes simultaneas | A VM aguenta? | Experiencia |
|---------------------|---------------|-------------|
| 1-5 | Tranquilamente | Perfeita, sem nenhum problema |
| 5-20 | Sim | Boa, sem degradacao perceptivel |
| 20-50 | Sim | Possivel leve aumento de latencia |
| 50-100 | Limitrofe | Bandwidth ~50-60% ocupada, pode ter lag |
| 100-200 | Risco | Bandwidth perto do limite, degradacao |
| 200+ | NAO recomendado | Saturacao de rede, perda de frames |

**Para uso pessoal/pequena empresa (1-20 sessoes): a VM atual e MAIS que suficiente.**

---

## Riscos Identificados

### 1. SEM SWAP configurado (CRITICO)
Se a RAM esgotar, o Linux OOM Killer vai matar o processo do servidor. Sem swap = zero margem de seguranca.

**Solucao**: Criar swap de 1-2 GB:
```bash
sudo fallocate -l 2G /swapfile
sudo chmod 600 /swapfile
sudo mkswap /swapfile
sudo swapon /swapfile
echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab
```

### 2. Sem timeout em sessoes ativas
O `TimeoutConexaoMs = 15000` esta definido no codigo mas **NAO e usado**. Se um cliente desconectar sem enviar `Desconectar`, a sessao fica pendurada consumindo recursos ate o TCP timeout do OS (~2-5 minutos).

**Solucao (ja no plano Fase 7)**: Implementar timeout e reconexao.

### 3. Sem limite de sessoes
O servidor aceita conexoes infinitas. Um ataque ou bug pode criar milhares de sessoes.

**Solucao**: Adicionar limite maximo configuravel:
```csharp
private const int MAX_SESSOES = 500;

// Em RegistrarClienteAsync:
if (_sessoes.Count >= MAX_SESSOES)
{
    await stream.EnviarAsync(Mensagem.DeTexto(TipoMensagem.Erro, "Servidor lotado"), ct);
    return;
}
```

### 4. Sem rate limiting
Um cliente malicioso pode enviar mensagens em loop e consumir toda a bandwidth.

**Solucao**: Throttle por IP no relay.

---

## Plano de Escalabilidade (se precisar crescer)

### Nivel 1: Otimizacoes de software (0 custo)
- Implementar compressao de frames no relay (zlib/brotli) — reduz bandwidth em ~30-50%
- Throttle de mouse a 60Hz (Fase 3 do plano) — reduz mensagens
- Delta detection (Fase 3) — so envia frame quando tela muda — reduz bandwidth em ~60-80% em uso real
- Timeout de sessoes ociosas

### Nivel 2: Upgrade da VM Oracle (baixo custo)
Oracle Cloud oferece instancias maiores:

| Shape | vCPUs | RAM | Bandwidth | Preco estimado |
|-------|-------|-----|-----------|----------------|
| **VM.Standard.E2.1.Micro (ATUAL)** | 1/8 OCPU | 1 GB | 480 Mbps | **GRATIS** |
| VM.Standard.A1.Flex (ARM) | 1-4 OCPU | 6-24 GB | 1-4 Gbps | **GRATIS** (Always Free ate 4 OCPUs ARM) |
| VM.Standard.E4.Flex | 1-64 OCPU | 1-1024 GB | 1-40 Gbps | ~$0.025/OCPU/hora |

**RECOMENDACAO IMEDIATA**: Migrar para **VM.Standard.A1.Flex** (ARM):
- **Tambem GRATIS** no Always Free tier!
- 4 OCPUs Ampere + 24 GB RAM (vs 1 vCPU + 1 GB atual)
- Bandwidth de rede: ate 4 Gbps (8x mais)
- Precisaria recompilar para `linux-arm64` em vez de `linux-x64`
- Suporta ~3.000-5.000 sessoes simultaneas

```bash
# Recompilar para ARM:
dotnet publish src/AcessoRemoto.Servidor -c Release -r linux-arm64 --self-contained -p:PublishSingleFile=true -p:PublishTrimmed=true -o publish/ServidorLinuxARM
```

### Nivel 3: Multiplos servidores (alto volume)
Se precisar de milhares de sessoes:
- Load balancer na frente
- Multiplas VMs com relay independente
- Logica de "sala" — cada relay gerencia um subset de sessoes

---

## Recomendacoes Imediatas (antes de comecar as 15 fases)

1. **Criar swap de 2 GB** na VM atual — protege contra OOM (5 minutos)
2. **Adicionar limite de sessoes** no ServidorRelay.cs (5 minutos)
3. **Considerar migrar para A1.Flex ARM** — gratis, 24x mais RAM, 8x mais rede

---

# Plano de Evolucao Detalhado - AcessoRemoto

---

## Ideia de Negocio

**Produto**: Software de acesso remoto profissional, similar ao TeamViewer e AnyDesk.
**Nome**: AcessoRemoto (pode ser renomeado no futuro)
**Proposta**: Permitir que qualquer pessoa acesse e controle remotamente computadores Windows e celulares Android atraves da internet, usando um servidor relay intermediario.

**Modelo de funcionamento**:
1. O usuario que quer SER ACESSADO abre o app e recebe um codigo de 6 digitos
2. O usuario que quer ACESSAR digita esse codigo no app
3. O primeiro usuario aprova a conexao
4. A tela remota aparece em tempo real e pode ser controlada (mouse, teclado, toques)

**Diferenciais planejados**: Chat integrado, transferencia de arquivos, clipboard compartilhado, anotacoes na tela, gravacao de sessao, acesso autonomo (sem precisar de alguem do outro lado), multi-monitor, modo privacidade, suporte Android bidirecional.

**Inspiracao**: TeamViewer (https://www.teamviewer.com/pt-br/) e AnyDesk (https://anydesk.com/pt)

---

## Pre-requisitos e Ambiente

### Maquina de desenvolvimento (Windows)
- **OS**: Windows 11 Pro 10.0.26200
- **Usuario Windows**: `ggbzr`
- **Diretorio do projeto**: `c:\Users\ggbzr\Documents\Projetos\IA_AcessoRemoto`
- **.NET SDK**: 10.0.201 (instalado e funcionando)
- **IDE**: Visual Studio / VS Code com extensoes C#
- **Shell**: bash (Git Bash) — usar sintaxe Unix, nao Windows

### Servidor Relay (VM Oracle Cloud) — JA CONFIGURADO E RODANDO
- **IP publico**: `64.181.179.174`
- **Porta do servico**: `7890` (TCP)
- **OS**: Ubuntu 24.04 LTS, x86_64 (amd64)
- **Regiao Oracle**: sa-saopaulo-1
- **Acesso SSH**: `ssh -i "<CAMINHO_KEY>" ubuntu@64.181.179.174`
- **Chave SSH privada**: `C:\Users\ggbzr\Documents\Projetos\QuandoCrieiVMOracle\ssh-key-2026-04-04.key`
- **Binario do servidor**: `/opt/acesso-remoto/AcessoRemoto.Servidor`
- **Servico systemd**: `acesso-remoto.service` (enabled, active)
- **Firewall**: Porta 7890 aberta tanto no iptables quanto na Oracle Cloud VCN Security List

### Como acessar a VM via SSH
```bash
ssh -i "C:\Users\ggbzr\Documents\Projetos\QuandoCrieiVMOracle\ssh-key-2026-04-04.key" ubuntu@64.181.179.174
```

### Como fazer deploy do servidor na VM
```bash
# 1. Compilar para Linux x64 (self-contained, single file)
dotnet publish src/AcessoRemoto.Servidor -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:PublishTrimmed=true -o publish/ServidorLinux

# 2. Enviar para VM via SCP
scp -i "C:\Users\ggbzr\Documents\Projetos\QuandoCrieiVMOracle\ssh-key-2026-04-04.key" publish/ServidorLinux/AcessoRemoto.Servidor ubuntu@64.181.179.174:/home/ubuntu/

# 3. Na VM: parar servico, substituir binario, reiniciar
ssh -i "C:\Users\ggbzr\Documents\Projetos\QuandoCrieiVMOracle\ssh-key-2026-04-04.key" ubuntu@64.181.179.174 "sudo systemctl stop acesso-remoto && sudo mv /home/ubuntu/AcessoRemoto.Servidor /opt/acesso-remoto/ && sudo chmod +x /opt/acesso-remoto/AcessoRemoto.Servidor && sudo systemctl start acesso-remoto && sudo systemctl status acesso-remoto"
```

### Estrutura atual do projeto
```
c:\Users\ggbzr\Documents\Projetos\IA_AcessoRemoto\
├── IA_AcessoRemoto.sln                          ← Solution file
├── src\
│   ├── AcessoRemoto.Comum\                      ← Biblioteca compartilhada (protocolo, modelos)
│   │   ├── AcessoRemoto.Comum.csproj            ← net10.0
│   │   ├── TipoMensagem.cs                      ← Enum com 14 tipos de mensagem
│   │   ├── Mensagem.cs                           ← Serializacao binaria [Tipo:1B][Tam:4B][Payload:NB]
│   │   ├── ProtocoloStream.cs                    ← Leitura/escrita TCP thread-safe (SemaphoreSlim)
│   │   └── Modelos.cs                            ← DadosMouse, DadosTeclado, InfoFrame, Configuracao
│   │
│   ├── AcessoRemoto.Servidor\                    ← Servidor relay (roda na VM Oracle)
│   │   ├── AcessoRemoto.Servidor.csproj          ← net10.0, OutputType Exe
│   │   ├── Program.cs                            ← Entry point, aceita porta via args[0]
│   │   └── ServidorRelay.cs                      ← Relay bidirecional, sessoes, heartbeat
│   │
│   ├── AcessoRemoto.Cliente\                     ← App do PC que SERA ACESSADO (WinForms)
│   │   ├── AcessoRemoto.Cliente.csproj           ← net10.0-windows, WinForms
│   │   ├── Form1.cs / Form1.Designer.cs          ← UI + logica (registro, captura, simulacao)
│   │   ├── CapturaTela.cs                        ← Win32 BitBlt + JPEG compression
│   │   └── SimuladorEntrada.cs                   ← Win32 SendInput (mouse + teclado)
│   │
│   └── AcessoRemoto.Suporte\                     ← App de quem VAI ACESSAR (WinForms)
│       ├── AcessoRemoto.Suporte.csproj           ← net10.0-windows, WinForms
│       └── Form1.cs / Form1.Designer.cs          ← UI + logica (conexao, exibicao, input)
```

### Protocolo binario
Cada mensagem no TCP: `[TipoMensagem:1 byte][Tamanho:4 bytes BigEndian][Payload:N bytes]`
Tamanho maximo do payload: 10MB. Serializacao JSON via System.Text.Json para objetos, bytes crus para frames JPEG.

### Fluxo atual (ja funcionando)
```
1. Cliente conecta ao relay (TCP 7890) → envia RegistrarCliente
2. Relay gera codigo 6 digitos → envia CodigoSessao ao cliente
3. Suporte conecta ao relay → envia ConectarSuporte com codigo
4. Relay envia SolicitacaoConexao ao cliente
5. Cliente aceita → relay envia SessaoAceita para ambos
6. Cliente captura tela (BitBlt → JPEG 40%) → envia FrameTela via relay → Suporte exibe
7. Suporte envia EventoMouse/EventoTeclado → relay → Cliente executa via SendInput
8. Loop continuo ate desconexao
```

### Como testar localmente
```bash
# Terminal 1: Rodar o servidor local (opcional, pode usar o da VM)
dotnet run --project src/AcessoRemoto.Servidor

# Terminal 2: Rodar o cliente (PC que sera acessado)
dotnet run --project src/AcessoRemoto.Cliente

# Terminal 3: Rodar o suporte (PC que vai acessar)
dotnet run --project src/AcessoRemoto.Suporte
```
Para testar com o servidor da VM, os apps Cliente e Suporte ja apontam para `64.181.179.174:7890`.

### Regras de implementacao
1. **Implementar fase por fase**, na ordem numerada
2. **Compilar e testar** ao final de cada fase antes de seguir para a proxima
3. **Fazer commit** ao final de cada fase com mensagem descritiva
4. **Re-deploy do servidor** na VM sempre que o `AcessoRemoto.Servidor` for modificado
5. **Nao quebrar funcionalidade existente** — cada fase deve ser aditiva
6. Todo codigo usa C# .NET 10, namespaces file-scoped, nullable habilitado

### Fontes atuais (lidos e analisados)
- `src/AcessoRemoto.Comum/TipoMensagem.cs` (32 linhas) - enum com 14 tipos de mensagem
- `src/AcessoRemoto.Comum/Mensagem.cs` (59 linhas) - serializacao binaria [Tipo:1B][Tam:4B][Payload:NB]
- `src/AcessoRemoto.Comum/ProtocoloStream.cs` (100 linhas) - leitura/escrita TCP thread-safe
- `src/AcessoRemoto.Comum/Modelos.cs` (53 linhas) - DadosMouse, DadosTeclado, InfoFrame, Configuracao
- `src/AcessoRemoto.Cliente/Form1.cs` (306 linhas) - registro, aprovacao, captura, simulacao
- `src/AcessoRemoto.Cliente/CapturaTela.cs` (77 linhas) - captura via Win32 BitBlt + JPEG
- `src/AcessoRemoto.Cliente/SimuladorEntrada.cs` (176 linhas) - SendInput mouse/teclado
- `src/AcessoRemoto.Suporte/Form1.cs` (377 linhas) - conexao, exibicao, input forwarding
- `src/AcessoRemoto.Servidor/ServidorRelay.cs` (289 linhas) - relay bidirecional + sessoes

---

## FASE 1: App Unificado Windows

### 1.1 Criar projeto `src/AcessoRemoto.App/AcessoRemoto.App.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="..\AcessoRemoto.Comum\AcessoRemoto.Comum.csproj" />
  </ItemGroup>
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <UseWindowsForms>true</UseWindowsForms>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>
```

### 1.2 Mover `CapturaTela.cs` para `App/Win32/CapturaTela.cs`
Unica mudanca: namespace `AcessoRemoto.Cliente` -> `AcessoRemoto.App.Win32`
```csharp
// ANTES (linha 3 do arquivo original):
namespace AcessoRemoto.Cliente;
// DEPOIS:
namespace AcessoRemoto.App.Win32;
```
Todo o resto do arquivo (linhas 1-77) fica identico: DllImport, BitBlt, CapturarTelaJpeg, GetEncoder.

### 1.3 Mover `SimuladorEntrada.cs` para `App/Win32/SimuladorEntrada.cs`
Mesma mudanca de namespace:
```csharp
// ANTES (linha 3 do arquivo original):
namespace AcessoRemoto.Cliente;
// DEPOIS:
namespace AcessoRemoto.App.Win32;
```
Todo o resto (linhas 1-176) fica identico: structs INPUT/MOUSEINPUT/KEYBDINPUT, constantes, MoverMouse, MouseDown, MouseUp, ScrollMouse, SimularTecla.

### 1.4 Criar `App/Services/ServicoConexao.cs` (NOVO)
Extraido da logica duplicada entre `Cliente/Form1.cs` (linhas 8-12, 56-65, 102-160, 260-284) e `Suporte/Form1.cs` (linhas 8-15, 51-59, 100-151, 334-356).

```csharp
using System.Net.Sockets;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.Services;

public class ServicoConexao : IDisposable
{
    private TcpClient? _tcpClient;
    private ProtocoloStream? _protocolo;
    private CancellationTokenSource? _cts;

    public bool Conectado { get; private set; }
    public ProtocoloStream? Protocolo => _protocolo;

    // Eventos para a UI se inscrever (substitui os Invoke() diretos nos Form1.cs)
    public event Action<string>? OnLog;
    public event Action<string, Color>? OnStatusMudou;
    public event Action<Mensagem>? OnMensagemRecebida;
    public event Action? OnDesconectado;

    /// <summary>
    /// Conecta ao servidor relay.
    /// Extraido de Cliente/Form1.cs linhas 63-65 e Suporte/Form1.cs linhas 57-59.
    /// </summary>
    public async Task ConectarAsync(string servidor, int porta, CancellationToken ct)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _tcpClient = new TcpClient();
        await _tcpClient.ConnectAsync(servidor, porta, _cts.Token);
        _protocolo = new ProtocoloStream(_tcpClient.GetStream());
        Conectado = true;
    }

    /// <summary>
    /// Envia uma mensagem pelo protocolo.
    /// Usado em ambos Form1.cs para enviar qualquer tipo de mensagem.
    /// </summary>
    public async Task EnviarAsync(Mensagem mensagem, CancellationToken? ct = null)
    {
        if (_protocolo == null) return;
        await _protocolo.EnviarAsync(mensagem, ct ?? _cts?.Token ?? default);
    }

    /// <summary>
    /// Loop principal de recebimento de mensagens.
    /// Extraido de Cliente/Form1.cs linhas 102-160 e Suporte/Form1.cs linhas 100-151.
    /// A diferenca e que agora dispara evento OnMensagemRecebida ao inves de tratar direto.
    /// </summary>
    public async Task IniciarRecebimentoAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _protocolo != null)
            {
                var mensagem = await _protocolo.ReceberAsync(ct);
                if (mensagem == null)
                {
                    OnLog?.Invoke("Conexão com servidor perdida.");
                    break;
                }

                if (mensagem.Tipo == TipoMensagem.Heartbeat)
                    continue;

                OnMensagemRecebida?.Invoke(mensagem);

                if (mensagem.Tipo == TipoMensagem.Desconectar)
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            OnLog?.Invoke($"Erro: {ex.Message}");
        }
        finally
        {
            OnDesconectado?.Invoke();
        }
    }

    /// <summary>
    /// Desconecta e libera recursos.
    /// Extraido de Cliente/Form1.cs linhas 260-284 e Suporte/Form1.cs linhas 334-356.
    /// Codigo era identico nos dois - agora existe uma unica vez.
    /// </summary>
    public void Desconectar()
    {
        Conectado = false;
        _cts?.Cancel();
        try { _protocolo?.Dispose(); } catch { }
        try { _tcpClient?.Dispose(); } catch { }
        _protocolo = null;
        _tcpClient = null;
    }

    public void Dispose() => Desconectar();
}
```

### 1.5 Criar `App/Services/ServicoCompartilhamento.cs` (NOVO)
Extraido da logica especifica do `Cliente/Form1.cs` (linhas 42-100, 162-258).

```csharp
using AcessoRemoto.Comum;
using AcessoRemoto.App.Win32;

namespace AcessoRemoto.App.Services;

public class ServicoCompartilhamento
{
    private readonly ServicoConexao _conexao;
    private bool _suporteConectado;

    public string? CodigoSessao { get; private set; }
    public bool SuporteConectado => _suporteConectado;

    public event Action<string>? OnCodigoRecebido;
    public event Action? OnSuporteConectou;
    public event Action? OnSuporteDesconectou;
    public event Func<Task<bool>>? OnSolicitacaoConexao; // retorna true=aceitar

    public ServicoCompartilhamento(ServicoConexao conexao)
    {
        _conexao = conexao;
        _conexao.OnMensagemRecebida += TratarMensagem;
    }

    /// <summary>
    /// Registra como cliente e recebe codigo.
    /// Extraido de Cliente/Form1.cs linhas 67-89.
    /// </summary>
    public async Task RegistrarAsync(CancellationToken ct)
    {
        await _conexao.EnviarAsync(Mensagem.Simples(TipoMensagem.RegistrarCliente), ct);

        // Aguardar codigo (mesma logica de Form1.cs linhas 71-77)
        // O codigo chega via OnMensagemRecebida -> TratarMensagem
    }

    /// <summary>
    /// Trata mensagens recebidas no modo compartilhamento.
    /// Extraido de Cliente/Form1.cs linhas 115-148 (switch case).
    /// </summary>
    private async void TratarMensagem(Mensagem msg)
    {
        switch (msg.Tipo)
        {
            case TipoMensagem.CodigoSessao:
                CodigoSessao = msg.PayloadTexto;
                OnCodigoRecebido?.Invoke(CodigoSessao);
                break;

            case TipoMensagem.SolicitacaoConexao:
                // Extraido de Cliente/Form1.cs linhas 162-189
                var aceitar = OnSolicitacaoConexao != null && await OnSolicitacaoConexao.Invoke();
                var resposta = aceitar ? "aceitar" : "recusar";
                await _conexao.EnviarAsync(
                    Mensagem.DeTexto(TipoMensagem.RespostaConexao, resposta));
                break;

            case TipoMensagem.SessaoAceita:
                _suporteConectado = true;
                OnSuporteConectou?.Invoke();
                break;

            case TipoMensagem.EventoMouse:
                // Extraido de Cliente/Form1.cs linhas 224-250
                TratarEventoMouse(msg);
                break;

            case TipoMensagem.EventoTeclado:
                // Extraido de Cliente/Form1.cs linhas 252-258
                TratarEventoTeclado(msg);
                break;

            case TipoMensagem.Desconectar:
                _suporteConectado = false;
                OnSuporteDesconectou?.Invoke();
                break;
        }
    }

    /// <summary>
    /// Loop de envio de frames.
    /// Extraido INTEGRALMENTE de Cliente/Form1.cs linhas 191-222.
    /// </summary>
    public async Task EnviarFramesAsync(CancellationToken ct,
        int qualidade = Configuracao.QualidadeJpegPadrao,
        int intervaloMs = Configuracao.IntervaloCapturaMs)
    {
        while (!ct.IsCancellationRequested && _suporteConectado)
        {
            try
            {
                var (dados, largura, altura) = CapturaTela.CapturarTelaJpeg(qualidade);

                var info = new InfoFrame
                {
                    LarguraOriginal = largura,
                    AlturaOriginal = altura,
                    Qualidade = qualidade
                };
                await _conexao.EnviarAsync(
                    Mensagem.DeJson(TipoMensagem.SolicitarFrame, info), ct);
                await _conexao.EnviarAsync(
                    Mensagem.DeBytes(TipoMensagem.FrameTela, dados), ct);

                await Task.Delay(intervaloMs, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception) { await Task.Delay(1000, ct); }
        }
    }

    /// <summary>
    /// Identico a Cliente/Form1.cs linhas 224-250.
    /// </summary>
    private void TratarEventoMouse(Mensagem mensagem)
    {
        var dados = mensagem.PayloadJson<DadosMouse>();
        if (dados == null) return;

        switch (dados.Evento)
        {
            case "Move": SimuladorEntrada.MoverMouse(dados.X, dados.Y); break;
            case "LeftDown": SimuladorEntrada.MouseDown(dados.X, dados.Y, "Left"); break;
            case "LeftUp": SimuladorEntrada.MouseUp(dados.X, dados.Y, "Left"); break;
            case "RightDown": SimuladorEntrada.MouseDown(dados.X, dados.Y, "Right"); break;
            case "RightUp": SimuladorEntrada.MouseUp(dados.X, dados.Y, "Right"); break;
            case "Scroll": SimuladorEntrada.ScrollMouse(dados.ScrollDelta); break;
        }
    }

    /// <summary>
    /// Identico a Cliente/Form1.cs linhas 252-258.
    /// </summary>
    private void TratarEventoTeclado(Mensagem mensagem)
    {
        var dados = mensagem.PayloadJson<DadosTeclado>();
        if (dados == null) return;
        SimuladorEntrada.SimularTecla(dados.CodigoTecla, dados.Pressionada);
    }
}
```

### 1.6 Criar `App/Services/ServicoVisualizacao.cs` (NOVO)
Extraido da logica especifica do `Suporte/Form1.cs` (linhas 30-98, 153-332).

```csharp
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.Services;

public class ServicoVisualizacao
{
    private readonly ServicoConexao _conexao;
    private int _frameCount;
    private DateTime _ultimoFps = DateTime.UtcNow;

    public bool Conectado { get; private set; }
    public int TelaRemotaLargura { get; private set; }
    public int TelaRemotaAltura { get; private set; }

    public event Action<byte[]>? OnFrameRecebido;
    public event Action<int>? OnFpsAtualizado;
    public event Action<int, int>? OnResolucaoAtualizada;
    public event Action? OnClienteDesconectou;

    public ServicoVisualizacao(ServicoConexao conexao)
    {
        _conexao = conexao;
        _conexao.OnMensagemRecebida += TratarMensagem;
    }

    /// <summary>
    /// Conecta como suporte usando codigo de 6 digitos.
    /// Extraido de Suporte/Form1.cs linhas 62-77.
    /// </summary>
    public async Task ConectarComoSuporteAsync(string codigo, CancellationToken ct)
    {
        await _conexao.EnviarAsync(
            Mensagem.DeTexto(TipoMensagem.ConectarSuporte, codigo), ct);
    }

    /// <summary>
    /// Trata mensagens no modo visualizacao.
    /// Extraido de Suporte/Form1.cs linhas 113-139 (switch case).
    /// </summary>
    private void TratarMensagem(Mensagem msg)
    {
        switch (msg.Tipo)
        {
            case TipoMensagem.SessaoAceita:
                Conectado = true;
                break;

            case TipoMensagem.SessaoRecusada:
                throw new Exception(msg.PayloadTexto);

            case TipoMensagem.SolicitarFrame:
                // Extraido de Suporte/Form1.cs linhas 116-121
                var info = msg.PayloadJson<InfoFrame>();
                if (info != null)
                {
                    TelaRemotaLargura = info.LarguraOriginal;
                    TelaRemotaAltura = info.AlturaOriginal;
                    OnResolucaoAtualizada?.Invoke(info.LarguraOriginal, info.AlturaOriginal);
                }
                break;

            case TipoMensagem.FrameTela:
                // Extraido de Suporte/Form1.cs linhas 124-125
                OnFrameRecebido?.Invoke(msg.Payload);
                ContarFps();
                break;

            case TipoMensagem.Desconectar:
                Conectado = false;
                OnClienteDesconectou?.Invoke();
                break;
        }
    }

    /// <summary>
    /// Envia evento de mouse para o PC remoto.
    /// Usado por FormTelaRemota nos eventos PicTela_MouseMove/Down/Up/Wheel.
    /// Simplifica Suporte/Form1.cs linhas 223-306 (4 metodos) em um unico metodo.
    /// </summary>
    public async Task EnviarEventoMouseAsync(DadosMouse dados)
    {
        if (!Conectado) return;
        try
        {
            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoMouse, dados));
        }
        catch { }
    }

    /// <summary>
    /// Envia evento de teclado para o PC remoto.
    /// Simplifica Suporte/Form1.cs linhas 308-332.
    /// </summary>
    public async Task EnviarEventoTecladoAsync(DadosTeclado dados)
    {
        if (!Conectado) return;
        try
        {
            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoTeclado, dados));
        }
        catch { }
    }

    /// <summary>
    /// Calcula posicao relativa do mouse sobre a imagem (modo Zoom do PictureBox).
    /// Extraido INTEGRALMENTE de Suporte/Form1.cs linhas 193-221.
    /// </summary>
    public static (double x, double y)? CalcularPosicaoRelativa(
        int mouseX, int mouseY, int imgW, int imgH, int boxW, int boxH)
    {
        double ratioX = (double)boxW / imgW;
        double ratioY = (double)boxH / imgH;
        double ratio = Math.Min(ratioX, ratioY);

        int realW = (int)(imgW * ratio);
        int realH = (int)(imgH * ratio);
        int offsetX = (boxW - realW) / 2;
        int offsetY = (boxH - realH) / 2;

        if (mouseX < offsetX || mouseX >= offsetX + realW ||
            mouseY < offsetY || mouseY >= offsetY + realH)
            return null;

        double relX = (double)(mouseX - offsetX) / realW;
        double relY = (double)(mouseY - offsetY) / realH;

        return (Math.Clamp(relX, 0, 1), Math.Clamp(relY, 0, 1));
    }

    /// <summary>
    /// Contador de FPS. Extraido de Suporte/Form1.cs linhas 177-185.
    /// </summary>
    private void ContarFps()
    {
        _frameCount++;
        var agora = DateTime.UtcNow;
        if ((agora - _ultimoFps).TotalSeconds >= 1)
        {
            var fps = _frameCount;
            _frameCount = 0;
            _ultimoFps = agora;
            OnFpsAtualizado?.Invoke(fps);
        }
    }
}
```

### 1.7 Criar `App/UI/FormTelaRemota.cs` (NOVO)
Janela separada que abre quando o suporte conecta. Contem o PictureBox e handlers de input.
Baseado na UI do `Suporte/Form1.Designer.cs` (linhas 189-208) e eventos do `Suporte/Form1.cs` (linhas 223-332).

```csharp
using AcessoRemoto.Comum;
using AcessoRemoto.App.Services;

namespace AcessoRemoto.App.UI;

public class FormTelaRemota : Form
{
    private readonly ServicoVisualizacao _visualizacao;
    private PictureBox _picTela;
    private CheckBox _chkControle;
    private Label _lblFps;
    private ToolStrip _toolbar;

    public FormTelaRemota(ServicoVisualizacao visualizacao)
    {
        _visualizacao = visualizacao;
        InitUI();
        WireEvents();
    }

    private void InitUI()
    {
        Text = "Acesso Remoto - Tela Remota";
        ClientSize = new Size(1100, 700);
        BackColor = Color.FromArgb(30, 30, 46);
        KeyPreview = true;

        // Toolbar (inspirada em Suporte/Form1.Designer.cs linhas 41-157)
        _toolbar = new ToolStrip { /* ... botoes da toolbar ... */ };

        _chkControle = new CheckBox
        {
            Text = "Controle Remoto", Checked = true,
            ForeColor = Color.White
        };

        _lblFps = new Label
        {
            Text = "", AutoSize = true,
            ForeColor = Color.FromArgb(166, 173, 200)
        };

        // PictureBox (identico a Suporte/Form1.Designer.cs linhas 190-200)
        _picTela = new PictureBox
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(24, 24, 37),
            SizeMode = PictureBoxSizeMode.Zoom,
            Cursor = Cursors.Cross
        };

        Controls.Add(_picTela);
        // ... adicionar toolbar e status bar
    }

    private void WireEvents()
    {
        _visualizacao.OnFrameRecebido += ExibirFrame;
        _visualizacao.OnFpsAtualizado += fps =>
            Invoke(() => _lblFps.Text = $"FPS: {fps}");
        _visualizacao.OnClienteDesconectou += () =>
            Invoke(() => { MessageBox.Show("Cliente desconectou."); Close(); });

        // Eventos de mouse (simplificados vs Suporte/Form1.cs linhas 223-306)
        _picTela.MouseMove += async (s, e) => await EnviarMouse(e, "Move");
        _picTela.MouseDown += async (s, e) => await EnviarMouse(e, e.Button switch {
            MouseButtons.Left => "LeftDown", MouseButtons.Right => "RightDown",
            MouseButtons.Middle => "MiddleDown", _ => "LeftDown" });
        _picTela.MouseUp += async (s, e) => await EnviarMouse(e, e.Button switch {
            MouseButtons.Left => "LeftUp", MouseButtons.Right => "RightUp",
            MouseButtons.Middle => "MiddleUp", _ => "LeftUp" });
        _picTela.MouseWheel += async (s, e) =>
        {
            if (!_chkControle.Checked) return;
            var pos = ServicoVisualizacao.CalcularPosicaoRelativa(
                e.X, e.Y, _picTela.Image?.Width ?? 1, _picTela.Image?.Height ?? 1,
                _picTela.ClientSize.Width, _picTela.ClientSize.Height);
            if (pos == null) return;
            await _visualizacao.EnviarEventoMouseAsync(new DadosMouse
                { X = pos.Value.x, Y = pos.Value.y, Evento = "Scroll", ScrollDelta = e.Delta });
        };

        // Teclado (identico a Suporte/Form1.cs linhas 308-332)
        KeyDown += async (s, e) =>
        {
            if (!_chkControle.Checked) return;
            await _visualizacao.EnviarEventoTecladoAsync(
                new DadosTeclado { CodigoTecla = (int)e.KeyCode, Pressionada = true });
            e.Handled = true;
        };
        KeyUp += async (s, e) =>
        {
            if (!_chkControle.Checked) return;
            await _visualizacao.EnviarEventoTecladoAsync(
                new DadosTeclado { CodigoTecla = (int)e.KeyCode, Pressionada = false });
            e.Handled = true;
        };
    }

    private async Task EnviarMouse(MouseEventArgs e, string evento)
    {
        if (!_chkControle.Checked || _picTela.Image == null) return;
        var pos = ServicoVisualizacao.CalcularPosicaoRelativa(
            e.X, e.Y, _picTela.Image.Width, _picTela.Image.Height,
            _picTela.ClientSize.Width, _picTela.ClientSize.Height);
        if (pos == null) return;
        await _visualizacao.EnviarEventoMouseAsync(
            new DadosMouse { X = pos.Value.x, Y = pos.Value.y, Evento = evento });
    }

    /// <summary>
    /// Exibe frame JPEG. Extraido de Suporte/Form1.cs linhas 153-188.
    /// </summary>
    private void ExibirFrame(byte[] dadosJpeg)
    {
        try
        {
            using var ms = new MemoryStream(dadosJpeg);
            var novaImagem = Image.FromStream(ms);
            Invoke(() =>
            {
                var antiga = _picTela.Image;
                _picTela.Image = novaImagem;
                antiga?.Dispose();
            });
        }
        catch { }
    }
}
```

### 1.8 Criar `App/UI/PainelCompartilhar.cs` (UserControl - lado esquerdo)
Baseado na UI do `Cliente/Form1.Designer.cs` (linhas 124-217) e logica do `Cliente/Form1.cs` (linhas 42-100).

```csharp
using AcessoRemoto.App.Services;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.UI;

public class PainelCompartilhar : UserControl
{
    private ServicoConexao? _conexao;
    private ServicoCompartilhamento? _compartilhamento;
    private CancellationTokenSource? _cts;

    private Button _btnGerar;
    private Button _btnEncerrar;
    private Label _lblCodigo;
    private Label _lblStatus;

    // Servidor/porta vem do FormPrincipal
    public Func<(string servidor, int porta)>? ObterConfigServidor;

    public PainelCompartilhar() { InitUI(); }

    private void InitUI()
    {
        // Layout identico ao lado esquerdo do mockup TeamViewer
        // Botao "Gerar Codigo", label grande para codigo, status, botao encerrar
        // ... (construcao dos controles WinForms)
    }

    private async void BtnGerar_Click(object? sender, EventArgs e)
    {
        var (servidor, porta) = ObterConfigServidor!();
        _cts = new CancellationTokenSource();
        _conexao = new ServicoConexao();
        _compartilhamento = new ServicoCompartilhamento(_conexao);

        _compartilhamento.OnCodigoRecebido += codigo =>
            Invoke(() => _lblCodigo.Text = codigo);
        _compartilhamento.OnSuporteConectou += () =>
        {
            Invoke(() => _lblStatus.Text = "Suporte conectado!");
            _ = Task.Run(() => _compartilhamento.EnviarFramesAsync(_cts.Token));
        };
        _compartilhamento.OnSolicitacaoConexao += () =>
        {
            var result = DialogResult.None;
            Invoke(() => result = MessageBox.Show(
                "Suporte deseja conectar. Permitir?", "Solicitacao",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question));
            return Task.FromResult(result == DialogResult.Yes);
        };

        await _conexao.ConectarAsync(servidor, porta, _cts.Token);
        await _compartilhamento.RegistrarAsync(_cts.Token);
        _ = Task.Run(() => _conexao.IniciarRecebimentoAsync(_cts.Token));
    }
}
```

### 1.9 Criar `App/UI/PainelConectar.cs` (UserControl - lado direito)
Baseado na UI do `Suporte/Form1.Designer.cs` (linhas 88-121) e logica do `Suporte/Form1.cs` (linhas 30-98).

```csharp
using AcessoRemoto.App.Services;

namespace AcessoRemoto.App.UI;

public class PainelConectar : UserControl
{
    private ServicoConexao? _conexao;
    private ServicoVisualizacao? _visualizacao;

    private TextBox _txtCodigo;
    private Button _btnConectar;
    private Label _lblStatus;

    public Func<(string servidor, int porta)>? ObterConfigServidor;

    private async void BtnConectar_Click(object? sender, EventArgs e)
    {
        var codigo = _txtCodigo.Text.Trim();
        if (codigo.Length != 6) { /* erro */ return; }

        var (servidor, porta) = ObterConfigServidor!();
        _conexao = new ServicoConexao();
        _visualizacao = new ServicoVisualizacao(_conexao);

        await _conexao.ConectarAsync(servidor, porta, CancellationToken.None);
        await _visualizacao.ConectarComoSuporteAsync(codigo, CancellationToken.None);
        _ = Task.Run(() => _conexao.IniciarRecebimentoAsync(CancellationToken.None));

        // Aguardar SessaoAceita e abrir janela remota
        // (tratado via evento OnMensagemRecebida -> ServicoVisualizacao)
        var formRemota = new FormTelaRemota(_visualizacao);
        formRemota.Show();
    }
}
```

### 1.10 Criar `App/UI/FormPrincipal.cs` (tela principal)
```csharp
namespace AcessoRemoto.App.UI;

public class FormPrincipal : Form
{
    private TextBox _txtServidor;
    private TextBox _txtPorta;
    private PainelCompartilhar _painelCompartilhar;
    private PainelConectar _painelConectar;

    public FormPrincipal()
    {
        Text = "Acesso Remoto";
        ClientSize = new Size(700, 550);
        BackColor = Color.FromArgb(30, 30, 46);
        ForeColor = Color.White;
        StartPosition = FormStartPosition.CenterScreen;

        // Servidor config (topo)
        _txtServidor = new TextBox { Text = "64.181.179.174" };
        _txtPorta = new TextBox { Text = "7890" };

        // Dois paineis lado a lado
        _painelCompartilhar = new PainelCompartilhar();
        _painelConectar = new PainelConectar();

        // Ambos compartilham a config do servidor
        _painelCompartilhar.ObterConfigServidor = ObterConfig;
        _painelConectar.ObterConfigServidor = ObterConfig;

        // ... layout dos controles
    }

    private (string servidor, int porta) ObterConfig()
        => (_txtServidor.Text.Trim(), int.Parse(_txtPorta.Text.Trim()));
}
```

### 1.11 `App/Program.cs`
```csharp
using AcessoRemoto.App.UI;

Application.SetHighDpiMode(HighDpiMode.SystemAware);
Application.EnableVisualStyles();
Application.SetCompatibleTextRenderingDefault(false);
Application.Run(new FormPrincipal());
```

### 1.12 Remover projetos antigos
- Remover `AcessoRemoto.Cliente` da solution
- Remover `AcessoRemoto.Suporte` da solution
- Manter as pastas como referencia historica (ou deletar)

### Verificacao Fase 1
```bash
dotnet run --project src/AcessoRemoto.App   # instancia 1 - gerar codigo
dotnet run --project src/AcessoRemoto.App   # instancia 2 - conectar com codigo
```

---

## FASE 2: TLS/SSL

### 2.1 Modificar `src/AcessoRemoto.Comum/ProtocoloStream.cs`
```csharp
// ANTES (linhas 1, 10, 14):
using System.Net.Sockets;
private readonly NetworkStream _stream;
public ProtocoloStream(NetworkStream stream)

// DEPOIS:
using System.IO;  // Stream esta em System.IO
private readonly Stream _stream;
public ProtocoloStream(Stream stream)
```
Nenhuma outra mudanca necessaria. Os metodos `ReadAsync`, `WriteAsync`, `FlushAsync` existem em `Stream` (classe base). `NetworkStream` herda de `Stream`, entao todo codigo existente continua funcionando.

### 2.2 Criar `src/AcessoRemoto.Comum/TlsHelper.cs` (NOVO)
```csharp
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace AcessoRemoto.Comum;

public static class TlsHelper
{
    /// <summary>
    /// Wrap do lado CLIENTE: envolve NetworkStream com SslStream.
    /// Valida certificado do servidor por thumbprint.
    /// </summary>
    public static async Task<SslStream> EnvolverComoClienteAsync(
        NetworkStream networkStream, string targetHost,
        string? thumbprintEsperado = null, CancellationToken ct = default)
    {
        var sslStream = new SslStream(networkStream, leaveInnerStreamOpen: false,
            (sender, cert, chain, errors) =>
            {
                // Se thumbprint configurado, validar por pinning
                if (!string.IsNullOrEmpty(thumbprintEsperado) && cert != null)
                    return cert.GetCertHashString()
                        .Equals(thumbprintEsperado, StringComparison.OrdinalIgnoreCase);

                // Caso contrario, aceitar qualquer certificado (dev/self-signed)
                return true;
            });

        await sslStream.AuthenticateAsClientAsync(
            new SslClientAuthenticationOptions
            {
                TargetHost = targetHost,
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls13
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
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls13
            }, ct);

        return sslStream;
    }

    /// <summary>
    /// Gera certificado self-signed e salva como PFX.
    /// Usado na primeira execucao do servidor.
    /// </summary>
    public static X509Certificate2 GerarCertificadoAutoAssinado(string cn = "AcessoRemoto")
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var req = new CertificateRequest($"CN={cn}",
            rsa, System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(5));
        return cert;
    }
}
```

### 2.3 Modificar `src/AcessoRemoto.Servidor/ServidorRelay.cs`
```csharp
// ADICIONAR campo no construtor:
private readonly X509Certificate2? _certificado;

public ServidorRelay(int porta = Configuracao.PortaPadrao, X509Certificate2? certificado = null)
{
    _porta = porta;
    _certificado = certificado;
}

// MODIFICAR TratarConexaoAsync (linha 67):
// ANTES:
var stream = new ProtocoloStream(tcpClient.GetStream());
// DEPOIS:
var networkStream = tcpClient.GetStream();
Stream streamFinal = networkStream;
if (_certificado != null)
{
    streamFinal = await TlsHelper.EnvolverComoServidorAsync(networkStream, _certificado, ct);
}
var stream = new ProtocoloStream(streamFinal);
```

### 2.4 Modificar `src/AcessoRemoto.Servidor/Program.cs`
```csharp
// ADICIONAR apos a logica de porta (linha 13):
X509Certificate2? certificado = null;
var certPath = args.Length > 1 ? args[1] : "/opt/acesso-remoto/cert.pfx";
if (File.Exists(certPath))
{
    var certPassword = args.Length > 2 ? args[2] : "";
    certificado = new X509Certificate2(certPath, certPassword);
    Console.WriteLine($"[SERVIDOR] Certificado TLS carregado: {certPath}");
}
else
{
    Console.WriteLine("[SERVIDOR] Sem certificado TLS - gerando auto-assinado...");
    certificado = TlsHelper.GerarCertificadoAutoAssinado();
    Console.WriteLine($"[SERVIDOR] Thumbprint: {certificado.GetCertHashString()}");
}

var servidor = new ServidorRelay(porta, certificado);
```

### 2.5 Modificar `App/Services/ServicoConexao.cs`
```csharp
// MODIFICAR ConectarAsync:
public async Task ConectarAsync(string servidor, int porta, CancellationToken ct,
    string? thumbprintTls = null)
{
    _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    _tcpClient = new TcpClient();
    await _tcpClient.ConnectAsync(servidor, porta, _cts.Token);

    var networkStream = _tcpClient.GetStream();
    var sslStream = await TlsHelper.EnvolverComoClienteAsync(
        networkStream, servidor, thumbprintTls, _cts.Token);
    _protocolo = new ProtocoloStream(sslStream);

    Conectado = true;
}
```

### 2.6 Re-deploy do servidor na VM
```bash
# Recompilar com TLS
dotnet publish src/AcessoRemoto.Servidor -c Release -r linux-x64 --self-contained \
  -p:PublishSingleFile=true -p:PublishTrimmed=true -o publish/ServidorLinux

# Enviar para VM
scp -i "<KEY>" publish/ServidorLinux/AcessoRemoto.Servidor ubuntu@64.181.179.174:/home/ubuntu/

# Na VM: atualizar binario
ssh ubuntu@64.181.179.174 "sudo systemctl stop acesso-remoto && \
  sudo mv /home/ubuntu/AcessoRemoto.Servidor /opt/acesso-remoto/ && \
  sudo chmod +x /opt/acesso-remoto/AcessoRemoto.Servidor && \
  sudo systemctl start acesso-remoto"
```

### Verificacao Fase 2
- Wireshark na porta 7890: dados devem aparecer como TLS, nao texto plano
- Teste funcional: app conecta normalmente com TLS

---

## FASE 3: Performance

### 3.1 Adicionar `ConfiguracaoCaptura` em `Modelos.cs`
```csharp
// ADICIONAR apos a classe Configuracao (linha 53):
public class ConfiguracaoCaptura
{
    public int QualidadeJpeg { get; set; } = Configuracao.QualidadeJpegPadrao; // 40
    public int IntervaloMs { get; set; } = Configuracao.IntervaloCapturaMs;     // 150
    public double EscalaResolucao { get; set; } = 0.5;                          // 50%
    public bool DeltaHabilitado { get; set; } = true;
}
```

### 3.2 Deteccao de delta em `CapturaTela.cs`
```csharp
// ADICIONAR campo estatico para hash do frame anterior:
private static int _hashAnterior;

/// <summary>
/// Captura tela e retorna null se nao mudou (delta detection).
/// Calcula hash simples dos pixels para detectar mudanca.
/// </summary>
public static (byte[] dados, int largura, int altura)? CapturarTelaJpegComDelta(
    int qualidade = 40, double escala = 0.5)
{
    var bounds = Screen.PrimaryScreen!.Bounds;
    using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);

    // ... mesmo codigo de captura BitBlt existente (linhas 33-55) ...

    // Calcular hash rapido para detectar mudanca
    var lockBits = bitmap.LockBits(
        new Rectangle(0, 0, bitmap.Width, bitmap.Height),
        ImageLockMode.ReadOnly, bitmap.PixelFormat);
    int hash = 0;
    unsafe
    {
        // Amostragem: ler 1 pixel a cada 100 para hash rapido
        byte* ptr = (byte*)lockBits.Scan0;
        int totalBytes = lockBits.Stride * lockBits.Height;
        for (int i = 0; i < totalBytes; i += 300)
            hash = HashCode.Combine(hash, ptr[i]);
    }
    bitmap.UnlockBits(lockBits);

    if (hash == _hashAnterior)
        return null; // Tela nao mudou

    _hashAnterior = hash;

    // Redimensionar com escala configuravel (antes era fixo /2)
    int novaLargura = (int)(bounds.Width * escala);
    int novaAltura = (int)(bounds.Height * escala);
    using var redimensionado = new Bitmap(bitmap, novaLargura, novaAltura);

    // JPEG encoding (identico ao existente linhas 63-68)
    using var ms = new MemoryStream();
    var encoder = GetEncoder(ImageFormat.Jpeg);
    var encoderParams = new EncoderParameters(1);
    encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)qualidade);
    redimensionado.Save(ms, encoder!, encoderParams);

    return (ms.ToArray(), bounds.Width, bounds.Height);
}
```

### 3.3 Qualidade adaptativa em `ServicoCompartilhamento.cs`
```csharp
// MODIFICAR EnviarFramesAsync para usar ConfiguracaoCaptura e auto-ajuste:
public async Task EnviarFramesAsync(CancellationToken ct, ConfiguracaoCaptura config)
{
    var sw = new System.Diagnostics.Stopwatch();

    while (!ct.IsCancellationRequested && _suporteConectado)
    {
        try
        {
            sw.Restart();

            var resultado = config.DeltaHabilitado
                ? CapturaTela.CapturarTelaJpegComDelta(config.QualidadeJpeg, config.EscalaResolucao)
                : CapturaTela.CapturarTelaJpeg(config.QualidadeJpeg);

            if (resultado == null)
            {
                // Tela nao mudou - esperar e tentar novamente
                await Task.Delay(config.IntervaloMs, ct);
                continue;
            }

            var (dados, largura, altura) = resultado.Value;

            var info = new InfoFrame { LarguraOriginal = largura, AlturaOriginal = altura,
                Qualidade = config.QualidadeJpeg };
            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.SolicitarFrame, info), ct);
            await _conexao.EnviarAsync(Mensagem.DeBytes(TipoMensagem.FrameTela, dados), ct);

            sw.Stop();

            // AUTO-AJUSTE: se envio demora mais que o intervalo, reduzir qualidade
            if (sw.ElapsedMilliseconds > config.IntervaloMs && config.QualidadeJpeg > 15)
                config.QualidadeJpeg -= 5;
            else if (sw.ElapsedMilliseconds < config.IntervaloMs / 2 && config.QualidadeJpeg < 90)
                config.QualidadeJpeg += 2;

            var espera = Math.Max(0, config.IntervaloMs - (int)sw.ElapsedMilliseconds);
            await Task.Delay(espera, ct);
        }
        catch (OperationCanceledException) { break; }
        catch { await Task.Delay(1000, ct); }
    }
}
```

### 3.4 Throttle de mouse em `ServicoVisualizacao.cs`
```csharp
// ADICIONAR campo:
private DateTime _ultimoMouseMove = DateTime.MinValue;

// MODIFICAR EnviarEventoMouseAsync:
public async Task EnviarEventoMouseAsync(DadosMouse dados)
{
    if (!Conectado) return;

    // Throttle: limitar MouseMove a 60Hz (16ms entre eventos)
    if (dados.Evento == "Move")
    {
        var agora = DateTime.UtcNow;
        if ((agora - _ultimoMouseMove).TotalMilliseconds < 16)
            return;
        _ultimoMouseMove = agora;
    }

    try
    {
        await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoMouse, dados));
    }
    catch { }
}
```

### 3.5 Sliders de qualidade no `PainelCompartilhar`
```csharp
// ADICIONAR controles:
private TrackBar _trkQualidade;  // 10-95, default 40
private TrackBar _trkFps;        // 1-30, default 7
private Label _lblQualidade;
private Label _lblFpsAlvo;

// Os valores alimentam ConfiguracaoCaptura que e passado para EnviarFramesAsync
```

### Verificacao Fase 3
- Deixar tela parada 5s > observar no log que frames param de ser enviados
- Mover janela > frames voltam
- Testar com conexao lenta > qualidade reduz automaticamente

---

## FASE 3.5: Codec Nativo (DXGI Desktop Duplication + H.264 via Media Foundation)

**Objetivo**: substituir o pipeline JPEG-por-frame da Fase 3 por um pipeline de video real (mesmo tipo usado por TeamViewer/AnyDesk), eliminando a necessidade de sliders manuais de qualidade. Ganhos esperados: **10-50x menos banda**, CPU bem menor (GPU encoda), latencia menor, zero configuracao pelo usuario final.

Esta fase e **opcional mas recomendada** antes de seguir para as fases cosmeticas (Chat, Clipboard, etc). Complexidade ~10x maior que a Fase 3 atual.

### 3.5.1 Captura via DXGI Desktop Duplication

Substituir `BitBlt` em `src/AcessoRemoto.App/Win32/CapturaTela.cs` pela API **IDXGIOutputDuplication** (Windows 8+). Ganhos automaticos:

- **Dirty rects**: o Windows informa exatamente quais retangulos mudaram desde o frame anterior. Nao precisamos do hash amostrado que foi feito na Fase 3.
- **Move rects**: deteccao de scroll/janelas arrastadas (o SO da o offset, copia no encoder em vez de recodificar).
- **Captura em GPU**: a textura ja esta em VRAM como `ID3D11Texture2D`, pronta para alimentar o encoder.
- **Cursor de hardware separado**: o cursor vem como metadado, permitindo sobrepor do lado Suporte sem recodificar.

Dependencia: **Vortice.Windows** (successor mantido do SharpDX). Adicionar via NuGet:

```xml
<PackageReference Include="Vortice.DXGI" Version="3.*" />
<PackageReference Include="Vortice.Direct3D11" Version="3.*" />
<PackageReference Include="Vortice.MediaFoundation" Version="3.*" />
```

Novo arquivo `src/AcessoRemoto.App/Video/CapturaDxgi.cs`:

```csharp
public sealed class CapturaDxgi : IDisposable
{
    private ID3D11Device _device = null!;
    private ID3D11DeviceContext _context = null!;
    private IDXGIOutputDuplication _duplication = null!;

    public void Inicializar()
    {
        // D3D11CreateDevice > EnumAdapters > output.DuplicateOutput
    }

    /// <summary>Retorna a textura + dirty rects + move rects do proximo frame.</summary>
    public FrameCapturado? CapturarProximoFrame(int timeoutMs = 100) { /* AcquireNextFrame */ }

    public void Dispose() { /* liberar COM */ }
}

public class FrameCapturado
{
    public ID3D11Texture2D Textura { get; init; } = null!;
    public RawRect[] DirtyRects { get; init; } = Array.Empty<RawRect>();
    public (RawRect origem, RawPoint destino)[] MoveRects { get; init; } = Array.Empty<(RawRect, RawPoint)>();
    public long Timestamp { get; init; }
}
```

Fallback: se `AcquireNextFrame` retornar `DXGI_ERROR_ACCESS_LOST` ou GPU indisponivel, cair para o `BitBlt` existente da Fase 3 (degrada gracioso).

### 3.5.2 Encoder H.264 via Media Foundation

Novo arquivo `src/AcessoRemoto.App/Video/EncoderH264.cs`. Usa **SinkWriter** da Media Foundation — API nativa Windows, sem dependencia externa alem do Vortice como wrapper COM.

```csharp
public sealed class EncoderH264 : IDisposable
{
    private IMFSinkWriter _writer = null!;
    private int _streamIndex;
    private long _ptsAtual;

    public event Action<byte[], bool>? OnNalUnit; // bytes, ehKeyframe

    public void Inicializar(int largura, int altura, int fps, int bitrateKbps)
    {
        // MFCreateSinkWriterFromURL(null, ...) + custom IMFByteStream em memoria
        // Output: MFVideoFormat_H264, profile Baseline, GOP = fps (1s), 0 B-frames
        // Input: MFVideoFormat_NV12 (DXGI -> NV12 via VideoProcessor)
    }

    public void EncodarTextura(ID3D11Texture2D textura, long tsMicros) { /* WriteSample */ }

    public void ForcarKeyframe() { /* SetInputProperty CODECAPI_AVEncVideoForceKeyFrame */ }

    public void AjustarBitrate(int novoBitrateKbps) { /* SetInputProperty CODECAPI_AVEncCommonMeanBitRate */ }

    public void Dispose() { /* Finalize + Release */ }
}
```

Configuracao:
- **Perfil**: `H264Profile.Baseline` — compatibilidade maxima, sem B-frames.
- **GOP**: igual ao FPS (keyframe por segundo) — balanco entre banda e capacidade de resync.
- **Bitrate inicial**: 1 Mbps. Ajustado em tempo real pelo controle de congestionamento (3.5.5).
- **Latencia**: `CODECAPI_AVLowLatencyMode = true`.
- **Hardware**: `MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = true` -> NVENC/QuickSync/VCE automaticamente.

O encoder expoe os **NAL units** via evento `OnNalUnit(byte[] dados, bool ehKeyframe)`. O `ServicoCompartilhamento` pega esses bytes e envia via `TipoMensagem.FrameVideo`.

### 3.5.3 Decoder H.264 no Suporte

Novo arquivo `src/AcessoRemoto.App/Video/DecoderH264.cs`. Usa **MFTransform** (H.264 decoder) com saida em `ID3D11Texture2D`.

```csharp
public sealed class DecoderH264 : IDisposable
{
    private IMFTransform _decoder = null!;
    public event Action<ID3D11Texture2D>? OnFrameDecodificado;

    public void Inicializar() { /* CoCreateInstance CLSID_MSH264DecoderMFT + DX11 bind */ }
    public void AlimentarNal(byte[] nalUnits) { /* ProcessInput > ProcessOutput */ }
    public void Dispose() { }
}
```

Renderizacao: trocar o `PictureBox` em `FormTelaRemota` por um controle custom que desenha a textura via **Direct2D/Direct3D**. Elimina o overhead de `PictureBox.Image = Bitmap.FromStream(...)` a cada frame (que hoje e o gargalo de CPU do Suporte).

Opcao simplificada (se Direct2D for muito invasivo): usar `SwapChainPanel` / `D3DImage` em WPF host, ou renderizar para `IntPtr` e usar `Graphics.DrawImageUnscaled`.

### 3.5.4 Protocolo — novos tipos de mensagem

Em [TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs):

```csharp
public enum TipoMensagem : byte
{
    // ... existentes ...
    FrameVideo = 21,         // payload = NAL units H.264 (delta ou keyframe)
    SolicitarKeyframe = 22,  // Suporte pede IDR (reconexao, resync apos perda)
    AckFrame = 23,           // Suporte confirma recebimento (controle de congestionamento)
    CapacidadesSuporte = 24, // handshake: quais codecs o Suporte suporta
}
```

Negociacao no handshake:
1. Suporte envia `CapacidadesSuporte { h264: true, jpeg: true }` logo apos `ConectarSuporte`.
2. Cliente responde escolhendo o melhor comum: H.264 se ambos suportam, senao cai para `FrameTela` (JPEG) da Fase 3.
3. Garantia de compatibilidade retroativa: clientes/suportes antigos continuam funcionando via JPEG.

Em [Modelos.cs](src/AcessoRemoto.Comum/Modelos.cs):

```csharp
public class CapacidadesSuporte
{
    public bool H264 { get; set; }
    public bool Jpeg { get; set; } = true;
    public int LarguraMaxima { get; set; }
    public int AlturaMaxima { get; set; }
}

public class DadosAckFrame
{
    public int NumeroFrame { get; set; }
    public long EnviadoEm { get; set; }    // epoch micros (Cliente preencheu)
    public long RecebidoEm { get; set; }   // epoch micros (Suporte preenche)
}
```

### 3.5.5 Controle de congestionamento real (bye-bye sliders)

Substituir o auto-ajuste da Fase 3 (que mede `elapsed > intervalo` localmente, um proxy fraco) por um loop baseado em **RTT + perda**, estilo WebRTC/BBR:

- Cliente envia cada `FrameVideo` com `numeroFrame` sequencial e `enviadoEm` (timestamp epoch micros).
- Suporte responde com `AckFrame` apos renderizar, preenchendo `recebidoEm`.
- Cliente mantem janela deslizante de 1s com:
  - **RTT medio** = media de `recebidoEm - enviadoEm`.
  - **Taxa de perda** = frames sem ack na janela.
- A cada 500ms, ajusta bitrate do encoder:

```csharp
if (rttMs > 150 || perda > 0.02)
    bitrateKbps = Math.Max(200, (int)(bitrateKbps * 0.85));
else if (rttMs < 80 && perda == 0)
    bitrateKbps = Math.Min(tetoKbps, (int)(bitrateKbps * 1.05));
encoder.AjustarBitrate(bitrateKbps);
```

- Em caso de perda detectada (ack faltando apos 500ms), Suporte envia `SolicitarKeyframe` e Cliente chama `encoder.ForcarKeyframe()`.
- `tetoKbps` default = 5 Mbps (usuario pode mudar em um unico campo "Qualidade maxima" nas configuracoes, se quiser).

Como isso elimina os sliders da Fase 3: o sistema converge sozinho em ~1 segundo para a melhor qualidade que a rede aguenta. Os tres sliders (qualidade/FPS/escala) podem ser **escondidos atras de um "Modo Avancado"** ou removidos de vez.

### 3.5.6 Loop de envio reescrito em `ServicoCompartilhamento`

```csharp
public async Task EnviarVideoAsync(CancellationToken ct, CapacidadesSuporte caps)
{
    using var captura = new CapturaDxgi();
    captura.Inicializar();
    using var encoder = new EncoderH264();
    encoder.Inicializar(largura, altura, fps: 30, bitrateKbps: 1000);

    int numeroFrame = 0;
    encoder.OnNalUnit += async (dados, ehKeyframe) =>
    {
        var cabecalho = new CabecalhoFrameVideo
        {
            Numero = numeroFrame++,
            EnviadoEm = AgoraMicros(),
            EhKeyframe = ehKeyframe
        };
        await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.FrameVideo, cabecalho), ct);
        await _conexao.EnviarAsync(Mensagem.DeBytes(TipoMensagem.FrameVideo, dados), ct);
    };

    while (!ct.IsCancellationRequested && _suporteConectado)
    {
        var frame = captura.CapturarProximoFrame(timeoutMs: 100);
        if (frame == null) continue; // nada mudou
        encoder.EncodarTextura(frame.Textura, frame.Timestamp);
    }
}
```

Note: o `while` nao dorme — o DXGI bloqueia em `AcquireNextFrame` ate ter mudanca, o que e **o comportamento ideal** (zero CPU em tela estatica, reage instantaneamente quando algo muda).

### 3.5.7 Arquivos afetados (resumo)

| Arquivo | Mudanca |
|---|---|
| `src/AcessoRemoto.App/AcessoRemoto.App.csproj` | NuGet Vortice.* |
| `src/AcessoRemoto.App/Video/CapturaDxgi.cs` | **novo** |
| `src/AcessoRemoto.App/Video/EncoderH264.cs` | **novo** |
| `src/AcessoRemoto.App/Video/DecoderH264.cs` | **novo** |
| `src/AcessoRemoto.App/Video/RenderizadorD2D.cs` | **novo** (ou solucao alternativa) |
| `src/AcessoRemoto.App/Services/ServicoCompartilhamento.cs` | novo `EnviarVideoAsync` + negociacao |
| `src/AcessoRemoto.App/Services/ServicoVisualizacao.cs` | receber NAL, alimentar decoder, enviar AckFrame |
| `src/AcessoRemoto.App/UI/FormTelaRemota.cs` | render via Direct2D |
| `src/AcessoRemoto.App/UI/PainelCompartilhar.cs` | esconder/remover sliders |
| `src/AcessoRemoto.Comum/TipoMensagem.cs` | 4 novos tipos |
| `src/AcessoRemoto.Comum/Modelos.cs` | `CapacidadesSuporte`, `DadosAckFrame`, `CabecalhoFrameVideo` |

### 3.5.8 Riscos e contrapontos

- **Complexidade**: 2-3 dias de trabalho contra as ~2h da Fase 3 atual. Exige COM interop cuidadoso e debug de encoder/decoder.
- **Dependencia**: Vortice.Windows e mantido mas adiciona ~5 MB ao binario publicado.
- **Compatibilidade**: DXGI Duplication requer Windows 8+ (OK). Hardware encoder nao e universal — GPUs muito antigas caem para encoder software da Media Foundation (CPU maior).
- **UAC/Protected Content**: DXGI Duplication nao captura janelas com DRM (Netflix fullscreen, etc) — retornam tela preta. Comportamento conhecido e igual ao TeamViewer.
- **Fallback obrigatorio**: manter o caminho JPEG da Fase 3 como backup para maquinas sem suporte.
- **Futuro Android (Fases 14/15)**: H.264 e perfeito — MediaCodec decoda nativo na JVM e codifica via `MediaProjection + MediaCodec`. Protocolo ja fica pronto.

### 3.5.9 Verificacao Fase 3.5

- **Tela estatica 30s**: trafego proximo de zero (so keyframes a cada 1s, ~20 KB cada).
- **Video YouTube fullscreen**: ~1-2 Mbps com qualidade visivelmente superior ao JPEG Q40.
- **Latencia mouse**: tempo entre clicar no Suporte e ver o efeito no Cliente < 100ms em LAN, < 200ms em WAN boa.
- **CPU Cliente**: < 10% com tela dinamica (vs ~25% hoje com JPEG via BitBlt).
- **Banda vs Fase 3**: reducao >=80% no cenario (b) "janela sendo arrastada" e >=50% no cenario (c) "video fullscreen".
- **Fallback**: desligar GPU encoder hardware (via regedit) e confirmar que encoder software ainda funciona, com CPU maior.
- **Compatibilidade retroativa**: rodar Cliente novo (H.264) contra Suporte antigo (so JPEG) e confirmar que negociacao cai para JPEG sem erro.

---

## FASE 4: Chat Integrado

### 4.1 Adicionar `DadosChat` em `Modelos.cs`
```csharp
public class DadosChat
{
    public string Remetente { get; set; } = "";
    public string Texto { get; set; } = "";
    public DateTime Hora { get; set; } = DateTime.UtcNow;
}
```

### 4.2 Criar `App/Services/ServicoChat.cs` (NOVO)
```csharp
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.Services;

public class ServicoChat
{
    private readonly ServicoConexao _conexao;
    private readonly string _nomeLocal;

    public event Action<DadosChat>? OnMensagemRecebida;

    public ServicoChat(ServicoConexao conexao, string nomeLocal = "Eu")
    {
        _conexao = conexao;
        _nomeLocal = nomeLocal;
        _conexao.OnMensagemRecebida += msg =>
        {
            if (msg.Tipo == TipoMensagem.MensagemChat)
            {
                var chat = msg.PayloadJson<DadosChat>();
                if (chat != null) OnMensagemRecebida?.Invoke(chat);
            }
        };
    }

    public async Task EnviarMensagemAsync(string texto)
    {
        var dados = new DadosChat
        {
            Remetente = _nomeLocal,
            Texto = texto,
            Hora = DateTime.UtcNow
        };
        await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.MensagemChat, dados));
        OnMensagemRecebida?.Invoke(dados); // exibir localmente tambem
    }
}
```

### 4.3 Painel de chat no `FormPrincipal` e `FormTelaRemota`
```csharp
// Componente reutilizavel:
public class PainelChat : UserControl
{
    private RichTextBox _txtMensagens;
    private TextBox _txtInput;
    private Button _btnEnviar;
    private ServicoChat? _chat;

    public void Vincular(ServicoChat chat)
    {
        _chat = chat;
        _chat.OnMensagemRecebida += msg =>
            Invoke(() => _txtMensagens.AppendText(
                $"[{msg.Hora:HH:mm}] {msg.Remetente}: {msg.Texto}\n"));
    }

    private async void BtnEnviar_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_txtInput.Text) || _chat == null) return;
        await _chat.EnviarMensagemAsync(_txtInput.Text);
        _txtInput.Clear();
    }
}
```

Zero mudancas no servidor - ele ja faz relay de `MensagemChat(40)` automaticamente no `RelayUnidirecionalAsync` (linha 223 de ServidorRelay.cs).

---

## FASE 5: Clipboard Compartilhado

### 5.1 Adicionar tipos em `TipoMensagem.cs`
```csharp
// ADICIONAR:
ClipboardSync = 50,
```

### 5.2 Adicionar modelo em `Modelos.cs`
```csharp
public class DadosClipboard
{
    public string Tipo { get; set; } = "Texto"; // "Texto" ou "Imagem"
    public string? ConteudoTexto { get; set; }
    public byte[]? ConteudoImagem { get; set; } // PNG bytes
}
```

### 5.3 Criar `App/Win32/ClipboardMonitor.cs` (NOVO)
```csharp
using System.Runtime.InteropServices;

namespace AcessoRemoto.App.Win32;

/// <summary>
/// Monitora mudancas no clipboard do Windows usando Win32 API.
/// Mais eficiente que polling - recebe notificacao nativa.
/// </summary>
public class ClipboardMonitor : NativeWindow, IDisposable
{
    [DllImport("user32.dll")]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    private const int WM_CLIPBOARDUPDATE = 0x031D;

    public event Action? OnClipboardMudou;

    public ClipboardMonitor()
    {
        CreateHandle(new CreateParams());
        AddClipboardFormatListener(Handle);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_CLIPBOARDUPDATE)
            OnClipboardMudou?.Invoke();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        RemoveClipboardFormatListener(Handle);
        DestroyHandle();
    }
}
```

### 5.4 Criar `App/Services/ServicoClipboard.cs` (NOVO)
```csharp
using AcessoRemoto.Comum;
using AcessoRemoto.App.Win32;

namespace AcessoRemoto.App.Services;

public class ServicoClipboard : IDisposable
{
    private readonly ServicoConexao _conexao;
    private readonly ClipboardMonitor _monitor;
    private string _ultimoHash = "";
    private bool _habilitado = true;
    private bool _atualizandoRemoto; // evitar loop infinito

    public bool Habilitado { get => _habilitado; set => _habilitado = value; }

    public ServicoClipboard(ServicoConexao conexao)
    {
        _conexao = conexao;
        _monitor = new ClipboardMonitor();
        _monitor.OnClipboardMudou += OnClipboardLocalMudou;
        _conexao.OnMensagemRecebida += OnMensagemRecebida;
    }

    /// <summary>
    /// Clipboard local mudou -> enviar para o outro lado.
    /// </summary>
    private async void OnClipboardLocalMudou()
    {
        if (!_habilitado || _atualizandoRemoto) return;

        try
        {
            var dados = new DadosClipboard();

            if (Clipboard.ContainsText())
            {
                dados.Tipo = "Texto";
                dados.ConteudoTexto = Clipboard.GetText();
            }
            else if (Clipboard.ContainsImage())
            {
                dados.Tipo = "Imagem";
                using var img = Clipboard.GetImage();
                using var ms = new MemoryStream();
                img.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                if (ms.Length > 5 * 1024 * 1024) return; // max 5MB
                dados.ConteudoImagem = ms.ToArray();
            }
            else return;

            // Evitar enviar duplicata
            var hash = dados.ConteudoTexto?.GetHashCode().ToString()
                ?? dados.ConteudoImagem?.Length.ToString() ?? "";
            if (hash == _ultimoHash) return;
            _ultimoHash = hash;

            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.ClipboardSync, dados));
        }
        catch { }
    }

    /// <summary>
    /// Recebeu clipboard do outro lado -> setar localmente.
    /// </summary>
    private void OnMensagemRecebida(Mensagem msg)
    {
        if (msg.Tipo != TipoMensagem.ClipboardSync || !_habilitado) return;

        var dados = msg.PayloadJson<DadosClipboard>();
        if (dados == null) return;

        _atualizandoRemoto = true;
        try
        {
            if (dados.Tipo == "Texto" && dados.ConteudoTexto != null)
                Clipboard.SetText(dados.ConteudoTexto);
            else if (dados.Tipo == "Imagem" && dados.ConteudoImagem != null)
            {
                using var ms = new MemoryStream(dados.ConteudoImagem);
                var img = Image.FromStream(ms);
                Clipboard.SetImage(img);
            }
        }
        catch { }
        finally
        {
            _atualizandoRemoto = false;
        }
    }

    public void Dispose() => _monitor.Dispose();
}
```

---

## FASE 6: Transferencia de Arquivos

### 6.1 Novos tipos em `TipoMensagem.cs`
```csharp
ArquivoInicio = 60,
ArquivoDados = 61,
ArquivoFim = 62,
ArquivoCancelar = 63,
ListarDiretorio = 64,
ConteudoDiretorio = 65,
```

### 6.2 Novos modelos em `Modelos.cs`
```csharp
public class DadosArquivoInicio
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Nome { get; set; } = "";
    public long Tamanho { get; set; }
    public string HashSHA256 { get; set; } = "";
    public int TotalChunks { get; set; }
}

public class DadosArquivoChunk
{
    public string Id { get; set; } = "";
    public int Indice { get; set; }
    public byte[] Dados { get; set; } = [];
}

public class DadosArquivoFim
{
    public string Id { get; set; } = "";
    public bool Sucesso { get; set; }
}

public class SolicitacaoDiretorio
{
    public string Caminho { get; set; } = "";
}

public class ItemDiretorio
{
    public string Nome { get; set; } = "";
    public long Tamanho { get; set; }
    public bool EhPasta { get; set; }
    public DateTime DataModificacao { get; set; }
}

public class RespostaDiretorio
{
    public string Caminho { get; set; } = "";
    public List<ItemDiretorio> Itens { get; set; } = [];
}
```

### 6.3 Criar `App/Services/ServicoTransferenciaArquivos.cs` (NOVO)
```csharp
using System.Security.Cryptography;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.Services;

public class ServicoTransferenciaArquivos
{
    private readonly ServicoConexao _conexao;
    private const int CHUNK_SIZE = 64 * 1024; // 64KB por chunk

    public event Action<string, int, int>? OnProgresso; // (id, chunkAtual, totalChunks)
    public event Action<string, string>? OnTransferenciaConcluida; // (id, caminhoLocal)
    public event Action<RespostaDiretorio>? OnDiretorioRecebido;

    // Transferencias em andamento (recebimento)
    private readonly Dictionary<string, (FileStream stream, DadosArquivoInicio info, string caminho)>
        _recebendo = new();

    public ServicoTransferenciaArquivos(ServicoConexao conexao)
    {
        _conexao = conexao;
        _conexao.OnMensagemRecebida += TratarMensagem;
    }

    /// <summary>
    /// Envia arquivo dividido em chunks de 64KB.
    /// </summary>
    public async Task EnviarArquivoAsync(string caminhoLocal, CancellationToken ct)
    {
        var fileInfo = new FileInfo(caminhoLocal);
        var totalChunks = (int)Math.Ceiling((double)fileInfo.Length / CHUNK_SIZE);
        var id = Guid.NewGuid().ToString();

        // Calcular hash SHA256
        using var hashStream = File.OpenRead(caminhoLocal);
        var hashBytes = await SHA256.HashDataAsync(hashStream, ct);
        var hashHex = Convert.ToHexString(hashBytes);

        // Enviar inicio
        var inicio = new DadosArquivoInicio
        {
            Id = id, Nome = fileInfo.Name, Tamanho = fileInfo.Length,
            HashSHA256 = hashHex, TotalChunks = totalChunks
        };
        await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.ArquivoInicio, inicio), ct);

        // Enviar chunks
        using var fs = File.OpenRead(caminhoLocal);
        var buffer = new byte[CHUNK_SIZE];
        for (int i = 0; i < totalChunks; i++)
        {
            var lido = await fs.ReadAsync(buffer, ct);
            var chunk = new DadosArquivoChunk
            {
                Id = id, Indice = i, Dados = buffer[..lido]
            };
            await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.ArquivoDados, chunk), ct);
            OnProgresso?.Invoke(id, i + 1, totalChunks);
        }

        // Enviar fim
        await _conexao.EnviarAsync(
            Mensagem.DeJson(TipoMensagem.ArquivoFim, new DadosArquivoFim { Id = id, Sucesso = true }), ct);
    }

    /// <summary>
    /// Solicita listagem de diretorio remoto.
    /// </summary>
    public async Task SolicitarDiretorioAsync(string caminho)
    {
        await _conexao.EnviarAsync(
            Mensagem.DeJson(TipoMensagem.ListarDiretorio,
                new SolicitacaoDiretorio { Caminho = caminho }));
    }

    private void TratarMensagem(Mensagem msg)
    {
        switch (msg.Tipo)
        {
            case TipoMensagem.ArquivoInicio:
                var inicio = msg.PayloadJson<DadosArquivoInicio>();
                if (inicio == null) return;
                var destino = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    inicio.Nome);
                var fs = new FileStream(destino, FileMode.Create);
                _recebendo[inicio.Id] = (fs, inicio, destino);
                break;

            case TipoMensagem.ArquivoDados:
                var chunk = msg.PayloadJson<DadosArquivoChunk>();
                if (chunk == null || !_recebendo.ContainsKey(chunk.Id)) return;
                var (stream, info, _) = _recebendo[chunk.Id];
                stream.Write(chunk.Dados);
                OnProgresso?.Invoke(chunk.Id, chunk.Indice + 1, info.TotalChunks);
                break;

            case TipoMensagem.ArquivoFim:
                var fim = msg.PayloadJson<DadosArquivoFim>();
                if (fim == null || !_recebendo.ContainsKey(fim.Id)) return;
                var (s, _, caminho) = _recebendo[fim.Id];
                s.Dispose();
                _recebendo.Remove(fim.Id);
                OnTransferenciaConcluida?.Invoke(fim.Id, caminho);
                break;

            case TipoMensagem.ListarDiretorio:
                var sol = msg.PayloadJson<SolicitacaoDiretorio>();
                if (sol == null) return;
                ResponderListagemDiretorio(sol.Caminho);
                break;

            case TipoMensagem.ConteudoDiretorio:
                var dir = msg.PayloadJson<RespostaDiretorio>();
                if (dir != null) OnDiretorioRecebido?.Invoke(dir);
                break;
        }
    }

    private async void ResponderListagemDiretorio(string caminho)
    {
        try
        {
            var dirInfo = new DirectoryInfo(caminho);
            var itens = new List<ItemDiretorio>();

            foreach (var d in dirInfo.GetDirectories())
                itens.Add(new ItemDiretorio { Nome = d.Name, EhPasta = true,
                    DataModificacao = d.LastWriteTime });
            foreach (var f in dirInfo.GetFiles())
                itens.Add(new ItemDiretorio { Nome = f.Name, Tamanho = f.Length,
                    DataModificacao = f.LastWriteTime });

            var resposta = new RespostaDiretorio { Caminho = caminho, Itens = itens };
            await _conexao.EnviarAsync(
                Mensagem.DeJson(TipoMensagem.ConteudoDiretorio, resposta));
        }
        catch { }
    }
}
```

### 6.4 Criar `App/UI/FormFileManager.cs` (NOVO)
Janela com dois paineis ListView (local e remoto) + botoes Enviar/Receber + barra de progresso.
Layout descrito na fase 6 do plano anterior.

---

## FASE 7: Reconexao Automatica

### 7.1 Novos tipos em `TipoMensagem.cs`
```csharp
ReconectarCliente = 10,
TokenReconexao = 11,
```

### 7.2 Modificar `Sessao` em `ServidorRelay.cs`
```csharp
public class Sessao
{
    // ... campos existentes ...
    public string TokenReconexao { get; set; } = Guid.NewGuid().ToString();
    public bool ClienteDesconectado { get; set; }
    public DateTime UltimaAtividade { get; set; } = DateTime.UtcNow;
}
```

### 7.3 Modificar `RegistrarClienteAsync` no servidor
```csharp
// ADICIONAR apos enviar codigo (linha 115):
await stream.EnviarAsync(
    Mensagem.DeTexto(TipoMensagem.TokenReconexao, sessao.TokenReconexao), ct);
```

### 7.4 Adicionar handler `ReconectarCliente` em `TratarConexaoAsync`
```csharp
case TipoMensagem.ReconectarCliente:
    var token = mensagem.PayloadTexto;
    var sessaoReconectar = _sessoes.Values
        .FirstOrDefault(s => s.TokenReconexao == token && s.ClienteDesconectado);
    if (sessaoReconectar != null)
    {
        sessaoReconectar.Cliente = tcpClient;
        sessaoReconectar.StreamCliente = stream;
        sessaoReconectar.ClienteDesconectado = false;
        // Retomar relay
        await stream.EnviarAsync(Mensagem.Simples(TipoMensagem.SessaoAceita), ct);
        if (sessaoReconectar.Suporte != null)
            await RelayBidirecionalAsync(sessaoReconectar, ct);
    }
    break;
```

### 7.5 Grace period em `RelayUnidirecionalAsync`
```csharp
// Quando cliente desconecta, ao inves de remover:
if (direcao.StartsWith("Cliente"))
{
    sessao.ClienteDesconectado = true;
    // Notificar suporte
    try { await destino.EnviarAsync(
        Mensagem.DeTexto(TipoMensagem.Erro, "Cliente desconectou temporariamente"), ct); }
    catch { }
    // Aguardar grace period (2 min)
    await Task.Delay(TimeSpan.FromMinutes(2), ct);
    if (sessao.ClienteDesconectado)
        break; // nao reconectou, encerrar de vez
}
```

### 7.6 Reconexao no `ServicoConexao.cs`
```csharp
private string? _tokenReconexao;

public event Action<int, int>? OnTentativaReconexao; // (tentativa, maxTentativas)

private async Task ReconectarAsync(string servidor, int porta, string? thumbprintTls)
{
    int maxTentativas = 5;
    int intervaloMs = 2000;

    for (int i = 0; i < maxTentativas; i++)
    {
        OnTentativaReconexao?.Invoke(i + 1, maxTentativas);
        await Task.Delay(intervaloMs);
        intervaloMs = Math.Min(intervaloMs * 2, 30000); // backoff exponencial

        try
        {
            _tcpClient = new TcpClient();
            await _tcpClient.ConnectAsync(servidor, porta);
            var ns = _tcpClient.GetStream();
            var ssl = await TlsHelper.EnvolverComoClienteAsync(ns, servidor, thumbprintTls);
            _protocolo = new ProtocoloStream(ssl);

            await _protocolo.EnviarAsync(
                Mensagem.DeTexto(TipoMensagem.ReconectarCliente, _tokenReconexao!));
            Conectado = true;
            return; // sucesso
        }
        catch { }
    }
    OnLog?.Invoke("Reconexão falhou após todas as tentativas.");
}
```

---

## FASE 8: Multi-Monitor

### 8.1 Novo tipo em `TipoMensagem.cs`
```csharp
InfoMonitores = 22,
```

### 8.2 Novo modelo em `Modelos.cs`
```csharp
public class DadosMonitor
{
    public int Indice { get; set; }
    public string Nome { get; set; } = "";
    public int Largura { get; set; }
    public int Altura { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public bool EPrimario { get; set; }
}
```

### 8.3 Adicionar campo `IndiceMonitor` em `InfoFrame`
```csharp
public class InfoFrame
{
    // ... existentes ...
    public int IndiceMonitor { get; set; } = -1; // -1 = todos
}
```

### 8.4 Modificar `CapturaTela.cs` para suportar monitor especifico
```csharp
public static (byte[] dados, int largura, int altura) CapturarTelaJpeg(
    int qualidade = 40, int indiceMonitor = 0)
{
    var telas = Screen.AllScreens;
    Rectangle bounds;

    if (indiceMonitor < 0 || indiceMonitor >= telas.Length)
    {
        // Capturar todos os monitores (bounding box total)
        bounds = telas.Aggregate(Rectangle.Empty,
            (acc, s) => Rectangle.Union(acc, s.Bounds));
    }
    else
    {
        bounds = telas[indiceMonitor].Bounds;
    }

    // ... resto do codigo de captura usando bounds ...
}

public static List<DadosMonitor> ListarMonitores()
{
    return Screen.AllScreens.Select((s, i) => new DadosMonitor
    {
        Indice = i, Nome = s.DeviceName,
        Largura = s.Bounds.Width, Altura = s.Bounds.Height,
        X = s.Bounds.X, Y = s.Bounds.Y,
        EPrimario = s.Primary
    }).ToList();
}
```

### 8.5 Toolbar com botoes de monitor no `FormTelaRemota`
```csharp
// Ao receber InfoMonitores, criar botoes dinamicamente na toolbar:
foreach (var mon in monitores)
{
    var btn = new ToolStripButton($"Monitor {mon.Indice + 1}");
    btn.Click += (s, e) => _monitorSelecionado = mon.Indice;
    _toolbar.Items.Add(btn);
}
```

---

## FASE 9: Modo Privacidade

### 9.1 Novo tipo: `ModoPrivacidade = 70`

### 9.2 Criar `App/Win32/ModoPrivacidade.cs` (NOVO)
```csharp
using System.Runtime.InteropServices;

namespace AcessoRemoto.App.Win32;

public class ModoPrivacidade
{
    [DllImport("user32.dll")]
    private static extern bool BlockInput(bool fBlockIt);

    private readonly List<Form> _telasPretas = new();
    private bool _ativo;

    public void Ativar()
    {
        if (_ativo) return;
        _ativo = true;

        // Criar form preto fullscreen em cada monitor
        foreach (var tela in Screen.AllScreens)
        {
            var form = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                BackColor = Color.Black,
                TopMost = true,
                StartPosition = FormStartPosition.Manual,
                Bounds = tela.Bounds,
                ShowInTaskbar = false
            };

            var label = new Label
            {
                Text = "Sessao de acesso remoto em andamento...",
                ForeColor = Color.Gray, AutoSize = true,
                Font = new Font("Segoe UI", 14F),
                Location = new Point(tela.Bounds.Width / 2 - 200, tela.Bounds.Height / 2)
            };
            form.Controls.Add(label);
            form.Show();
            _telasPretas.Add(form);
        }

        // Bloquear input (requer admin)
        try { BlockInput(true); } catch { }
    }

    public void Desativar()
    {
        if (!_ativo) return;
        _ativo = false;

        try { BlockInput(false); } catch { }

        foreach (var form in _telasPretas)
        {
            form.Close();
            form.Dispose();
        }
        _telasPretas.Clear();
    }
}
```

---

## FASE 10: Gravacao de Sessao

### 10.1 Criar `App/Services/ServicoGravacao.cs` (NOVO)
```csharp
namespace AcessoRemoto.App.Services;

public class ServicoGravacao : IDisposable
{
    private readonly string _pastaGravacoes;
    private string? _caminhoAtual;
    private FileStream? _arquivo;
    private BinaryWriter? _writer;
    private DateTime _inicioGravacao;
    private bool _gravando;

    public bool Gravando => _gravando;

    public ServicoGravacao()
    {
        _pastaGravacoes = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AcessoRemoto", "Gravacoes");
        Directory.CreateDirectory(_pastaGravacoes);
    }

    public void Iniciar(string codigoSessao)
    {
        var nomeArquivo = $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{codigoSessao}.arec";
        _caminhoAtual = Path.Combine(_pastaGravacoes, nomeArquivo);
        _arquivo = new FileStream(_caminhoAtual, FileMode.Create);
        _writer = new BinaryWriter(_arquivo);

        // Header do formato
        _writer.Write("AREC"); // magic
        _writer.Write(1);       // versao
        _writer.Write(DateTime.UtcNow.ToBinary());

        _inicioGravacao = DateTime.UtcNow;
        _gravando = true;
    }

    public void GravarFrame(byte[] jpegData, int largura, int altura)
    {
        if (!_gravando || _writer == null) return;

        var elapsed = (DateTime.UtcNow - _inicioGravacao).TotalMilliseconds;
        _writer.Write((long)elapsed);  // timestamp relativo
        _writer.Write(largura);
        _writer.Write(altura);
        _writer.Write(jpegData.Length);
        _writer.Write(jpegData);
    }

    public void Parar()
    {
        _gravando = false;
        _writer?.Dispose();
        _arquivo?.Dispose();
    }

    public void Dispose() => Parar();
}
```

---

## FASE 11: Acesso Autonomo

### 11.1 Novo tipo: `AcessoAutonomo = 71`

### 11.2 Criar `App/Services/ServicoAcessoAutonomo.cs` (NOVO)
```csharp
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AcessoRemoto.App.Services;

public class ServicoAcessoAutonomo
{
    private readonly string _configPath;

    public bool Habilitado { get; private set; }

    public ServicoAcessoAutonomo()
    {
        _configPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AcessoRemoto", "autonomo.json");
    }

    public void DefinirSenha(string senha)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(senha), salt, 100000,
            HashAlgorithmName.SHA256, 32);

        var config = new { Salt = Convert.ToBase64String(salt),
            Hash = Convert.ToBase64String(hash), Habilitado = true };
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
        File.WriteAllText(_configPath, JsonSerializer.Serialize(config));
        Habilitado = true;
    }

    public bool ValidarSenha(string senha)
    {
        if (!File.Exists(_configPath)) return false;
        var json = JsonDocument.Parse(File.ReadAllText(_configPath));
        var salt = Convert.FromBase64String(json.RootElement.GetProperty("Salt").GetString()!);
        var hashEsperado = json.RootElement.GetProperty("Hash").GetString()!;

        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(senha), salt, 100000,
            HashAlgorithmName.SHA256, 32);

        return Convert.ToBase64String(hash) == hashEsperado;
    }
}
```

### 11.3 System Tray no `FormPrincipal`
```csharp
private NotifyIcon _trayIcon;

// No construtor:
_trayIcon = new NotifyIcon
{
    Icon = SystemIcons.Application,
    Text = "Acesso Remoto",
    Visible = true,
    ContextMenuStrip = new ContextMenuStrip()
};
_trayIcon.ContextMenuStrip.Items.Add("Abrir", null, (s, e) => { Show(); WindowState = FormWindowState.Normal; });
_trayIcon.ContextMenuStrip.Items.Add("Sair", null, (s, e) => Application.Exit());

// Minimizar para tray ao fechar:
protected override void OnFormClosing(FormClosingEventArgs e)
{
    if (_acessoAutonomo.Habilitado && e.CloseReason == CloseReason.UserClosing)
    {
        e.Cancel = true;
        Hide();
        _trayIcon.ShowBalloonTip(2000, "Acesso Remoto",
            "Rodando em segundo plano. Acesso autonomo ativo.", ToolTipIcon.Info);
    }
}
```

---

## FASE 12: Reinicio Remoto

### 12.1 Novo tipo: `ReinicioRemoto = 72`

### 12.2 Criar `App/Win32/GerenciadorSistema.cs` (NOVO)
```csharp
using Microsoft.Win32;
using System.Diagnostics;

namespace AcessoRemoto.App.Win32;

public static class GerenciadorSistema
{
    private const string REG_KEY = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string REG_NAME = "AcessoRemotoReconexao";

    public static void ReiniciarComReconexao(string tokenReconexao)
    {
        // Salvar token para reconexao apos reboot
        var tokenPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AcessoRemoto", "reconexao_token.txt");
        File.WriteAllText(tokenPath, tokenReconexao);

        // Registrar para auto-start apos reboot
        var exePath = Environment.ProcessPath!;
        using var key = Registry.CurrentUser.OpenSubKey(REG_KEY, true)!;
        key.SetValue(REG_NAME, $"\"{exePath}\" --reconectar");

        // Reiniciar
        Process.Start("shutdown", "/r /t 5 /c \"Reinicio remoto solicitado\"");
    }

    public static string? VerificarReconexaoPendente()
    {
        var tokenPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AcessoRemoto", "reconexao_token.txt");

        if (!File.Exists(tokenPath)) return null;
        var token = File.ReadAllText(tokenPath);
        File.Delete(tokenPath);

        // Limpar auto-start
        using var key = Registry.CurrentUser.OpenSubKey(REG_KEY, true)!;
        key.DeleteValue(REG_NAME, false);

        return token;
    }
}
```

---

## FASE 13: Whiteboard / Anotacoes

### 13.1 Novo tipo: `Anotacao = 80`

### 13.2 Novo modelo em `Modelos.cs`
```csharp
public class DadosAnotacao
{
    public string Tipo { get; set; } = "Linha"; // Linha, Seta, Circulo, Retangulo, Texto, Limpar
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public string Cor { get; set; } = "#FF0000";
    public int Espessura { get; set; } = 3;
    public string? Texto { get; set; }
}
```

### 13.3 Overlay transparente no `FormTelaRemota`
```csharp
// Adicionar panel transparente sobre o PictureBox:
private Panel _overlayAnotacoes;
private List<DadosAnotacao> _anotacoes = new();
private bool _modoAnotacao;

// Desenhar anotacoes:
private void OverlayPaint(object? sender, PaintEventArgs e)
{
    foreach (var a in _anotacoes)
    {
        var cor = ColorTranslator.FromHtml(a.Cor);
        using var pen = new Pen(cor, a.Espessura);
        var bounds = _picTela.ClientSize;

        int x1 = (int)(a.X1 * bounds.Width);
        int y1 = (int)(a.Y1 * bounds.Height);
        int x2 = (int)(a.X2 * bounds.Width);
        int y2 = (int)(a.Y2 * bounds.Height);

        switch (a.Tipo)
        {
            case "Linha": e.Graphics.DrawLine(pen, x1, y1, x2, y2); break;
            case "Circulo": e.Graphics.DrawEllipse(pen, x1, y1, x2-x1, y2-y1); break;
            case "Retangulo": e.Graphics.DrawRectangle(pen, x1, y1, x2-x1, y2-y1); break;
            case "Texto":
                using (var font = new Font("Segoe UI", 14))
                    e.Graphics.DrawString(a.Texto, font, new SolidBrush(cor), x1, y1);
                break;
        }
    }
}
```

---

## FASE 14: App Android (MAUI)

### 14.1 Criar `src/AcessoRemoto.Mobile/AcessoRemoto.Mobile.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-android</TargetFramework>
    <OutputType>Exe</OutputType>
    <UseMaui>true</UseMaui>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\AcessoRemoto.Comum\AcessoRemoto.Comum.csproj" />
  </ItemGroup>
</Project>
```

### 14.2 Reutilizar servicos
- `ServicoConexao` - reutilizar 100% (puro .NET, sem deps Windows)
- `ServicoVisualizacao` - reutilizar 100% (envia/recebe mensagens)
- `ServicoChat` - reutilizar 100%
- `ServicoTransferenciaArquivos` - reutilizar 100%

### 14.3 Criar `Controls/TouchInputHandler.cs` (NOVO)
```csharp
namespace AcessoRemoto.Mobile.Controls;

public class TouchInputHandler
{
    private readonly Services.ServicoVisualizacao _visualizacao;
    private DateTime _ultimoTap;
    private Point _ultimaPosicao;

    public async void OnTap(double xRel, double yRel)
    {
        // Tap = click esquerdo
        await _visualizacao.EnviarEventoMouseAsync(
            new DadosMouse { X = xRel, Y = yRel, Evento = "LeftDown" });
        await Task.Delay(50);
        await _visualizacao.EnviarEventoMouseAsync(
            new DadosMouse { X = xRel, Y = yRel, Evento = "LeftUp" });
    }

    public async void OnLongPress(double xRel, double yRel)
    {
        // Tap longo = click direito
        await _visualizacao.EnviarEventoMouseAsync(
            new DadosMouse { X = xRel, Y = yRel, Evento = "RightDown" });
        await Task.Delay(50);
        await _visualizacao.EnviarEventoMouseAsync(
            new DadosMouse { X = xRel, Y = yRel, Evento = "RightUp" });
    }

    public async void OnPan(double xRel, double yRel)
    {
        // Arrastar = mover mouse
        await _visualizacao.EnviarEventoMouseAsync(
            new DadosMouse { X = xRel, Y = yRel, Evento = "Move" });
    }

    public async void OnScroll(double xRel, double yRel, int delta)
    {
        await _visualizacao.EnviarEventoMouseAsync(
            new DadosMouse { X = xRel, Y = yRel, Evento = "Scroll", ScrollDelta = delta });
    }
}
```

### 14.4 Paginas MAUI (XAML)
- `PaginaConectar.xaml` - campos servidor/porta/codigo + botao conectar
- `PaginaTelaRemota.xaml` - Image com gestos touch + toolbar
- `PaginaChat.xaml` - CollectionView + Entry + Button

### Verificacao Fase 14
```bash
dotnet build src/AcessoRemoto.Mobile -t:Run -f net10.0-android
```
Ou gerar APK e instalar no celular.

---

## FASE 15: Android como Host (Acesso Remoto AO Celular)

A Fase 14 permite usar o celular como **controlador** (acessar PCs). Esta fase permite que o celular seja **acessado remotamente** — igual ao TeamViewer QuickSupport / AnyDesk Android.

### Arquitetura Android Host

```
[PC com App Windows] ←→ [Servidor Relay] ←→ [Celular Android sendo acessado]
                                                 ├── MediaProjection (captura tela)
                                                 ├── AccessibilityService (simula toques)
                                                 └── ServicoConexao (reutilizado)
```

### 15.1 Novo tipo em `TipoMensagem.cs`
```csharp
RegistrarClienteAndroid = 12, // Identifica que o host e Android (para o servidor saber)
```

### 15.2 Criar `src/AcessoRemoto.Mobile/Services/ServicoCapturaTela.cs` (NOVO)
Usa `MediaProjection` API do Android para capturar a tela do celular.

```csharp
using Android.App;
using Android.Content;
using Android.Hardware.Display;
using Android.Media;
using Android.Media.Projection;
using Android.Graphics;
using Android.Views;
using AcessoRemoto.Comum;

namespace AcessoRemoto.Mobile.Services;

/// <summary>
/// Captura a tela do Android via MediaProjection API.
/// Requer que o usuario aceite o dialog do sistema na primeira vez.
/// Equivalente ao CapturaTela.cs do Windows (que usa BitBlt).
/// </summary>
public class ServicoCapturaTela : IDisposable
{
    private MediaProjection? _mediaProjection;
    private VirtualDisplay? _virtualDisplay;
    private ImageReader? _imageReader;
    private bool _capturando;

    // Resolucao de captura (pode ser menor que a tela real para performance)
    private int _largura;
    private int _altura;
    private int _dpi;

    public event Action<byte[], int, int>? OnFrameCapturado; // (jpegBytes, largura, altura)

    /// <summary>
    /// Inicializa a captura. Deve ser chamado apos receber o resultado do
    /// MediaProjectionManager.CreateScreenCaptureIntent() na Activity.
    /// </summary>
    public void Inicializar(MediaProjection mediaProjection, int larguraTela, int alturaTela, int dpi)
    {
        _mediaProjection = mediaProjection;
        _dpi = dpi;

        // Capturar em resolucao reduzida (50%) para performance
        _largura = larguraTela / 2;
        _altura = alturaTela / 2;

        // ImageReader recebe os frames da tela
        _imageReader = ImageReader.NewInstance(_largura, _altura, (ImageFormatType)1, 2);
        // ImageFormatType 1 = PixelFormat.RGBA_8888

        _imageReader.SetOnImageAvailableListener(
            new ImageAvailableListener(this), null);

        // Criar VirtualDisplay que renderiza a tela no ImageReader
        _virtualDisplay = _mediaProjection.CreateVirtualDisplay(
            "AcessoRemotoCaptura",
            _largura, _altura, _dpi,
            DisplayFlags.Presentation,
            _imageReader.Surface,
            null, null);

        _capturando = true;
    }

    /// <summary>
    /// Converte Image do Android para JPEG bytes.
    /// Equivalente a logica de CapturaTela.cs linhas 57-68 (JPEG encoding).
    /// </summary>
    private void ProcessarFrame(Image image)
    {
        if (!_capturando) { image.Close(); return; }

        try
        {
            var plane = image.GetPlanes()![0];
            var buffer = plane!.Buffer!;
            int pixelStride = plane.PixelStride;
            int rowStride = plane.RowStride;
            int rowPadding = rowStride - pixelStride * _largura;

            // Criar Bitmap a partir dos dados RGBA
            var bitmap = Bitmap.CreateBitmap(
                _largura + rowPadding / pixelStride, _altura,
                Bitmap.Config.Argb8888!);
            bitmap!.CopyPixelsFromBuffer(buffer);

            // Crop para remover padding
            if (rowPadding > 0)
            {
                var cropped = Bitmap.CreateBitmap(bitmap, 0, 0, _largura, _altura);
                bitmap.Recycle();
                bitmap = cropped!;
            }

            // Comprimir para JPEG (qualidade 40, mesmo padrao do Windows)
            using var ms = new MemoryStream();
            bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 40, ms);
            bitmap.Recycle();

            OnFrameCapturado?.Invoke(ms.ToArray(), _largura * 2, _altura * 2);
            // Reporta largura/altura ORIGINAIS (antes do /2) para manter compatibilidade
        }
        catch { }
        finally
        {
            image.Close();
        }
    }

    /// <summary>
    /// Listener que recebe notificacao quando um novo frame esta disponivel.
    /// </summary>
    private class ImageAvailableListener : Java.Lang.Object, ImageReader.IOnImageAvailableListener
    {
        private readonly ServicoCapturaTela _servico;
        private DateTime _ultimoFrame = DateTime.MinValue;

        public ImageAvailableListener(ServicoCapturaTela servico) => _servico = servico;

        public void OnImageAvailable(ImageReader? reader)
        {
            // Throttle: max ~7 FPS (150ms entre frames, igual ao Windows)
            var agora = DateTime.UtcNow;
            if ((agora - _ultimoFrame).TotalMilliseconds < 150)
            {
                reader?.AcquireLatestImage()?.Close(); // descartar frame
                return;
            }
            _ultimoFrame = agora;

            var image = reader?.AcquireLatestImage();
            if (image != null)
                _servico.ProcessarFrame(image);
        }
    }

    public void PararCaptura()
    {
        _capturando = false;
        _virtualDisplay?.Release();
        _imageReader?.Close();
        _mediaProjection?.Stop();
    }

    public void Dispose() => PararCaptura();
}
```

### 15.3 Criar `src/AcessoRemoto.Mobile/Services/ServicoAcessibilidade.cs` (NOVO)
Usa `AccessibilityService` do Android para simular toques e gestos remotamente.

```csharp
using Android.AccessibilityServices;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views.Accessibility;
using AcessoRemoto.Comum;

namespace AcessoRemoto.Mobile.Services;

/// <summary>
/// AccessibilityService que recebe eventos de mouse/teclado remotos e
/// os simula no Android via API de acessibilidade.
/// 
/// Equivalente ao SimuladorEntrada.cs do Windows (que usa SendInput).
/// 
/// IMPORTANTE: O usuario precisa ativar manualmente este servico em:
/// Configuracoes > Acessibilidade > Acesso Remoto > Ativar
/// 
/// Este e o mesmo mecanismo usado pelo TeamViewer QuickSupport.
/// </summary>
[Service(
    Permission = "android.permission.BIND_ACCESSIBILITY_SERVICE",
    Exported = false)]
[IntentFilter(new[] { "android.accessibilityservice.AccessibilityService" })]
[MetaData("android.accessibilityservice",
    Resource = "@xml/accessibility_service_config")]
public class ServicoAcessibilidade : AccessibilityService
{
    // Instancia singleton para acesso de outros servicos
    private static ServicoAcessibilidade? _instancia;
    public static ServicoAcessibilidade? Instancia => _instancia;
    public static bool EstaAtivo => _instancia != null;

    public override void OnAccessibilityEvent(AccessibilityEvent? e) { }
    public override void OnInterrupt() { }

    public override void OnServiceConnected()
    {
        base.OnServiceConnected();
        _instancia = this;

        var info = new AccessibilityServiceInfo
        {
            EventTypes = EventTypes.AllMask,
            FeedbackType = FeedbackFlags.Generic,
            Flags = AccessibilityServiceFlags.Default
                | AccessibilityServiceFlags.RequestTouchExplorationMode,
            NotificationTimeout = 100
        };
        SetServiceInfo(info);
    }

    public override void OnDestroy()
    {
        _instancia = null;
        base.OnDestroy();
    }

    /// <summary>
    /// Simula um toque (tap) na posicao absoluta da tela.
    /// Equivalente a SimuladorEntrada.CliqueMouseEsquerdo() no Windows.
    /// 
    /// Usa GestureDescription API (Android 7.0+).
    /// O gesto dura 50ms (tempo suficiente para registrar como tap).
    /// </summary>
    public bool SimularToque(float x, float y)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.N) return false;

        var path = new Path();
        path.MoveTo(x, y);

        var gesture = new GestureDescription.Builder()
            .AddStroke(new GestureDescription.StrokeDescription(
                path,
                startTime: 0,
                duration: 50)) // 50ms = tap curto
            .Build();

        return DispatchGesture(gesture!, null, null);
    }

    /// <summary>
    /// Simula toque longo (long press) = click direito no contexto remoto.
    /// Equivalente a SimuladorEntrada.MouseDown("Right") no Windows.
    /// Duracao de 600ms para registrar como long press.
    /// </summary>
    public bool SimularToqueLongo(float x, float y)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.N) return false;

        var path = new Path();
        path.MoveTo(x, y);

        var gesture = new GestureDescription.Builder()
            .AddStroke(new GestureDescription.StrokeDescription(
                path,
                startTime: 0,
                duration: 600)) // 600ms = long press
            .Build();

        return DispatchGesture(gesture!, null, null);
    }

    /// <summary>
    /// Simula gesto de arrastar (swipe/drag).
    /// Equivalente a SimuladorEntrada.MoverMouse() com botao pressionado.
    /// </summary>
    public bool SimularArrastar(float x1, float y1, float x2, float y2, long duracaoMs = 300)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.N) return false;

        var path = new Path();
        path.MoveTo(x1, y1);
        path.LineTo(x2, y2);

        var gesture = new GestureDescription.Builder()
            .AddStroke(new GestureDescription.StrokeDescription(
                path,
                startTime: 0,
                duration: duracaoMs))
            .Build();

        return DispatchGesture(gesture!, null, null);
    }

    /// <summary>
    /// Simula scroll (equivalente a roda do mouse).
    /// Faz um swipe vertical curto na posicao indicada.
    /// delta > 0 = scroll para cima, delta < 0 = scroll para baixo.
    /// </summary>
    public bool SimularScroll(float x, float y, int delta)
    {
        float distancia = delta > 0 ? -200f : 200f; // inverter: scroll up = swipe down
        return SimularArrastar(x, y, x, y + distancia, 150);
    }

    /// <summary>
    /// Simula pinch (zoom in/out) com dois dedos.
    /// Util para controle remoto de apps que suportam zoom.
    /// </summary>
    public bool SimularPinch(float centroX, float centroY, bool zoomIn, float distancia = 200f)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.N) return false;

        float metade = distancia / 2;

        // Dedo 1: move de cima para centro (ou centro para cima)
        var path1 = new Path();
        // Dedo 2: move de baixo para centro (ou centro para baixo)
        var path2 = new Path();

        if (zoomIn) // dedos afastam
        {
            path1.MoveTo(centroX, centroY - 10);
            path1.LineTo(centroX, centroY - metade);
            path2.MoveTo(centroX, centroY + 10);
            path2.LineTo(centroX, centroY + metade);
        }
        else // dedos aproximam
        {
            path1.MoveTo(centroX, centroY - metade);
            path1.LineTo(centroX, centroY - 10);
            path2.MoveTo(centroX, centroY + metade);
            path2.LineTo(centroX, centroY + 10);
        }

        var gesture = new GestureDescription.Builder()
            .AddStroke(new GestureDescription.StrokeDescription(path1, 0, 300))
            .AddStroke(new GestureDescription.StrokeDescription(path2, 0, 300))
            .Build();

        return DispatchGesture(gesture!, null, null);
    }

    /// <summary>
    /// Simula tecla via comandos globais.
    /// Equivalente a SimuladorEntrada.SimularTecla() no Windows.
    /// Android nao permite simular teclas arbitrarias via AccessibilityService,
    /// mas suporta acoes globais como Back, Home, Recents, Notifications.
    /// </summary>
    public bool SimularTeclaGlobal(string acao)
    {
        var globalAction = acao switch
        {
            "Back" => GlobalAction.Back,
            "Home" => GlobalAction.Home,
            "Recents" => GlobalAction.Recents,
            "Notifications" => GlobalAction.Notifications,
            "QuickSettings" => GlobalAction.QuickSettings,
            "PowerDialog" => GlobalAction.PowerDialog,
            "LockScreen" => GlobalAction.LockScreen,
            "TakeScreenshot" => GlobalAction.TakeScreenshot,
            _ => (GlobalAction)(-1)
        };

        if ((int)globalAction == -1) return false;
        return PerformGlobalAction(globalAction);
    }
}
```

### 15.4 Criar `src/AcessoRemoto.Mobile/Resources/xml/accessibility_service_config.xml` (NOVO)
Configuracao XML obrigatoria para registrar o AccessibilityService no Android.

```xml
<?xml version="1.0" encoding="utf-8"?>
<accessibility-service xmlns:android="http://schemas.android.com/apk/res/android"
    android:description="@string/accessibility_service_description"
    android:accessibilityEventTypes="typeAllMask"
    android:accessibilityFeedbackType="feedbackGeneric"
    android:canRetrieveWindowContent="true"
    android:canPerformGestures="true"
    android:settingsActivity="crc64xxxx.MainActivity" />
```

### 15.5 Criar `src/AcessoRemoto.Mobile/Services/ServicoCompartilhamentoAndroid.cs` (NOVO)
Orquestra a captura de tela + simulacao de input no Android. Equivalente ao `ServicoCompartilhamento.cs` do Windows.

```csharp
using AcessoRemoto.Comum;

namespace AcessoRemoto.Mobile.Services;

/// <summary>
/// Servico que permite o Android ser ACESSADO remotamente.
/// Combina ServicoCapturaTela (MediaProjection) + ServicoAcessibilidade.
/// 
/// Fluxo:
/// 1. Android se registra no relay como cliente (RegistrarCliente)
/// 2. Recebe codigo de 6 digitos
/// 3. Suporte (PC ou outro celular) conecta com o codigo
/// 4. Android captura tela via MediaProjection e envia frames
/// 5. Suporte envia eventos mouse/teclado
/// 6. Android simula toques via AccessibilityService
/// </summary>
public class ServicoCompartilhamentoAndroid
{
    private readonly ServicoConexao _conexao; // Reutilizado da Fase 1
    private readonly ServicoCapturaTela _capturaTela;
    private bool _suporteConectado;

    public string? CodigoSessao { get; private set; }
    public bool SuporteConectado => _suporteConectado;

    // Eventos para a UI (Activity/Fragment)
    public event Action<string>? OnCodigoRecebido;
    public event Action? OnSuporteConectou;
    public event Action? OnSuporteDesconectou;
    public event Func<Task<bool>>? OnSolicitacaoConexao;

    public ServicoCompartilhamentoAndroid(ServicoConexao conexao, ServicoCapturaTela capturaTela)
    {
        _conexao = conexao;
        _capturaTela = capturaTela;
        _conexao.OnMensagemRecebida += TratarMensagem;
    }

    public async Task RegistrarAsync(CancellationToken ct)
    {
        await _conexao.EnviarAsync(Mensagem.Simples(TipoMensagem.RegistrarCliente), ct);
    }

    private async void TratarMensagem(Mensagem msg)
    {
        switch (msg.Tipo)
        {
            case TipoMensagem.CodigoSessao:
                CodigoSessao = msg.PayloadTexto;
                OnCodigoRecebido?.Invoke(CodigoSessao);
                break;

            case TipoMensagem.SolicitacaoConexao:
                var aceitar = OnSolicitacaoConexao != null && await OnSolicitacaoConexao.Invoke();
                var resposta = aceitar ? "aceitar" : "recusar";
                await _conexao.EnviarAsync(
                    Mensagem.DeTexto(TipoMensagem.RespostaConexao, resposta));
                break;

            case TipoMensagem.SessaoAceita:
                _suporteConectado = true;
                OnSuporteConectou?.Invoke();
                IniciarEnvioFrames();
                break;

            case TipoMensagem.EventoMouse:
                TratarEventoMouse(msg);
                break;

            case TipoMensagem.EventoTeclado:
                TratarEventoTeclado(msg);
                break;

            case TipoMensagem.Desconectar:
                _suporteConectado = false;
                OnSuporteDesconectou?.Invoke();
                break;
        }
    }

    /// <summary>
    /// Inicia envio de frames capturados pelo MediaProjection.
    /// A captura ja esta rodando (iniciada na Activity) - aqui so
    /// conectamos o evento OnFrameCapturado ao envio pela rede.
    /// </summary>
    private void IniciarEnvioFrames()
    {
        _capturaTela.OnFrameCapturado += async (jpegBytes, largura, altura) =>
        {
            if (!_suporteConectado) return;
            try
            {
                var info = new InfoFrame
                {
                    LarguraOriginal = largura,
                    AlturaOriginal = altura,
                    Qualidade = 40
                };
                await _conexao.EnviarAsync(
                    Mensagem.DeJson(TipoMensagem.SolicitarFrame, info));
                await _conexao.EnviarAsync(
                    Mensagem.DeBytes(TipoMensagem.FrameTela, jpegBytes));
            }
            catch { }
        };
    }

    /// <summary>
    /// Converte evento de mouse remoto em toque Android.
    /// 
    /// Mapeamento:
    ///   Mouse Move    → (ignorado no Android, nao tem cursor)
    ///   LeftDown+Up   → SimularToque (tap)
    ///   RightDown+Up  → SimularToqueLongo (long press)
    ///   Scroll        → SimularScroll (swipe vertical)
    /// 
    /// As coordenadas X,Y chegam como 0.0-1.0 (relativas).
    /// Precisamos converter para pixels absolutos da tela.
    /// </summary>
    private void TratarEventoMouse(Mensagem msg)
    {
        var dados = msg.PayloadJson<DadosMouse>();
        if (dados == null || !ServicoAcessibilidade.EstaAtivo) return;

        var acessibilidade = ServicoAcessibilidade.Instancia!;

        // Obter tamanho real da tela para converter coordenadas relativas
        var displayMetrics = Android.App.Application.Context.Resources!.DisplayMetrics!;
        float telaX = (float)(dados.X * displayMetrics.WidthPixels);
        float telaY = (float)(dados.Y * displayMetrics.HeightPixels);

        switch (dados.Evento)
        {
            case "LeftDown":
                // Tap sera enviado quando receber LeftUp
                break;

            case "LeftUp":
                acessibilidade.SimularToque(telaX, telaY);
                break;

            case "RightDown":
                break;

            case "RightUp":
                acessibilidade.SimularToqueLongo(telaX, telaY);
                break;

            case "Scroll":
                acessibilidade.SimularScroll(telaX, telaY, dados.ScrollDelta);
                break;

            case "Move":
                // Android nao tem cursor visivel - ignorar moves puros
                // Mas se estiver em modo "arrastar", podemos implementar depois
                break;
        }
    }

    /// <summary>
    /// Converte evento de teclado remoto em acoes Android.
    /// No Android, teclado e limitado a acoes globais (Back, Home, etc.)
    /// e entrada de texto via InputConnection (futuro).
    /// </summary>
    private void TratarEventoTeclado(Mensagem msg)
    {
        var dados = msg.PayloadJson<DadosTeclado>();
        if (dados == null || !dados.Pressionada || !ServicoAcessibilidade.EstaAtivo) return;

        var acessibilidade = ServicoAcessibilidade.Instancia!;

        // Mapear teclas Windows -> acoes Android
        // Keys.Escape (27) -> Back
        // Keys.LWin (91) -> Home
        // Keys.Tab (9) -> Recents (aproximacao)
        var acao = dados.CodigoTecla switch
        {
            27 => "Back",       // Escape -> Voltar
            91 => "Home",       // Win -> Home
            9 => "Recents",     // Tab -> Apps Recentes
            _ => (string?)null
        };

        if (acao != null)
            acessibilidade.SimularTeclaGlobal(acao);
    }
}
```

### 15.6 Criar `src/AcessoRemoto.Mobile/Services/ForegroundService.cs` (NOVO)
Servico em foreground obrigatorio no Android para manter a captura ativa quando o app nao esta visivel.

```csharp
using Android.App;
using Android.Content;
using Android.OS;

namespace AcessoRemoto.Mobile.Services;

/// <summary>
/// Foreground Service obrigatorio para:
/// 1. Manter MediaProjection ativa quando app esta em background
/// 2. Exibir notificacao persistente (requisito do Android 8+)
/// 3. Evitar que o sistema mate o processo
/// 
/// Sem este servico, o Android mata a captura de tela em ~1 minuto.
/// </summary>
[Service(ForegroundServiceType = Android.Content.PM.ForegroundService.TypeMediaProjection)]
public class ForegroundService : Service
{
    private const int NOTIFICATION_ID = 1001;
    private const string CHANNEL_ID = "acesso_remoto_channel";

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        CriarCanalNotificacao();

        var notification = new Notification.Builder(this, CHANNEL_ID)
            .SetContentTitle("Acesso Remoto")
            .SetContentText("Compartilhando tela...")
            .SetSmallIcon(Android.Resource.Drawable.IcMenuCamera)
            .SetOngoing(true)
            .Build();

        StartForeground(NOTIFICATION_ID, notification,
            Android.Content.PM.ForegroundService.TypeMediaProjection);

        return StartCommandResult.Sticky;
    }

    private void CriarCanalNotificacao()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O) return;

        var channel = new NotificationChannel(
            CHANNEL_ID,
            "Acesso Remoto",
            NotificationImportance.Low) // Low = sem som
        {
            Description = "Notificação de compartilhamento de tela ativo"
        };

        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        manager.CreateNotificationChannel(channel);
    }
}
```

### 15.7 Criar `src/AcessoRemoto.Mobile/Pages/PaginaCompartilhar.xaml` (NOVO)
Pagina MAUI para o modo "ser acessado" no Android.

```xml
<?xml version="1.0" encoding="utf-8" ?>
<ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
             x:Class="AcessoRemoto.Mobile.Pages.PaginaCompartilhar"
             Title="Compartilhar Tela"
             BackgroundColor="#1e1e2e">

    <VerticalStackLayout Padding="20" Spacing="20" VerticalOptions="Center">

        <!-- Status da Acessibilidade -->
        <Frame BackgroundColor="#313244" CornerRadius="10" Padding="15">
            <VerticalStackLayout Spacing="10">
                <Label Text="Servico de Acessibilidade"
                       FontSize="14" TextColor="#a6adc8" />
                <HorizontalStackLayout Spacing="10">
                    <Label x:Name="lblAcessibilidade"
                           Text="Desativado"
                           FontSize="16" TextColor="#f38ba8" />
                    <Button x:Name="btnAtivarAcessibilidade"
                            Text="Ativar nas Configuracoes"
                            BackgroundColor="#89b4fa"
                            TextColor="White"
                            Clicked="BtnAtivarAcessibilidade_Click" />
                </HorizontalStackLayout>
            </VerticalStackLayout>
        </Frame>

        <!-- Codigo de Sessao -->
        <Frame BackgroundColor="#313244" CornerRadius="10" Padding="20">
            <VerticalStackLayout Spacing="15" HorizontalOptions="Center">
                <Label Text="Seu Codigo de Acesso"
                       FontSize="18" TextColor="#cdd6f4"
                       HorizontalOptions="Center" />
                <Label x:Name="lblCodigo"
                       Text="------"
                       FontSize="48" FontAttributes="Bold"
                       TextColor="#a6e3a1"
                       HorizontalOptions="Center"
                       CharacterSpacing="8" />
                <Label x:Name="lblStatus"
                       Text="Toque em Gerar para iniciar"
                       FontSize="14" TextColor="#a6adc8"
                       HorizontalOptions="Center" />
            </VerticalStackLayout>
        </Frame>

        <!-- Servidor -->
        <Frame BackgroundColor="#313244" CornerRadius="10" Padding="15">
            <Grid ColumnDefinitions="*,Auto" ColumnSpacing="10">
                <Entry x:Name="txtServidor"
                       Text="64.181.179.174:7890"
                       Placeholder="servidor:porta"
                       TextColor="White"
                       PlaceholderColor="#585b70" />
            </Grid>
        </Frame>

        <!-- Botoes -->
        <HorizontalStackLayout HorizontalOptions="Center" Spacing="15">
            <Button x:Name="btnGerar"
                    Text="Gerar Codigo"
                    BackgroundColor="#a6e3a1"
                    TextColor="#1e1e2e"
                    FontSize="18"
                    WidthRequest="160"
                    Clicked="BtnGerar_Click" />
            <Button x:Name="btnEncerrar"
                    Text="Encerrar"
                    BackgroundColor="#f38ba8"
                    TextColor="White"
                    FontSize="18"
                    WidthRequest="160"
                    IsEnabled="False"
                    Clicked="BtnEncerrar_Click" />
        </HorizontalStackLayout>

    </VerticalStackLayout>
</ContentPage>
```

### 15.8 Criar `src/AcessoRemoto.Mobile/Pages/PaginaCompartilhar.xaml.cs` (NOVO)

```csharp
using Android.App;
using Android.Content;
using Android.Media.Projection;
using AcessoRemoto.Comum;
using AcessoRemoto.Mobile.Services;

namespace AcessoRemoto.Mobile.Pages;

public partial class PaginaCompartilhar : ContentPage
{
    private ServicoConexao? _conexao;
    private ServicoCapturaTela? _capturaTela;
    private ServicoCompartilhamentoAndroid? _compartilhamento;
    private CancellationTokenSource? _cts;

    // Resultado do MediaProjection intent (recebido da Activity)
    public static MediaProjection? MediaProjectionAtual { get; set; }

    private const int REQUEST_MEDIA_PROJECTION = 1000;

    public PaginaCompartilhar()
    {
        InitializeComponent();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        AtualizarStatusAcessibilidade();
    }

    private void AtualizarStatusAcessibilidade()
    {
        if (ServicoAcessibilidade.EstaAtivo)
        {
            lblAcessibilidade.Text = "Ativado";
            lblAcessibilidade.TextColor = Color.FromArgb("#a6e3a1");
            btnAtivarAcessibilidade.IsVisible = false;
        }
        else
        {
            lblAcessibilidade.Text = "Desativado";
            lblAcessibilidade.TextColor = Color.FromArgb("#f38ba8");
            btnAtivarAcessibilidade.IsVisible = true;
        }
    }

    /// <summary>
    /// Abre as configuracoes de acessibilidade do Android.
    /// O usuario precisa ativar manualmente (restricao do Android).
    /// </summary>
    private void BtnAtivarAcessibilidade_Click(object? sender, EventArgs e)
    {
        var intent = new Intent(Android.Provider.Settings.ActionAccessibilitySettings);
        intent.SetFlags(ActivityFlags.NewTask);
        Android.App.Application.Context.StartActivity(intent);
    }

    private async void BtnGerar_Click(object? sender, EventArgs e)
    {
        // 1. Verificar se AccessibilityService esta ativo
        if (!ServicoAcessibilidade.EstaAtivo)
        {
            await DisplayAlert("Aviso",
                "Ative o Servico de Acessibilidade nas configuracoes primeiro.", "OK");
            return;
        }

        // 2. Solicitar permissao de MediaProjection (dialog do sistema)
        if (MediaProjectionAtual == null)
        {
            var activity = Platform.CurrentActivity!;
            var projectionManager = (MediaProjectionManager)
                activity.GetSystemService(Context.MediaProjectionService)!;

            // Isso abre um dialog do sistema: "Gravar tela? Acesso Remoto terá acesso..."
            // O resultado volta via OnActivityResult na MainActivity
            activity.StartActivityForResult(
                projectionManager.CreateScreenCaptureIntent(), REQUEST_MEDIA_PROJECTION);

            lblStatus.Text = "Aguardando permissao de captura de tela...";
            return;
        }

        // 3. Iniciar Foreground Service (obrigatorio para MediaProjection)
        var serviceIntent = new Intent(Android.App.Application.Context,
            typeof(ForegroundService));
        Android.App.Application.Context.StartForegroundService(serviceIntent);

        // 4. Conectar ao relay e registrar
        _cts = new CancellationTokenSource();
        var parts = txtServidor.Text.Split(':');
        var servidor = parts[0];
        var porta = int.Parse(parts[1]);

        _conexao = new ServicoConexao();
        _capturaTela = new ServicoCapturaTela();
        _compartilhamento = new ServicoCompartilhamentoAndroid(_conexao, _capturaTela);

        // Vincular eventos
        _compartilhamento.OnCodigoRecebido += codigo =>
            MainThread.BeginInvokeOnMainThread(() =>
            {
                lblCodigo.Text = codigo;
                lblStatus.Text = "Aguardando conexao do suporte...";
            });

        _compartilhamento.OnSuporteConectou += () =>
            MainThread.BeginInvokeOnMainThread(() =>
                lblStatus.Text = "Suporte conectado! Tela sendo compartilhada.");

        _compartilhamento.OnSolicitacaoConexao += async () =>
        {
            var aceitar = false;
            await MainThread.InvokeOnMainThreadAsync(async () =>
                aceitar = await DisplayAlert("Solicitacao",
                    "Suporte deseja conectar. Permitir?", "Sim", "Nao"));
            return aceitar;
        };

        _compartilhamento.OnSuporteDesconectou += () =>
            MainThread.BeginInvokeOnMainThread(() =>
                lblStatus.Text = "Suporte desconectou.");

        // 5. Conectar e iniciar
        await _conexao.ConectarAsync(servidor, porta, _cts.Token);
        await _compartilhamento.RegistrarAsync(_cts.Token);

        // 6. Iniciar captura de tela
        var displayMetrics = Android.App.Application.Context.Resources!.DisplayMetrics!;
        _capturaTela.Inicializar(
            MediaProjectionAtual,
            displayMetrics.WidthPixels,
            displayMetrics.HeightPixels,
            (int)displayMetrics.DensityDpi);

        _ = Task.Run(() => _conexao.IniciarRecebimentoAsync(_cts.Token));

        btnGerar.IsEnabled = false;
        btnEncerrar.IsEnabled = true;
    }

    private void BtnEncerrar_Click(object? sender, EventArgs e)
    {
        _capturaTela?.PararCaptura();
        _conexao?.Desconectar();
        _cts?.Cancel();

        // Parar Foreground Service
        var serviceIntent = new Intent(Android.App.Application.Context,
            typeof(ForegroundService));
        Android.App.Application.Context.StopService(serviceIntent);

        lblCodigo.Text = "------";
        lblStatus.Text = "Sessao encerrada.";
        btnGerar.IsEnabled = true;
        btnEncerrar.IsEnabled = false;
    }
}
```

### 15.9 Modificar `src/AcessoRemoto.Mobile/MainActivity.cs`
Adicionar tratamento do resultado do MediaProjection.

```csharp
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media.Projection;
using AcessoRemoto.Mobile.Pages;

namespace AcessoRemoto.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation)]
public class MainActivity : MauiAppCompatActivity
{
    private const int REQUEST_MEDIA_PROJECTION = 1000;

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);

        if (requestCode == REQUEST_MEDIA_PROJECTION && resultCode == Result.Ok && data != null)
        {
            var projectionManager = (MediaProjectionManager)
                GetSystemService(MediaProjectionService)!;
            PaginaCompartilhar.MediaProjectionAtual =
                projectionManager.GetMediaProjection((int)resultCode, data);
        }
    }
}
```

### 15.10 Permissoes no `AndroidManifest.xml`
```xml
<!-- Adicionar dentro de <manifest>: -->
<uses-permission android:name="android.permission.FOREGROUND_SERVICE" />
<uses-permission android:name="android.permission.FOREGROUND_SERVICE_MEDIA_PROJECTION" />
<uses-permission android:name="android.permission.INTERNET" />
<uses-permission android:name="android.permission.POST_NOTIFICATIONS" />

<!-- O AccessibilityService ja e declarado via atributos no C# -->
```

### 15.11 Atualizar navegacao MAUI (`AppShell.xaml`)
Adicionar tab "Compartilhar" ao app mobile.

```xml
<TabBar>
    <!-- Fase 14: Conectar a PC remoto -->
    <ShellContent Title="Conectar" Icon="icon_connect"
        ContentTemplate="{DataTemplate pages:PaginaConectar}" />

    <!-- Fase 15: Compartilhar tela do celular -->
    <ShellContent Title="Compartilhar" Icon="icon_share"
        ContentTemplate="{DataTemplate pages:PaginaCompartilhar}" />

    <!-- Fase 4: Chat -->
    <ShellContent Title="Chat" Icon="icon_chat"
        ContentTemplate="{DataTemplate pages:PaginaChat}" />
</TabBar>
```

### Comparacao com TeamViewer QuickSupport

| Funcionalidade | TeamViewer QS | Nossa Fase 15 |
|---|---|---|
| Captura de tela | MediaProjection | MediaProjection |
| Simular toques | AccessibilityService | AccessibilityService |
| Simular teclado | AccessibilityService + IME | AccessibilityService (acoes globais) |
| Foreground Service | Sim | Sim |
| Permissao unica do usuario | Sim (dialog + acessibilidade) | Sim (dialog + acessibilidade) |
| Funciona sem root | Sim | Sim |

### Limitacoes conhecidas no Android
1. **Cursor invisivel**: Android nao tem cursor de mouse visivel. Mouse Move e ignorado — apenas cliques e scroll funcionam.
2. **Teclado limitado**: Via AccessibilityService so temos acoes globais (Back, Home, Recents). Para digitacao completa, seria necessario implementar um IME (Input Method Editor) customizado — isso pode ser adicionado como melhoria futura.
3. **Permissao manual**: O usuario precisa ativar o AccessibilityService manualmente nas configuracoes do Android — nao pode ser ativado programaticamente (restricao de seguranca do Android).
4. **Android 7.0+**: A API GestureDescription requer Android 7.0 (API 24) ou superior.

### Verificacao Fase 15
```bash
# Compilar e instalar no celular
dotnet build src/AcessoRemoto.Mobile -f net10.0-android
# Ou gerar APK:
dotnet publish src/AcessoRemoto.Mobile -f net10.0-android -c Release

# Teste:
# 1. Instalar APK no celular
# 2. Abrir app > aba "Compartilhar"
# 3. Ativar Acessibilidade nas configuracoes
# 4. Tocar "Gerar Codigo" > aceitar dialog de captura
# 5. No PC: abrir App > conectar com codigo do celular
# 6. Tela do celular aparece no PC
# 7. Clicar no PC = toque no celular
```

---

## FASE 16: Hardening do Servidor — Swap e Protecao contra OOM

### Problema
A VM Oracle tem **954 MB de RAM e ZERO swap**. Se a memoria acabar (muitas sessoes, leak, pico de carga), o Linux OOM Killer vai matar o processo do servidor sem aviso. O servico reinicia via systemd, mas todas as sessoes ativas sao perdidas.

### 16.1 Criar swap de 2 GB na VM (via SSH)
Executar na VM Oracle:
```bash
# Criar arquivo de swap de 2 GB
sudo fallocate -l 2G /swapfile
sudo chmod 600 /swapfile
sudo mkswap /swapfile
sudo swapon /swapfile

# Tornar permanente (sobrevive reboot)
echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab

# Ajustar swappiness (10 = so usa swap quando realmente necessario)
echo 'vm.swappiness=10' | sudo tee -a /etc/sysctl.conf
sudo sysctl -p

# Verificar
free -h
swapon --show
```

### 16.2 Configurar OOM score do processo para protege-lo
Adicionar ao systemd service para que o servidor relay seja o ULTIMO processo a ser morto:

```bash
# Na VM, editar o service:
sudo nano /etc/systemd/system/acesso-remoto.service
```

Adicionar na secao `[Service]`:
```ini
[Service]
# ... linhas existentes ...

# Proteger contra OOM Killer (-1000 a 1000, -1000 = nunca matar)
OOMScoreAdjust=-900

# Limite de memoria maximo (protege contra leak infinito)
MemoryMax=700M
MemoryHigh=500M
```

```bash
sudo systemctl daemon-reload
sudo systemctl restart acesso-remoto
```

**Explicacao**:
- `OOMScoreAdjust=-900` — faz o kernel preferir matar OUTROS processos antes do relay
- `MemoryMax=700M` — se o relay passar de 700 MB, o systemd mata e reinicia (melhor que OOM aleatorio)
- `MemoryHigh=500M` — acima de 500 MB o kernel comeca a aplicar pressao de memoria (GC mais agressivo)

### 16.3 Adicionar monitoramento basico de memoria no servidor
Modificar `src/AcessoRemoto.Servidor/ServidorRelay.cs`, adicionar log periodico de recursos junto com a limpeza de sessoes:

```csharp
// MODIFICAR LimparSessoesExpiradas (linha 270) — adicionar log de recursos:
private async Task LimparSessoesExpiradas(CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        await Task.Delay(TimeSpan.FromMinutes(5), ct);

        // Log de recursos (NOVO)
        var processo = System.Diagnostics.Process.GetCurrentProcess();
        var memMB = processo.WorkingSet64 / 1024 / 1024;
        var threads = processo.Threads.Count;
        Console.WriteLine($"[SERVIDOR] Recursos: {memMB} MB RAM | {threads} threads | {_sessoes.Count} sessoes ativas");

        // Alerta se memoria alta
        if (memMB > 400)
            Console.WriteLine($"[SERVIDOR] ⚠ AVISO: Memoria alta ({memMB} MB). Considere verificar sessoes.");

        var expiradas = _sessoes
            .Where(s => s.Value.Suporte == null &&
                        DateTime.UtcNow - s.Value.CriadoEm > TimeSpan.FromMinutes(30))
            .Select(s => s.Key)
            .ToList();

        foreach (var codigo in expiradas)
        {
            Console.WriteLine($"[SERVIDOR] Sessão {codigo} expirada, removendo...");
            RemoverSessao(codigo);
        }
    }
}
```

### Verificacao Fase 16
```bash
# Na VM:
free -h          # Deve mostrar 2 GB de swap
swapon --show    # Deve listar /swapfile

# Log do servidor:
sudo journalctl -u acesso-remoto -f
# Deve mostrar a cada 5 min: "[SERVIDOR] Recursos: XX MB RAM | XX threads | XX sessoes ativas"
```

---

## FASE 17: Limite de Sessoes e Rate Limiting

### Problema
O servidor aceita conexoes infinitas. Um ataque, bug, ou simplesmente muitos usuarios podem criar milhares de sessoes e consumir toda a bandwidth/memoria. Nao existe nenhuma protecao contra abuso.

### 17.1 Adicionar constantes de limite em `Modelos.cs`
```csharp
// ADICIONAR na classe Configuracao (apos linha 53):
public const int MaxSessoesSimultaneas = 500;
public const int MaxConexoesPorIp = 5;
public const int MaxMensagensPorSegundo = 30; // rate limit por conexao
```

### 17.2 Adicionar controle de conexoes por IP no `ServidorRelay.cs`

```csharp
// ADICIONAR campos na classe ServidorRelay (apos linha 30):
private readonly ConcurrentDictionary<string, int> _conexoesPorIp = new();
private int _totalSessoesAtivas;
```

### 17.3 Modificar `TratarConexaoAsync` para validar limites
Adicionar verificacoes ANTES de processar a conexao:

```csharp
// MODIFICAR TratarConexaoAsync (linha 62) — adicionar validacoes no inicio:
private async Task TratarConexaoAsync(TcpClient tcpClient, CancellationToken ct)
{
    var endpoint = tcpClient.Client.RemoteEndPoint?.ToString() ?? "desconhecido";
    var ip = endpoint.Split(':')[0]; // extrair IP sem porta
    Console.WriteLine($"[SERVIDOR] Nova conexão de {endpoint}");

    // === NOVO: Verificar limite global de sessoes ===
    if (_totalSessoesAtivas >= Configuracao.MaxSessoesSimultaneas)
    {
        Console.WriteLine($"[SERVIDOR] Conexão recusada de {endpoint}: servidor lotado ({_totalSessoesAtivas} sessoes)");
        try
        {
            var stream = new ProtocoloStream(tcpClient.GetStream());
            await stream.EnviarAsync(
                Mensagem.DeTexto(TipoMensagem.Erro, "Servidor lotado. Tente novamente mais tarde."), ct);
        }
        catch { }
        tcpClient.Dispose();
        return;
    }

    // === NOVO: Verificar limite por IP ===
    var conexoesIp = _conexoesPorIp.AddOrUpdate(ip, 1, (_, count) => count + 1);
    if (conexoesIp > Configuracao.MaxConexoesPorIp)
    {
        Console.WriteLine($"[SERVIDOR] Conexão recusada de {ip}: limite por IP ({conexoesIp}/{Configuracao.MaxConexoesPorIp})");
        _conexoesPorIp.AddOrUpdate(ip, 0, (_, count) => count - 1);
        try
        {
            var stream = new ProtocoloStream(tcpClient.GetStream());
            await stream.EnviarAsync(
                Mensagem.DeTexto(TipoMensagem.Erro, "Muitas conexões do mesmo IP."), ct);
        }
        catch { }
        tcpClient.Dispose();
        return;
    }

    var protocoloStream = new ProtocoloStream(tcpClient.GetStream());

    try
    {
        var mensagem = await protocoloStream.ReceberAsync(ct);
        if (mensagem == null)
        {
            tcpClient.Dispose();
            return;
        }

        switch (mensagem.Tipo)
        {
            case TipoMensagem.RegistrarCliente:
                Interlocked.Increment(ref _totalSessoesAtivas);
                await RegistrarClienteAsync(tcpClient, protocoloStream, ct);
                break;

            case TipoMensagem.ConectarSuporte:
                await ConectarSuporteAsync(tcpClient, protocoloStream, mensagem, ct);
                break;

            default:
                Console.WriteLine($"[SERVIDOR] Mensagem inesperada: {mensagem.Tipo}");
                tcpClient.Dispose();
                break;
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[SERVIDOR] Erro ao tratar conexão de {endpoint}: {ex.Message}");
        tcpClient.Dispose();
    }
    finally
    {
        // Decrementar contador de IP
        _conexoesPorIp.AddOrUpdate(ip, 0, (_, count) => Math.Max(0, count - 1));
    }
}
```

### 17.4 Decrementar contador de sessoes ao remover

```csharp
// MODIFICAR RemoverSessao (linha 260) — decrementar contador:
private void RemoverSessao(string codigo)
{
    if (_sessoes.TryRemove(codigo, out var sessao))
    {
        Interlocked.Decrement(ref _totalSessoesAtivas); // NOVO
        try { sessao.Cliente?.Dispose(); } catch { }
        try { sessao.Suporte?.Dispose(); } catch { }
        try { sessao.Cts.Cancel(); sessao.Cts.Dispose(); } catch { }
    }
}
```

### 17.5 Rate limiting por conexao no `RelayUnidirecionalAsync`
Limitar mensagens por segundo para evitar flood:

```csharp
// MODIFICAR RelayUnidirecionalAsync (linha 200) — adicionar rate limiting:
private static async Task RelayUnidirecionalAsync(
    ProtocoloStream origem, ProtocoloStream destino, string direcao, string codigo, CancellationToken ct)
{
    int mensagensNoSegundo = 0;                // NOVO
    DateTime inicioSegundo = DateTime.UtcNow;  // NOVO

    try
    {
        while (!ct.IsCancellationRequested)
        {
            var mensagem = await origem.ReceberAsync(ct);
            if (mensagem == null)
            {
                Console.WriteLine($"[SERVIDOR] {direcao} ({codigo}): conexão encerrada");
                break;
            }

            if (mensagem.Tipo == TipoMensagem.Heartbeat)
                continue;

            // === NOVO: Rate limiting ===
            var agora = DateTime.UtcNow;
            if ((agora - inicioSegundo).TotalSeconds >= 1)
            {
                mensagensNoSegundo = 0;
                inicioSegundo = agora;
            }
            mensagensNoSegundo++;

            if (mensagensNoSegundo > Configuracao.MaxMensagensPorSegundo)
            {
                // Ignorar mensagens excedentes (exceto Desconectar)
                if (mensagem.Tipo != TipoMensagem.Desconectar)
                    continue;
            }
            // === FIM Rate limiting ===

            if (mensagem.Tipo == TipoMensagem.Desconectar)
            {
                try { await destino.EnviarAsync(mensagem, ct); } catch { }
                break;
            }

            await destino.EnviarAsync(mensagem, ct);
        }
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        Console.WriteLine($"[SERVIDOR] Erro no relay {direcao} ({codigo}): {ex.Message}");
    }
}
```

### 17.6 Log dos limites no monitoramento periodico
Atualizar o log de recursos (da Fase 16) para incluir info de rate limiting:

```csharp
// No log periodico de LimparSessoesExpiradas:
Console.WriteLine($"[SERVIDOR] Recursos: {memMB} MB RAM | {threads} threads | " +
    $"{_totalSessoesAtivas}/{Configuracao.MaxSessoesSimultaneas} sessoes | " +
    $"{_conexoesPorIp.Count} IPs unicos");
```

### Verificacao Fase 17
```bash
# Teste 1: Limite global — abrir mais de 500 sessoes deve retornar erro "Servidor lotado"
# Teste 2: Limite por IP — abrir mais de 5 sessoes do mesmo IP deve retornar erro
# Teste 3: Rate limiting — enviar 50+ mensagens/segundo deve ser throttled (verificar logs)
# Teste 4: Log periodico deve mostrar contadores corretos
sudo journalctl -u acesso-remoto -f
```

---

## FASE 18: Timeout de Sessoes e Deteccao de Desconexao

### Problema
O `TimeoutConexaoMs = 15000` esta definido em `Modelos.cs` (linha 51) mas **nao e usado em nenhum lugar do codigo**. Se um cliente ou suporte desconectar sem enviar `TipoMensagem.Desconectar` (ex: queda de internet, bateria do celular, kill do processo), a sessao fica pendurada indefinidamente ate o TCP timeout do OS (tipicamente 2-5 minutos no Linux, ate 30 minutos no Windows). Durante esse tempo, consome memoria e conta no limite de sessoes.

### 18.1 Adicionar constantes de timeout em `Modelos.cs`

```csharp
// MODIFICAR/ADICIONAR na classe Configuracao:
public const int TimeoutConexaoMs = 15000;            // ja existe, mas nao usado
public const int TimeoutInatividade = 30;             // NOVO: minutos sem atividade
public const int TimeoutSemSuporte = 30;              // NOVO: minutos aguardando suporte (ja era 30 na limpeza)
public const int TimeoutRelayInativoMs = 60000;       // NOVO: 60s sem mensagem no relay = desconectar
```

### 18.2 Adicionar campo de ultima atividade na `Sessao`

```csharp
// MODIFICAR classe Sessao (linha 12) — adicionar campo:
public class Sessao
{
    public string Codigo { get; set; } = "";
    public TcpClient? Cliente { get; set; }
    public ProtocoloStream? StreamCliente { get; set; }
    public TcpClient? Suporte { get; set; }
    public ProtocoloStream? StreamSuporte { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public CancellationTokenSource Cts { get; set; } = new();
    public DateTime UltimaAtividade { get; set; } = DateTime.UtcNow; // NOVO
}
```

### 18.3 Timeout de leitura no `ProtocoloStream.cs`
Modificar `ReceberAsync` para ter timeout configuravel:

```csharp
// MODIFICAR src/AcessoRemoto.Comum/ProtocoloStream.cs
// Adicionar overload de ReceberAsync com timeout:

/// <summary>
/// Recebe mensagem com timeout. Retorna null se timeout expirar.
/// </summary>
public async Task<Mensagem?> ReceberComTimeoutAsync(int timeoutMs, CancellationToken ct)
{
    using var timeoutCts = new CancellationTokenSource(timeoutMs);
    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

    try
    {
        return await ReceberAsync(linkedCts.Token);
    }
    catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
    {
        // Timeout expirou, mas cancelamento externo nao foi solicitado
        return null;
    }
}
```

### 18.4 Usar timeout no `RelayUnidirecionalAsync`
Detectar desconexao quando nao recebe mensagens por 60 segundos:

```csharp
// MODIFICAR RelayUnidirecionalAsync — usar ReceberComTimeoutAsync:
private static async Task RelayUnidirecionalAsync(
    ProtocoloStream origem, ProtocoloStream destino, string direcao, string codigo,
    Sessao sessao, CancellationToken ct)  // NOVO: receber Sessao como parametro
{
    int mensagensNoSegundo = 0;
    DateTime inicioSegundo = DateTime.UtcNow;
    int tentativasTimeoutConsecutivas = 0;  // NOVO

    try
    {
        while (!ct.IsCancellationRequested)
        {
            // NOVO: Usar timeout de 60 segundos
            var mensagem = await origem.ReceberComTimeoutAsync(
                Configuracao.TimeoutRelayInativoMs, ct);

            if (mensagem == null)
            {
                tentativasTimeoutConsecutivas++;

                if (tentativasTimeoutConsecutivas >= 3) // 3x timeout = 180s sem dados
                {
                    Console.WriteLine($"[SERVIDOR] {direcao} ({codigo}): timeout apos {tentativasTimeoutConsecutivas * 60}s sem dados, desconectando");
                    break;
                }

                // Tentar enviar heartbeat para verificar se conexao ainda vive
                try
                {
                    await destino.EnviarAsync(Mensagem.Simples(TipoMensagem.Heartbeat), ct);
                    Console.WriteLine($"[SERVIDOR] {direcao} ({codigo}): timeout #{tentativasTimeoutConsecutivas}, aguardando...");
                }
                catch
                {
                    Console.WriteLine($"[SERVIDOR] {direcao} ({codigo}): destino nao responde, desconectando");
                    break;
                }

                continue;
            }

            // Reset timeout counter quando recebe mensagem valida
            tentativasTimeoutConsecutivas = 0;
            sessao.UltimaAtividade = DateTime.UtcNow; // NOVO: atualizar atividade

            if (mensagem.Tipo == TipoMensagem.Heartbeat)
                continue;

            // Rate limiting (da Fase 17)
            var agora = DateTime.UtcNow;
            if ((agora - inicioSegundo).TotalSeconds >= 1)
            {
                mensagensNoSegundo = 0;
                inicioSegundo = agora;
            }
            mensagensNoSegundo++;
            if (mensagensNoSegundo > Configuracao.MaxMensagensPorSegundo)
            {
                if (mensagem.Tipo != TipoMensagem.Desconectar)
                    continue;
            }

            if (mensagem.Tipo == TipoMensagem.Desconectar)
            {
                try { await destino.EnviarAsync(mensagem, ct); } catch { }
                break;
            }

            await destino.EnviarAsync(mensagem, ct);
        }
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        Console.WriteLine($"[SERVIDOR] Erro no relay {direcao} ({codigo}): {ex.Message}");
    }
}
```

### 18.5 Atualizar `RelayBidirecionalAsync` para passar Sessao

```csharp
// MODIFICAR RelayBidirecionalAsync (linha 176):
private async Task RelayBidirecionalAsync(Sessao sessao, CancellationToken ct)
{
    var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, sessao.Cts.Token);
    var linkedToken = linkedCts.Token;

    // MODIFICADO: passar sessao para atualizar UltimaAtividade
    var tarefaClienteParaSuporte = RelayUnidirecionalAsync(
        sessao.StreamCliente!, sessao.StreamSuporte!, "Cliente->Suporte", sessao.Codigo,
        sessao, linkedToken);

    var tarefaSuporteParaCliente = RelayUnidirecionalAsync(
        sessao.StreamSuporte!, sessao.StreamCliente!, "Suporte->Cliente", sessao.Codigo,
        sessao, linkedToken);

    try
    {
        await Task.WhenAny(tarefaClienteParaSuporte, tarefaSuporteParaCliente);
    }
    catch { }
    finally
    {
        Console.WriteLine($"[SERVIDOR] Sessão {sessao.Codigo} encerrada");
        await sessao.Cts.CancelAsync();
        RemoverSessao(sessao.Codigo);
    }
}
```

### 18.6 Limpeza de sessoes ativas inativas
Expandir `LimparSessoesExpiradas` para tambem limpar sessoes ativas sem atividade:

```csharp
// MODIFICAR LimparSessoesExpiradas — adicionar limpeza de sessoes inativas:
private async Task LimparSessoesExpiradas(CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        await Task.Delay(TimeSpan.FromMinutes(5), ct);

        // Log de recursos
        var processo = System.Diagnostics.Process.GetCurrentProcess();
        var memMB = processo.WorkingSet64 / 1024 / 1024;
        var threads = processo.Threads.Count;
        Console.WriteLine($"[SERVIDOR] Recursos: {memMB} MB RAM | {threads} threads | " +
            $"{_totalSessoesAtivas}/{Configuracao.MaxSessoesSimultaneas} sessoes | " +
            $"{_conexoesPorIp.Count} IPs unicos");

        if (memMB > 400)
            Console.WriteLine($"[SERVIDOR] AVISO: Memoria alta ({memMB} MB)");

        // 1. Limpar sessoes SEM suporte que expiraram (ja existia)
        var semSuporte = _sessoes
            .Where(s => s.Value.Suporte == null &&
                        DateTime.UtcNow - s.Value.CriadoEm > TimeSpan.FromMinutes(Configuracao.TimeoutSemSuporte))
            .Select(s => s.Key)
            .ToList();

        // 2. NOVO: Limpar sessoes COM suporte mas sem atividade
        var inativas = _sessoes
            .Where(s => s.Value.Suporte != null &&
                        DateTime.UtcNow - s.Value.UltimaAtividade > TimeSpan.FromMinutes(Configuracao.TimeoutInatividade))
            .Select(s => s.Key)
            .ToList();

        foreach (var codigo in semSuporte)
        {
            Console.WriteLine($"[SERVIDOR] Sessão {codigo} expirada (sem suporte), removendo...");
            RemoverSessao(codigo);
        }

        foreach (var codigo in inativas)
        {
            Console.WriteLine($"[SERVIDOR] Sessão {codigo} inativa ha {Configuracao.TimeoutInatividade} min, removendo...");
            RemoverSessao(codigo);
        }

        // 3. NOVO: Limpar IPs com contador zerado (evitar memory leak no dicionario)
        var ipsZerados = _conexoesPorIp
            .Where(kv => kv.Value <= 0)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var ip in ipsZerados)
            _conexoesPorIp.TryRemove(ip, out _);
    }
}
```

### 18.7 Timeout na espera de resposta do cliente (ConectarSuporteAsync)
Atualmente, quando o suporte conecta, o servidor espera a resposta do cliente **infinitamente** (linha 155). Se o cliente nao responder, o suporte fica pendurado:

```csharp
// MODIFICAR ConectarSuporteAsync (linha 154-155):
// ANTES:
var resposta = await sessao.StreamCliente!.ReceberAsync(ct);

// DEPOIS:
var resposta = await sessao.StreamCliente!.ReceberComTimeoutAsync(
    Configuracao.TimeoutConexaoMs, ct); // 15 segundos para aceitar/recusar
```

### Verificacao Fase 18
```bash
# Teste 1: Desconectar cliente puxando cabo de rede (ou kill -9 do processo)
#          Servidor deve detectar e limpar sessao em ~180s (3x timeout de 60s)
#          Log: "timeout apos 180s sem dados, desconectando"

# Teste 2: Deixar sessao conectada sem atividade por 30 min
#          Sessao deve ser limpa automaticamente
#          Log: "Sessão XXXXXX inativa ha 30 min, removendo..."

# Teste 3: Suporte conecta mas cliente nao aceita em 15s
#          Suporte recebe "Sessão recusada" apos 15s (nao fica pendurado)

# Teste 4: Verificar logs periodicos
sudo journalctl -u acesso-remoto -f
# Deve mostrar a cada 5 min info de sessoes + recursos + IPs
```

---

## Resumo Final

```
FASE 1:  App Unificado ────────── 9 arquivos novos, 2 movidos
FASE 2:  TLS/SSL ──────────────── 1 novo (TlsHelper), 3 modificados
FASE 3:  Performance ──────────── 0 novos, 4 modificados
FASE 4:  Chat ─────────────────── 2 novos (ServicoChat, PainelChat)
FASE 5:  Clipboard ────────────── 2 novos (ClipboardMonitor, ServicoClipboard)
FASE 6:  Transferencia ────────── 2 novos (ServicoTransferencia, FormFileManager)
FASE 7:  Reconexao ────────────── 0 novos, 3 modificados
FASE 8:  Multi-Monitor ────────── 0 novos, 3 modificados
FASE 9:  Modo Privacidade ─────── 1 novo (ModoPrivacidade)
FASE 10: Gravacao ─────────────── 1 novo (ServicoGravacao)
FASE 11: Acesso Autonomo ──────── 1 novo (ServicoAcessoAutonomo)
FASE 12: Reinicio Remoto ──────── 1 novo (GerenciadorSistema)
FASE 13: Whiteboard ───────────── 1 novo (overlay + servico)
FASE 14: App Android (Viewer) ─── 5 novos (projeto MAUI - acessar PCs)
FASE 15: Android Host ─────────── 7 novos (ser acessado remotamente)
FASE 16: Swap + OOM Protection ── 0 novos, 1 modificado + config VM
FASE 17: Limite Sessoes + Rate ── 0 novos, 3 modificados
FASE 18: Timeouts + Deteccao ──── 0 novos, 4 modificados
```

| Fase | Arquivos novos | Modificados | Esforco |
|------|---------------|-------------|---------|
| 1 | 9 | 2 | Grande |
| 2 | 1 | 3 | Medio |
| 3 | 0 | 4 | Medio |
| 4 | 2 | 2 | Pequeno |
| 5 | 2 | 1 | Medio |
| 6 | 2 | 1 | Grande |
| 7 | 0 | 3 | Medio |
| 8 | 0 | 3 | Medio |
| 9 | 1 | 2 | Medio |
| 10 | 1 | 1 | Medio |
| 11 | 1 | 1 | Medio |
| 12 | 1 | 1 | Pequeno |
| 13 | 1 | 1 | Medio |
| 14 | 5 | 0 | Grande |
| 15 | 7 | 2 | Grande |
| 16 | 0 | 1 + VM | Pequeno |
| 17 | 0 | 3 | Medio |
| 18 | 0 | 4 | Medio |
