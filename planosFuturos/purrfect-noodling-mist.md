# Plano Consolidado — Chat + Arquivos + Multi-Monitor + Android

## Contexto

Estado atual: pós-Fase 3.5 (H.264 via DXGI/Media Foundation, TLS, app Windows unificado). Protocolo já reserva `MensagemChat=40` — servidor relay não precisa de mudança para chat. Novos recursos (arquivos, multi-monitor, Android) entram como consumidores adicionais de `ServicoConexao.OnMensagemRecebida` sem reescrever fluxos existentes.

**Pontos-chave do código atual:**
- [FormPrincipal.cs](src/AcessoRemoto.App/UI/FormPrincipal.cs) hospeda `PainelCompartilhar` (host) e `PainelConectar` (suporte). Cada painel cria seu `ServicoConexao`.
- [PainelConectar.cs](src/AcessoRemoto.App/UI/PainelConectar.cs) abre [FormTelaRemota.cs](src/AcessoRemoto.App/UI/FormTelaRemota.cs) com `ServicoConexao + ServicoVisualizacao`.
- `ServicoConexao.OnMensagemRecebida` é multicast — novos serviços podem se inscrever.
- [ServicoVisualizacao.cs](src/AcessoRemoto.App/Services/ServicoVisualizacao.cs) tem `new DecoderH264()` hardcoded (Windows/MF).
- [ServicoCompartilhamento.cs](src/AcessoRemoto.App/Services/ServicoCompartilhamento.cs) `EnviarVideoAsync` usa `using var captura/encoder` — precisa refatorar para troca de monitor.
- [CapturaDxgi.cs](src/AcessoRemoto.App/Video/CapturaDxgi.cs) pega o primeiro output válido; sem seletor.
- `CalcularPosicaoRelativa` em [ServicoVisualizacao.cs:137](src/AcessoRemoto.App/Services/ServicoVisualizacao.cs#L137) é estática pública — reutilizável em qualquer plataforma para mapear coordenadas com AspectFit.

---

## Parte 0 — Tipos e modelos (primeiro passo, tudo de uma vez)

**Editar** [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs):
```csharp
// Reconexão
ReconectarCliente = 10,
TokenReconexao    = 11,

// Vídeo (multi-monitor)
InfoMonitores     = 24,
SelecionarMonitor = 25,

// Arquivos
ArquivoInicio     = 50,
ArquivoChunk      = 51,
ArquivoFim        = 52,
ArquivoCancelar   = 53,
ListarDiretorio   = 54,
RespostaDiretorio = 55,
```

**Editar** [src/AcessoRemoto.Comum/Modelos.cs](src/AcessoRemoto.Comum/Modelos.cs) — adicionar DTOs:

```csharp
// Chat
public class DadosChat
{
    public string Remetente { get; set; } = "";
    public string Texto { get; set; } = "";
    public DateTime HoraUtc { get; set; } = DateTime.UtcNow;
}

// Arquivos
public class DadosArquivoInicio
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Nome { get; set; } = "";
    public long Tamanho { get; set; }
    public string HashSha256 { get; set; } = "";
    public int TotalChunks { get; set; }
}
public class DadosArquivoChunk   // usado só no lado receptor após parse do framing binário
{
    public string Id { get; set; } = "";
    public int Indice { get; set; }
    public byte[] Dados { get; set; } = [];
}
public class DadosArquivoFim     { public string Id = ""; public bool Sucesso; public string? Erro; }
public class DadosArquivoCancelar{ public string Id = ""; }
public class SolicitacaoDiretorio{ public string Caminho = ""; }    // vazio = drives
public class ItemDiretorio       { public string Nome = ""; public long Tamanho; public bool EhPasta; public DateTime DataModificacaoUtc; }
public class RespostaDiretorio   { public string Caminho = ""; public List<ItemDiretorio> Itens = []; public string? Erro; }

// Multi-monitor
public class DadosMonitor
{
    public int Indice { get; set; }
    public string Nome { get; set; } = "";
    public int Left { get; set; }      // coord absoluta desktop virtual
    public int Top { get; set; }
    public int Largura { get; set; }
    public int Altura { get; set; }
    public bool EPrimario { get; set; }
}
public class RespostaMonitores   { public List<DadosMonitor> Monitores = []; public int IndiceAtivo; }
public class SolicitacaoMonitor  { public int Indice { get; set; } }
```

**Constantes em `Configuracao`:**
```csharp
public const int  ArquivoTamanhoChunk  = 64 * 1024;            // 64 KB
public const long ArquivoTamanhoMaximo = 5L * 1024 * 1024 * 1024; // 5 GB
public const int  ArquivoChunksEmVoo   = 16;
```

**Criar** [src/AcessoRemoto.Comum/IDecoderVideo.cs](src/AcessoRemoto.Comum/IDecoderVideo.cs):
```csharp
public interface IDecoderVideo : IDisposable
{
    int Largura { get; }
    int Altura { get; }
    List<byte[]> DecodificarBytes(byte[] segmento); // BGRA raw por frame
}
```

---

## Parte 1 — Fila de prioridade em `ServicoConexao` (pré-requisito para o resto)

Sem priorização, upload de arquivo grande mata o vídeo (TC-20.1). É barato e essencial.

**Editar** [src/AcessoRemoto.App/Services/ServicoConexao.cs](src/AcessoRemoto.App/Services/ServicoConexao.cs):
- Trocar envio direto por duas filas `Channel<Mensagem>`:
  - **Alta**: `FrameVideo`, `EventoMouse`, `EventoTeclado`, `MensagemChat`, `NegociarVideo`, `InfoMonitores`, `SelecionarMonitor`, `ArquivoInicio/Fim/Cancelar`, `ListarDiretorio`, `RespostaDiretorio`, controle de sessão.
  - **Baixa**: `ArquivoChunk`.
- Worker único: `while (!ct) { if (alta.TryRead) enviar; else if (baixa.TryRead) enviar; else await WaitToRead(alta || baixa); }`.
- `EnviarAsync(Mensagem)` roteia pela tabela de tipos.

---

## Parte 2 — Reconexão automática (pré-requisito para Android)

Sem isto, Android perde sessão a cada troca de Wi-Fi/4G e TC-18.1/18.2 falham.

**Servidor** [src/AcessoRemoto.Servidor/ServidorRelay.cs](src/AcessoRemoto.Servidor/ServidorRelay.cs):
- `Sessao` ganha `string TokenReconexao = Guid.NewGuid().ToString("N")` e `DateTime? DesconectadoEm`.
- Ao enviar `CodigoSessao` ao host, enviar também `TokenReconexao`.
- Quando um lado cai, marcar `DesconectadoEm = UtcNow`, manter sessão em grace period de **2 min**.
- Novo handler `ReconectarCliente { Token }`: se encontrar sessão com token válido e dentro do grace, re-vincular socket e notificar o outro lado com `SolicitarKeyframe` (para rearmar decoder H.264).

**Cliente** `ServicoConexao`:
- Guardar `_tokenReconexao` recebido.
- `OnDesconectado` dispara loop de reconexão com backoff exponencial 2→4→8→16→30s (teto), até 2 min.
- Ao reconectar, enviar `ReconectarCliente(token)`.

---

## Parte 3 — Chat

### 3.1 `ServicoChat` (novo)
**Criar** [src/AcessoRemoto.App/Services/ServicoChat.cs](src/AcessoRemoto.App/Services/ServicoChat.cs):
- Construtor `(ServicoConexao conexao, string nomeLocal)`. Subscribe em `OnMensagemRecebida` filtrando `MensagemChat`.
- `List<DadosChat> _historico`; `IReadOnlyList<DadosChat> Historico`.
- `EnviarAsync(string texto)`: cria `DadosChat` com `HoraUtc = UtcNow`, adiciona ao histórico, dispara `OnMensagemRecebida` local (eco), envia via conexão.
- Handler de recebido: **só adiciona se `Remetente != nomeLocal`** (evita duplicar eco se algum dia o relay refletir).
- `Dispose()`: remove handler **antes** de limpar estado.

### 3.2 `PainelChat` (novo UserControl)
**Criar** [src/AcessoRemoto.App/UI/PainelChat.cs](src/AcessoRemoto.App/UI/PainelChat.cs):
- `RichTextBox` read-only central; `TextBox _txtEntrada` + `Button "Enviar"` no rodapé; Enter envia.
- Renderização: `[{HoraUtc.ToLocalTime():HH:mm}] Remetente: texto`. Remetente local em cinza, remoto em negrito.
- **`public bool EntradaComFoco { get; private set; }`** alimentado por `_txtEntrada.GotFocus/LostFocus`. Usado como guard de teclado pelo `FormTelaRemota`.
- `Vincular(ServicoChat)`: assina evento, repinta histórico, marshal de UI via `BeginInvoke`.
- `Desvincular()`: remove handler.

### 3.3 Integração UI
**`FormTelaRemota`:**
- `SplitContainer` vertical: Panel1 = PictureBox, Panel2 = `PainelChat` (largura 280, `Panel2Collapsed=true`).
- Botão toolbar "Chat" alterna collapse; badge opcional de não lidas.
- Construtor instancia `new ServicoChat(conexao, "Suporte")`; `FormClosed` chama `Dispose()`.
- `KeyDown/KeyUp/MouseWheel`: `if (_painelChat.EntradaComFoco) return;` **antes** de encaminhar evento ao host.

**`PainelCompartilhar`:**
- Após sessão aceita, instancia `new ServicoChat(_conexao, "Host")` e embute `PainelChat` em `GroupBox` expansível abaixo dos botões.
- `Encerrar()` chama `Dispose()`.

---

## Parte 4 — Transferência de Arquivos

### 4.1 `ServicoTransferenciaArquivos` (novo)
**Criar** [src/AcessoRemoto.App/Services/ServicoTransferenciaArquivos.cs](src/AcessoRemoto.App/Services/ServicoTransferenciaArquivos.cs):

Construtor `(ServicoConexao conexao)`:
- `PastaDownloads = Path.Combine(Environment.GetFolderPath(UserProfile), "Downloads", "AcessoRemoto");`
- `Directory.CreateDirectory(PastaDownloads);`
- Assina `OnMensagemRecebida`.

Estado: `ConcurrentDictionary<string, TransferenciaEnvio>` e `...Recebimento>`.

Eventos UI: `OnEnvioIniciado`, `OnProgresso(id, bytes, total, direcao)`, `OnEnvioConcluido`, `OnRecebimentoConcluido`, `OnDiretorioRecebido`.

**Envio (`EnviarArquivoAsync`):**
1. `var fi = new FileInfo(caminho); if (fi.Length > ArquivoTamanhoMaximo) throw`.  ← **fail-fast antes do hash**
2. SHA-256 via `IncrementalHash`.
3. Enviar `ArquivoInicio` JSON.
4. Loop `for (indice=0..TotalChunks-1)`:
   - Ler chunk, enviar via `Mensagem.DeBytes(ArquivoChunk, framing)` — **framing binário** `[IdLen:1][IdBytes:N][Indice:4BE][Dados:…]` (evita overhead base64).
   - `OnProgresso`; checar `ct` e `envio.CanceladoRemoto`.
5. `ArquivoFim { Sucesso=true }`. Em erro: `Sucesso=false, Erro=ex.Message`.
6. `finally`: remover do dicionário.

**Recebimento:**
- `ArquivoInicio`: validar `Tamanho <= ArquivoTamanhoMaximo` **antes** de abrir stream. Sanitizar nome — ordem: `Path.GetFileName` → remover `Path.GetInvalidFileNameChars()` → se vazio, rejeitar → resolver duplicata `_1/_2`. Gravar como `<nome>.part`.
- `ArquivoChunk`: parse do framing binário; escrever no stream; atualizar `IncrementalHash`; `OnProgresso`.
- `ArquivoFim`: fechar, comparar hash, renomear `.part` → final ou deletar se hash falhar.
- `ArquivoCancelar`: fechar+deletar `.part` ou sinalizar envio.
- `ListarDiretorio`: enumerar com `DirectoryInfo.EnumerateFileSystemInfos` em try/catch **por item** (permissão negada em 1 arquivo não derruba lista). Caminho vazio → `DriveInfo.GetDrives()`. Enviar `RespostaDiretorio` (com `Erro` preenchido se falhou geral).
- `RespostaDiretorio`: dispara `OnDiretorioRecebido`.

### 4.2 `FormFileManager` (novo)
**Criar** [src/AcessoRemoto.App/UI/FormFileManager.cs](src/AcessoRemoto.App/UI/FormFileManager.cs):
- `SplitContainer` vertical: painel local e painel remoto, cada um com `TextBox` caminho + "Ir"/"Acima" + `ListView Details` (Nome, Tamanho, Modificado, Tipo).
- Rodapé: `Button "Enviar →"`, `ProgressBar`, `Label` status, `Button "Cancelar"`.
- `Load`: `servico.SolicitarDiretorioAsync("")` para raiz remota; popula local de `Environment.SpecialFolder.UserProfile`.
- Assina `OnDiretorioRecebido`, `OnProgresso`, `OnEnvioConcluido`.
- Botão Enviar: para cada seleção local, `Task.Run(() => servico.EnviarArquivoAsync(...))` **com `.ContinueWith(t => MostrarErro(t.Exception), TaskScheduler.FromCurrentSynchronizationContext())`** (não engolir exceção).
- `FormClosed`: cancelar `CancellationTokenSource` próprio e desvincular eventos. **Não** dar `Dispose` no serviço (pertence à sessão).
- v1: só upload (local→remoto). Download remoto fica como TODO.

### 4.3 Integração
**`FormTelaRemota`:** construtor instancia `ServicoTransferenciaArquivos(conexao)`; botão toolbar "Arquivos" abre `new FormFileManager(servico).Show(this)`.
**`PainelCompartilhar`:** instancia o serviço após sessão aceita e deixa rodando (host só serve listagens e recebe arquivos); `Encerrar()` dá Dispose.

### 4.4 Segurança v1
- Limite 5 GB, validado dos dois lados.
- Arquivos salvos **sempre** em `PastaDownloads`; nunca em caminho recebido do remoto (path traversal neutralizado).
- Sem whitelist de listagem (sessão já foi explicitamente aprovada); diálogo de consentimento = v2.
- Remetente do chat é unauthenticated — aceito como risco v1.

---

## Parte 5 — Multi-Monitor

### 5.1 `CapturaDxgi`
**Editar** [src/AcessoRemoto.App/Video/CapturaDxgi.cs](src/AcessoRemoto.App/Video/CapturaDxgi.cs):
- Construtor `CapturaDxgi(int outputIndex = 0)`. Loop de inicialização só chama `DuplicateOutput` quando `encontrados == outputIndex`. Se índice inexistente, fallback GDI da primária (comportamento atual).
- Novo `public static List<DadosMonitor> ListarMonitores()`: cria factory+adapter, itera `EnumOutputs`, preenche `Nome = desc.DeviceName`, `Left/Top/Largura/Altura` de `desc.DesktopCoordinates`, `EPrimario = i==0`. `try/finally` sempre libera factory/adapter/output.

### 5.2 `ServicoCompartilhamento`
**Editar** [ServicoCompartilhamento.cs](src/AcessoRemoto.App/Services/ServicoCompartilhamento.cs):
- Campos: `private volatile int _indiceMonitorAlvo = 0; private volatile bool _trocarMonitor;`
- Handler novo em `TratarMensagem`:
  ```csharp
  case TipoMensagem.SelecionarMonitor:
      var sol = msg.PayloadJson<SolicitacaoMonitor>();
      if (sol != null) { _indiceMonitorAlvo = sol.Indice; _trocarMonitor = true; }
      break;
  ```
- `EnviarVideoAsync` — **refatorar** `using var captura/encoder` para declarações manuais em `try/finally`:
  ```csharp
  CapturaDxgi? captura = null;
  EncoderH264? encoder = null;
  try {
      captura = new CapturaDxgi(0);
      // ... init, NegociarVideo ...
      var infoMon = new RespostaMonitores { Monitores = CapturaDxgi.ListarMonitores(), IndiceAtivo = 0 };
      await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.InfoMonitores, infoMon), ct);

      while (!ct.IsCancellationRequested && _suporteConectado) {
          if (_trocarMonitor) {
              _trocarMonitor = false;
              var anterior = captura;
              var nova = new CapturaDxgi(_indiceMonitorAlvo);
              if (nova.Largura <= 0 || nova.Altura <= 0) {
                  nova.Dispose();
                  OnLog?.Invoke($"Monitor {_indiceMonitorAlvo} inválido, mantendo atual");
                  await _conexao.EnviarAsync(Mensagem.DeTexto(TipoMensagem.Erro, "Monitor inválido"));
                  continue;
              }
              anterior.Dispose();
              encoder!.Dispose();
              captura = nova;
              w = captura.Largura & ~1; h = captura.Altura & ~1;
              encoder = new EncoderH264(w, h, fps, bitrateMaxKbps);
              await _conexao.EnviarAsync(Mensagem.DeJson(TipoMensagem.NegociarVideo,
                  new CapacidadesVideo { LarguraMax=w, AlturaMax=h, FpsMax=fps, BitrateMaxKbps=bitrateMaxKbps }));
              SimuladorEntrada.DefinirMonitorAlvo(captura.Left, captura.Top, w, h); // item 5.4
              continue;
          }
          // ... captura + encode + envio de segmento ...
      }
  } finally {
      try { encoder?.FinalizarSegmento(); } catch { }
      encoder?.Dispose();
      captura?.Dispose();
  }
  ```

### 5.3 `ServicoVisualizacao`
**Editar** [ServicoVisualizacao.cs](src/AcessoRemoto.App/Services/ServicoVisualizacao.cs):
- `_decoder` deixa de ser `readonly`; injetar **factory** `Func<IDecoderVideo>` no construtor (ou usar overload default que cria `DecoderH264`).
- Em `TratarFrameVideo`: se `_decoder.Largura/Altura` muda entre segmentos, **recriar** o decoder (`_decoder.Dispose(); _decoder = _factory();`) para evitar artefatos na troca de monitor.
- Adicionar `public event Action<RespostaMonitores>? OnMonitoresRecebidos;` e case `InfoMonitores` em `TratarMensagem`.
- `public async Task SelecionarMonitorAsync(int indice) => await _conexao.EnviarAsync(Mensagem.DeJson(SelecionarMonitor, new SolicitacaoMonitor { Indice = indice }));`

### 5.4 `SimuladorEntrada`
- Adicionar `static Rectangle _monitorAlvo = Rectangle.Empty;`
- `DefinirMonitorAlvo(int left, int top, int w, int h) => _monitorAlvo = new Rectangle(left, top, w, h);`
- `MoverMouse(double relX, double relY)`: mapear para `[left..left+w, top..top+h]` via `SetCursorPos(left + relX*w, top + relY*h)`. Default (sem troca) usa a primária.

### 5.5 Toolbar de monitores
**`FormTelaRemota`:** assinar `_visualizacao.OnMonitoresRecebidos` **no construtor** (antes do loop de drenagem começar — senão perde o primeiro `InfoMonitores`). Criar dinamicamente `RadioButton`s na toolbar; clique dispara `SelecionarMonitorAsync`. Limpar lista antes de recriar (`_botoesMonitor`) para evitar duplicação.

---

## Parte 6 — `IDecoderVideo` + injeção

**Editar** [DecoderH264.cs](src/AcessoRemoto.App/Video/DecoderH264.cs): implementar `IDecoderVideo`. Manter `List<Bitmap> Decodificar` para compat e adicionar `List<byte[]> DecodificarBytes` retornando BGRA raw.

**Editar** `ServicoVisualizacao`: aceitar `IDecoderVideo` via construtor (mais factory); na UI Windows, converter `byte[]` BGRA → `Bitmap` no handler ou manter evento `OnFrameBitmap` para Windows e `OnFrameBgra(byte[], int w, int h)` para Android.

---

## Parte 7 — App Android (MAUI Controller)

**Pré-requisito:** Partes 2 (reconexão) e 6 (IDecoderVideo) implementadas.

### 7.1 Projeto
**Criar** `src/AcessoRemoto.Mobile/AcessoRemoto.Mobile.csproj` (`net10.0-android`, `UseMaui=true`, referência a `AcessoRemoto.Comum`). Adicionar ao `.sln`. Adicionar `SkiaSharp.Views.Maui.Controls`.

`AndroidManifest.xml`: apenas `android.permission.INTERNET`.

### 7.2 `DecoderH264Android`
**Criar** `src/AcessoRemoto.Mobile/Video/DecoderH264Android.cs` (implementa `IDecoderVideo`):
- `MediaExtractor` alimentado por arquivo temporário (segmento mp4 escrito em `Path.GetTempFileName()+".mp4"`, deletado após uso).
- `MediaCodec.CreateDecoderByType(mime)` com `Configure(fmt, surface: null, ...)`, output em `COLOR_FormatYUV420Flexible`.
- Loop dequeue input/output com `BufferInfo`.
- Ao dequeuing output: `decoder.GetOutputImage(outIdx)` (API 21+) → helper `YuvParaBgra(Image) → byte[]` convertendo planes Y/U/V → BGRA. Retornar `List<byte[]>`.
- `Largura/Altura` lidos de `decoder.OutputFormat`.

### 7.3 UI SkiaSharp
**Criar** `Pages/PaginaTelaRemota.xaml`:
```xml
<Grid>
  <skia:SKCanvasView x:Name="canvasTela" PaintSurface="OnPaintSurface">
    <skia:SKCanvasView.GestureRecognizers>
      <PointerGestureRecognizer PointerPressed="OnPointerPressed"
                                PointerReleased="OnPointerReleased"
                                PointerMoved="OnPointerMoved" />
    </skia:SKCanvasView.GestureRecognizers>
  </skia:SKCanvasView>
  <HorizontalStackLayout VerticalOptions="End">
    <Button Text="Chat" Clicked="BtnChat" />
    <Button Text="Scroll" Clicked="BtnScroll" />
    <Button Text="Monitores" x:Name="btnMon" IsVisible="False" />
    <Button Text="Desconectar" Clicked="BtnDesconectar" />
  </HorizontalStackLayout>
</Grid>
```
- `SKBitmap _frame;` atualizado em `OnFrameBgra` (marshal via `MainThread.BeginInvokeOnMainThread` → `_frame = SKBitmap.FromPixels(...)` → `canvasTela.InvalidateSurface()`).
- `OnPaintSurface` desenha `_frame` com AspectFit calculado manualmente.

### 7.4 Gestos
**Criar** `Services/TouchInputHandler.cs`:
- `Rel(double x, double y)` usa **`ServicoVisualizacao.CalcularPosicaoRelativa(x, y, imgW, imgH, boxW, boxH)`** — mesma lógica AspectFit do Windows. Dimensões da imagem vêm do evento `OnResolucaoAtualizada`.
- `PointerPressed`: guardar `(x, y, Stopwatch.StartNew())`.
- `PointerMoved`: se delta > 10px, marcar como pan e disparar `Move`.
- `PointerReleased`:
  - Se nunca virou pan e duração < 200ms → `OnTap` (LeftDown+Up).
  - Se nunca virou pan e duração ≥ 500ms → `OnLongPress` (RightDown+Up).
  - Caso contrário nada (o pan já emitiu Moves).
- Scroll v1: botão "Scroll" entra em modo drag-vertical-como-rodinha; 2-finger pan fica como TODO (MAUI não expõe nativo).

### 7.5 Fluxo de navegação / DI
**Criar** `Pages/PaginaConectar.xaml`:
- `Entry` servidor (default `64.181.179.174:7890`), `Entry` código, `Button "Conectar"`.
- No click: cria `ServicoConexao`, `DecoderH264Android`, `ServicoVisualizacao(conexao, () => new DecoderH264Android())`, `ServicoChat`, `ServicoTransferenciaArquivos`. Passa para `PaginaTelaRemota` via `Shell.Current.GoToAsync(..., parametros)` ou holder estático de sessão. **Nenhum** dos serviços é singleton.
- Erros via `DisplayAlert`.

**Criar** `Pages/PaginaChat.xaml`: `CollectionView` + `Entry` + "Enviar", vinculado ao mesmo `ServicoChat` da sessão.

**`MauiProgram.cs`:** registra apenas páginas como `AddTransient`. Serviços de sessão não vão no DI.

---

## Parte 8 — Hardening servidor (pode ir em paralelo com Parte 7)

**Editar** [ServidorRelay.cs](src/AcessoRemoto.Servidor/ServidorRelay.cs):
- Limites: `MaxSessoesSimultaneas = 500`, `MaxConexoesPorIp = 5`. Rejeitar com `Erro("Limite atingido")`.
- Rate limit: **120 msg/s por conexão**, **com whitelist** que exclui `FrameVideo`, `AckFrame`, `EventoMouse`, `EventoTeclado`, `ArquivoChunk`. Controle/chat/listagem contam para o limite.
- `ProtocoloStream.ReceberComTimeoutAsync` (timeout 60s) + `Sessao.UltimaAtividade` → sessões inativas >30 min são encerradas.
- **Segundo suporte na mesma sessão** (TC-20.3): se `sessao.Suporte != null`, novo `ConectarSuporte` recebe `SessaoRecusada("Sessão já em uso")`. Garantir comportamento explícito.
- Systemd: swap 2 GB + `OOMScoreAdjust=-900`.

---

## Parte 9 — Acesso autônomo (opcional, solo use-case)

- Senha PBKDF2-SHA256 persistida em `%APPDATA%/AcessoRemoto/autonomo.json`.
- Quando habilitado, host aceita automaticamente suporte que envie a senha correta (novo `TipoMensagem.SenhaAutonoma` ou dentro de `RespostaConexao`).
- System tray via `NotifyIcon` — minimizar para tray em vez de fechar.
- Auto-start opcional via `HKCU\...\Run`.

---

## Ordem de execução

1. **Parte 0** — tipos/modelos/`IDecoderVideo`.
2. **Parte 1** — fila de prioridade em `ServicoConexao`.
3. **Parte 2** — reconexão automática (pré-req Android).
4. **Parte 3** — Chat.
5. **Parte 4** — Arquivos.
6. **Parte 5** — Multi-monitor.
7. **Parte 6** — `IDecoderVideo` + injeção no `ServicoVisualizacao`.
8. **Parte 7** — Android MAUI.
9. **Parte 8** — Hardening servidor.
10. **Parte 9** — Acesso autônomo.

## Build checks

```bash
dotnet build src/AcessoRemoto.Comum
dotnet build src/AcessoRemoto.App
dotnet build src/AcessoRemoto.Servidor
dotnet build src/AcessoRemoto.Mobile -f net10.0-android   # após Parte 7
```

## Resumo de arquivos

**Editar:**
- [Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs) — +10 tipos
- [Comum/Modelos.cs](src/AcessoRemoto.Comum/Modelos.cs) — DTOs + constantes
- [Comum/ProtocoloStream.cs](src/AcessoRemoto.Comum/ProtocoloStream.cs) — `ReceberComTimeoutAsync`
- [App/Services/ServicoConexao.cs](src/AcessoRemoto.App/Services/ServicoConexao.cs) — filas de prioridade + reconexão
- [App/Services/ServicoCompartilhamento.cs](src/AcessoRemoto.App/Services/ServicoCompartilhamento.cs) — troca de monitor
- [App/Services/ServicoVisualizacao.cs](src/AcessoRemoto.App/Services/ServicoVisualizacao.cs) — `IDecoderVideo`, monitores
- [App/Video/CapturaDxgi.cs](src/AcessoRemoto.App/Video/CapturaDxgi.cs) — seletor de output + `ListarMonitores`
- [App/Video/DecoderH264.cs](src/AcessoRemoto.App/Video/DecoderH264.cs) — implementa `IDecoderVideo`
- [App/Win32/SimuladorEntrada.cs](src/AcessoRemoto.App/Win32/SimuladorEntrada.cs) — `DefinirMonitorAlvo`
- [App/UI/FormTelaRemota.cs](src/AcessoRemoto.App/UI/FormTelaRemota.cs) — SplitContainer chat, botão arquivos, toolbar monitores, guard de foco
- [App/UI/PainelCompartilhar.cs](src/AcessoRemoto.App/UI/PainelCompartilhar.cs) — instanciar serviços, embutir `PainelChat`
- [Servidor/ServidorRelay.cs](src/AcessoRemoto.Servidor/ServidorRelay.cs) — reconexão, hardening, rejeição de 2º suporte

**Criar:**
- `src/AcessoRemoto.Comum/IDecoderVideo.cs`
- `src/AcessoRemoto.App/Services/ServicoChat.cs`
- `src/AcessoRemoto.App/Services/ServicoTransferenciaArquivos.cs`
- `src/AcessoRemoto.App/UI/PainelChat.cs`
- `src/AcessoRemoto.App/UI/FormFileManager.cs`
- `src/AcessoRemoto.Mobile/` (projeto MAUI completo)

## Fora de escopo (TODOs)

- Download remoto → local no `FormFileManager`.
- Diálogo de consentimento no host antes de `ListarDiretorio`.
- Histórico de chat persistido entre sessões.
- Modo Privacidade (tela preta + BlockInput).
- 2-finger scroll nativo no Android.
- Android como host.
- Autenticação de remetente do chat.

---

## Casos de Teste

Convenções: **HOST** acessado; **SUPORTE** acessa; **RELAY** em `64.181.179.174:7890`; **ANDROID** = app MAUI.

### TC-0 — Sessão base
Gerar código no HOST → SUPORTE conecta → vídeo H.264 flui, FPS > 0 → mouse controla HOST. Pré-requisito para todos os outros.

### TC-1 — Chat caminho feliz
Abrir painel Chat no SUPORTE → enviar "Olá" (aparece imediato local + no HOST) → HOST responde (aparece nos dois) → fechar painel preserva histórico.

### TC-2 — Guard de foco
Com "Controle Remoto" ativo, focar `_txtEntrada` → digitar "abc" só atinge o campo, HOST não recebe teclas → clicar PictureBox → tecla volta a ir para HOST. Valida `EntradaComFoco`.

### TC-3 — Chat stress
20 mensagens rápidas sem perda; mensagem de 1000 chars íntegra; simultâneas dos dois lados sem duplicata; mensagem vazia ignorada.

### TC-4 — Ciclo de vida chat
Encerrar e recriar sessão 5x → memória estável (sem leak de handlers). Fechar `FormTelaRemota` com chat aberto não gera `ObjectDisposedException`.

### TC-5 — Listagem de diretório
SUPORTE abre `FormFileManager` → painel remoto lista drives → navegar em `C:\Users\...\Desktop` → botão "Acima" sobe → caminho manual inválido mostra erro sem crash. `C:\Windows\System32` com arquivos sem permissão lista o que é possível (graças ao try/catch por item).

### TC-6 — Envio pequeno
Enviar 100 KB → chega em `Downloads\AcessoRemoto\` → SHA-256 confere → segundo envio com mesmo nome gera `_1`.

### TC-7 — Envio grande
Enviar 500 MB → progresso suave → **FPS do vídeo ≥ 10 durante upload** (fila de prioridade) → hash confere. Tentativa de 6 GB rejeitada instantaneamente sem alocar stream.

### TC-8 — Cancelamento
Iniciar 200 MB → cancelar em 20% → `.part` deletado → nova transferência funciona normalmente.

### TC-9 — Segurança de arquivos
Nome `..\..\Windows\evil.exe` saneado para `evil.exe` em `Downloads\AcessoRemoto\`. Nome `/etc/passwd` saneado. Hash errado no `ArquivoFim` → arquivo deletado + erro.

### TC-10 — Ciclo de vida arquivos
Fechar `FormFileManager` durante upload cancela e remove `.part`. Desconexão durante upload não deixa estado pendurado.

### TC-11 — Enumeração de monitores
HOST 2 monitores → toolbar mostra 2 botões. HOST 1 monitor → nenhum botão. Os botões aparecem imediatamente (assinatura no construtor, não no Load).

### TC-12 — Troca de monitor
Clicar "Monitor 2" → tela muda em ≤ 1 segmento → resolução atualiza → cursor move no monitor 2 (valida `DefinirMonitorAlvo`). Voltar para "Monitor 1" OK. Monitor fisicamente desconectado: captura nova falha, captura anterior é mantida, `Erro` é reportado — sem crash nem loop.

### TC-13 — Troca sob carga
Trocar monitor durante upload de 100 MB → upload continua + vídeo retorna em ~1s. Trocar 10x rápido → estabiliza no último sem leak. Decoder do suporte é recriado quando resolução muda.

### TC-14 — Android conexão
APK instalado → digitar servidor + código → tela aparece no `SKCanvasView` → FPS > 0 → rotação portrait/landscape sem reinício.

### TC-15 — Android gestos
Tap no canto superior esquerdo da imagem (não da view!) → clique em (~0.02, ~0.02) no HOST — valida que `CalcularPosicaoRelativa` com AspectFit é usada. Long-press → right-click. Pan → mover mouse. Botão Scroll + drag vertical → rodinha.

### TC-16 — Android chat
Mensagens Android ↔ Windows em tempo real.

### TC-17 — Android multi-monitor
HOST 2 monitores → botão "Monitores" aparece → selecionar Monitor 2 → toque cai no Monitor 2 do HOST.

### TC-18 — Android ciclo de vida
Minimizar e voltar: **reconexão automática** restabelece sessão (depende da Parte 2). Trocar Wi-Fi→4G: mesmo. "Desconectar" explícito fecha sessão limpa.

### TC-19 — Regressão
Sessão sem chat/arquivos flui como antes; `Controle Remoto` desmarcado não envia input mas chat continua; TLS inalterado; `dotnet build` sem warnings novos.

### TC-20 — Carga combinada
Upload 100 MB + chat + vídeo simultâneos: FPS ≥ 10, chat < 2s, upload OK. Trocar monitor durante upload: ambos continuam. Segundo suporte no mesmo código: `SessaoRecusada("Sessão já em uso")`.

### Dicas
- SHA-256: `Get-FileHash -Algorithm SHA256` (PowerShell) ou `certutil -hashfile`.
- Arquivo 500 MB: loop PowerShell com `RandomNumberGenerator.Fill`.
- Logs servidor: `sudo journalctl -u acesso-remoto -f`.
- Leak check: comparar `(Get-Process AcessoRemoto.App).WorkingSet64 / 1MB` antes/depois de 5 ciclos — crescimento aceitável < 20 MB.
