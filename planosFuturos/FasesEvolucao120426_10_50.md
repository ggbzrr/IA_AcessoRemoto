# Plano Consolidado — Fases 4 a 18 (pós 3.5)

## Contexto

As Fases 1–3.5 já estão em produção: app Windows unificado, TLS/SSL obrigatório, codec H.264 nativo via DXGI Desktop Duplication + Media Foundation (segmentos mp4 fragmentados). Isso invalida partes do plano original em [planosFuturos/FasesEvolucao.md](planosFuturos/FasesEvolucao.md), que foi escrito quando o fluxo de vídeo ainda era JPEG por frame. Este plano reavalia Fases 4–18 contra o código atual e propõe a execução de todas de uma vez, em ordem de dependência.

### Estado atual relevante
- [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs) já contém: `MensagemChat=40`, vídeo `FrameVideo=20`, `SolicitarKeyframe=21`, `AckFrame=22`, `NegociarVideo=23`, input 30/31. **Faltam** tipos para reconexão, clipboard, arquivos, monitores, privacidade, autônomo, reinício, anotação, Android.
- [src/AcessoRemoto.App/Video/](src/AcessoRemoto.App/Video/) tem `CapturaDxgi`, `ConversorNv12`, `EncoderH264`, `DecoderH264`. Captura hoje é full desktop (bounding box de todos os monitores) — não aceita índice de monitor.
- [src/AcessoRemoto.App/Services/ServicoCompartilhamento.cs](src/AcessoRemoto.App/Services/ServicoCompartilhamento.cs) opera em segmentos mp4 via `EnviarVideoAsync`. Gravação e multi-monitor precisam ser repensadas a partir desse fluxo, não de JPEG.
- [src/AcessoRemoto.Servidor/ServidorRelay.cs](src/AcessoRemoto.Servidor/ServidorRelay.cs) tem `Sessao`, `RelayBidirecionalAsync`, `LimparSessoesExpiradas` (30min). Sem rate limit, sem `MaxSessoes`, sem token de reconexão, sem timeout real de leitura.

### Divergências-chave do plano original
1. **Gravação (Fase 10)**: plano original define formato `.arec` com JPEG bytes. Com H.264, o correto é concatenar segmentos mp4 num arquivo `.mp4` de sessão (ou container fragmentado). Formato `.arec` é descartado.
2. **Multi-monitor (Fase 8)**: `CapturarTelaJpeg(indice)` não existe mais. A mudança passa a ser em `CapturaDxgi` (aceitar `OutputIndex`) + reinicializar `EncoderH264` quando o monitor alvo muda (resolução pode mudar). Trocar monitor = novo segmento/keyframe.
3. **Android Host (Fase 15)**: o plano usa JPEG e `Mensagem.DeBytes(FrameTela)`. Com H.264 no PC, o mais simples é manter Android enviando **JPEG** via novo tipo `FrameJpeg` (mais leve que portar MediaCodec), e o `ServicoVisualizacao` detectar o tipo e renderizar adequadamente. Alternativa mais fiel: MediaCodec H.264 no Android enfileirando em segmentos compatíveis com `DecoderH264`. Recomendação: **MediaCodec H.264** para reutilizar decoder existente.
4. **Fase 4 (Chat)**: `MensagemChat=40` já existe. Só falta `DadosChat`, `ServicoChat`, `PainelChat` — nenhuma mudança no servidor.
5. **Reconexão (Fase 7)**: como o transporte agora é TLS + segmentos H.264, a reconexão precisa explicitamente pedir keyframe (`SolicitarKeyframe=21`) ao retomar o relay.

---

## Ordem de execução proposta

Agrupadas por custo e risco, independentes entre si dentro de cada grupo:

**Grupo A — Servidor hardening (Fases 16, 17, 18)** — faz primeiro, estabiliza base.
**Grupo B — Features de transporte leve (Fases 4, 5, 7)** — chat, clipboard, reconexão.
**Grupo C — Features de I/O pesadas (Fases 6, 10)** — arquivos, gravação de segmentos H.264.
**Grupo D — Captura/entrada estendida (Fases 8, 9, 11, 12, 13)** — multi-monitor, privacidade, autônomo, reinício, whiteboard.
**Grupo E — Android (Fases 14 e 15)** — projeto MAUI novo; maior isolamento, último.

---

## Grupo A — Servidor hardening

### Fase 16 — Swap + OOM + monitoramento (servidor VM)
- Na VM Oracle: `fallocate 2G /swapfile`, `mkswap`, `swapon`, fstab, `vm.swappiness=10`.
- systemd unit `acesso-remoto.service`: adicionar `OOMScoreAdjust=-900`, `MemoryMax=700M`, `MemoryHigh=500M`.
- [src/AcessoRemoto.Servidor/ServidorRelay.cs](src/AcessoRemoto.Servidor/ServidorRelay.cs) `LimparSessoesExpiradas`: log periódico `WorkingSet64`, threads, contador de sessões.

### Fase 17 — Limite de sessões + rate limiting
- [src/AcessoRemoto.Comum/Modelos.cs](src/AcessoRemoto.Comum/Modelos.cs) `Configuracao`: `MaxSessoesSimultaneas=500`, `MaxConexoesPorIp=5`, `MaxMensagensPorSegundo=120` (vídeo H.264 gera ~30 msgs/s por lado; manter folga alta).
- [src/AcessoRemoto.Servidor/ServidorRelay.cs](src/AcessoRemoto.Servidor/ServidorRelay.cs):
  - Campos: `ConcurrentDictionary<string,int> _conexoesPorIp`, `int _totalSessoesAtivas`.
  - `TratarConexaoAsync`: rejeitar se acima dos limites, retornando `TipoMensagem.Erro`.
  - `RemoverSessao`: `Interlocked.Decrement(ref _totalSessoesAtivas)`.
  - `RelayUnidirecionalAsync`: throttle de mensagens/segundo; **whitelist** `FrameVideo`, `AckFrame`, `Heartbeat`, `SolicitarKeyframe` do rate limit (ou usar bucket separado), senão estrangula vídeo.

### Fase 18 — Timeouts reais + limpeza de sessões inativas
- [src/AcessoRemoto.Comum/Modelos.cs](src/AcessoRemoto.Comum/Modelos.cs): `TimeoutInatividade=30`, `TimeoutRelayInativoMs=60000`, `TimeoutSemSuporte=30`.
- [src/AcessoRemoto.Comum/ProtocoloStream.cs](src/AcessoRemoto.Comum/ProtocoloStream.cs): novo `ReceberComTimeoutAsync(int timeoutMs, CancellationToken ct)`.
- [src/AcessoRemoto.Servidor/ServidorRelay.cs](src/AcessoRemoto.Servidor/ServidorRelay.cs):
  - `Sessao`: `UltimaAtividade` (DateTime).
  - `RelayUnidirecionalAsync(..., Sessao sessao, ...)`: usar timeout, atualizar `UltimaAtividade`, quebrar após 3 timeouts consecutivos tentando heartbeat.
  - `ConectarSuporteAsync`: usar `ReceberComTimeoutAsync(TimeoutConexaoMs)` ao esperar resposta do cliente (hoje é infinito).
  - `LimparSessoesExpiradas`: também remover sessões ativas inativas e IPs zerados de `_conexoesPorIp`.

---

## Grupo B — Chat, Clipboard, Reconexão

### Fase 4 — Chat
- [src/AcessoRemoto.Comum/Modelos.cs](src/AcessoRemoto.Comum/Modelos.cs): `DadosChat { Remetente, Texto, Hora }`.
- Novo [src/AcessoRemoto.App/Services/ServicoChat.cs](src/AcessoRemoto.App/Services/ServicoChat.cs): escuta `ServicoConexao.OnMensagemRecebida` filtrando `MensagemChat`; `EnviarMensagemAsync` publica local + envia.
- Novo [src/AcessoRemoto.App/UI/PainelChat.cs](src/AcessoRemoto.App/UI/PainelChat.cs) (UserControl): RichTextBox + TextBox + Button. Método `Vincular(ServicoChat)`.
- Embutir `PainelChat` em [src/AcessoRemoto.App/UI/FormTelaRemota.cs](src/AcessoRemoto.App/UI/FormTelaRemota.cs) (painel lateral colapsável) e opcionalmente em `PainelCompartilhar` quando a sessão estiver ativa.
- Servidor: nenhuma mudança (tipo 40 já faz relay).

### Fase 5 — Clipboard compartilhado
- [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs): `ClipboardSync=50`.
- [src/AcessoRemoto.Comum/Modelos.cs](src/AcessoRemoto.Comum/Modelos.cs): `DadosClipboard { Tipo, ConteudoTexto, ConteudoImagem }`.
- Novo [src/AcessoRemoto.App/Win32/ClipboardMonitor.cs](src/AcessoRemoto.App/Win32/ClipboardMonitor.cs): `NativeWindow` com `AddClipboardFormatListener`, evento `OnClipboardMudou`.
- Novo [src/AcessoRemoto.App/Services/ServicoClipboard.cs](src/AcessoRemoto.App/Services/ServicoClipboard.cs): escuta monitor local e `OnMensagemRecebida`, usa flag `_atualizandoRemoto` e hash do último conteúdo para evitar loop; limite 5 MB.
- Instanciar em `FormPrincipal` (após `ServicoConexao` conectar) e em `FormTelaRemota`. Toggle na toolbar do `FormTelaRemota`.

### Fase 7 — Reconexão automática
- [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs): `ReconectarCliente=10`, `TokenReconexao=11`.
- [src/AcessoRemoto.Servidor/ServidorRelay.cs](src/AcessoRemoto.Servidor/ServidorRelay.cs):
  - `Sessao`: `string TokenReconexao = Guid.NewGuid().ToString()`, `bool ClienteDesconectado`.
  - Após enviar código, enviar `TokenReconexao` ao cliente.
  - Handler `ReconectarCliente` em `TratarConexaoAsync`: localizar sessão pelo token, trocar `Cliente`/`StreamCliente`, reanexar relay, notificar suporte com `SolicitarKeyframe` para recuperar vídeo (suporte rearma decoder).
  - Em `RelayUnidirecionalAsync`, se lado cliente cair: marcar `ClienteDesconectado=true`, grace period 2 min, aguardar reconexão antes de encerrar sessão.
- [src/AcessoRemoto.App/Services/ServicoConexao.cs](src/AcessoRemoto.App/Services/ServicoConexao.cs): armazenar `_tokenReconexao`, método `ReconectarAsync` com backoff exponencial 2s→30s, evento `OnTentativaReconexao`.
- [src/AcessoRemoto.App/Services/ServicoVisualizacao.cs](src/AcessoRemoto.App/Services/ServicoVisualizacao.cs): ao reconectar, limpar `DecoderH264` (novo instance), reenviar `SolicitarKeyframe`.

---

## Grupo C — Arquivos e Gravação

### Fase 6 — Transferência de arquivos
- [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs): `ArquivoInicio=60`, `ArquivoDados=61`, `ArquivoFim=62`, `ArquivoCancelar=63`, `ListarDiretorio=64`, `ConteudoDiretorio=65`.
- Modelos: `DadosArquivoInicio`, `DadosArquivoChunk`, `DadosArquivoFim`, `SolicitacaoDiretorio`, `ItemDiretorio`, `RespostaDiretorio` (conforme plano original, que ainda serve).
- Novo [src/AcessoRemoto.App/Services/ServicoTransferenciaArquivos.cs](src/AcessoRemoto.App/Services/ServicoTransferenciaArquivos.cs): chunks de 64 KB, SHA-256, progresso, cancelamento; dicionário de recebimentos em andamento.
- Novo [src/AcessoRemoto.App/UI/FormFileManager.cs](src/AcessoRemoto.App/UI/FormFileManager.cs): 2 ListView (local/remoto), botões Enviar/Baixar/Atualizar, ProgressBar, chamado via botão no `FormTelaRemota`.
- **Atenção**: arquivos competem por banda com vídeo. Rate limit da Fase 17 não pode estrangular — adicionar os tipos 60-65 ao bucket de dados (separado do vídeo).

### Fase 10 — Gravação (repensada para H.264)
- Descartar formato `.arec` do plano original.
- Novo [src/AcessoRemoto.App/Services/ServicoGravacao.cs](src/AcessoRemoto.App/Services/ServicoGravacao.cs): recebe os **segmentos mp4** já prontos (em `ServicoVisualizacao`, antes de decodificar), escreve cada um como arquivo em `%APPDATA%/AcessoRemoto/Gravacoes/<sessao>/seg_0000.mp4`, mantém `manifest.json` com `{segmento, timestampUtc, bytes}`.
- Pós-sessão (opcional, futuro): concatenação via `ffmpeg -f concat` fora do app. Por ora, pasta com segmentos + manifest é suficiente para replay manual.
- Hook: em `ServicoVisualizacao`, expor evento `OnSegmentoRecebido(byte[] mp4)` e consumi-lo pelo `ServicoGravacao`. Toggle na toolbar do `FormTelaRemota`: Iniciar/Parar.

---

## Grupo D — Captura/entrada estendida

### Fase 8 — Multi-monitor (adaptado ao DXGI)
- [src/AcessoRemoto.App/Video/CapturaDxgi.cs](src/AcessoRemoto.App/Video/CapturaDxgi.cs):
  - Construtor/propriedade `IndiceMonitor` (-1 = bounding box atual; 0..N = output DXGI específico).
  - Enumerar `IDXGIOutput` via `IDXGIAdapter.EnumOutputs`; criar `OutputDuplication` do monitor escolhido.
  - Método `TrocarMonitor(int novo)` que solta `OutputDuplication` atual e recria.
- [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs): `InfoMonitores=24`, `SelecionarMonitor=25`.
- Modelos: `DadosMonitor { Indice, Nome, Largura, Altura, X, Y, EPrimario }`, `RespostaMonitores { List<DadosMonitor> }`.
- [src/AcessoRemoto.App/Services/ServicoCompartilhamento.cs](src/AcessoRemoto.App/Services/ServicoCompartilhamento.cs):
  - Ao iniciar vídeo, enviar `InfoMonitores` com `Screen.AllScreens`.
  - Handler `SelecionarMonitor`: chamar `CapturaDxgi.TrocarMonitor`, **descartar `EncoderH264` atual e criar novo** (resolução pode mudar), forçar keyframe no primeiro segmento.
- [src/AcessoRemoto.App/UI/FormTelaRemota.cs](src/AcessoRemoto.App/UI/FormTelaRemota.cs): toolbar dinâmica com botões de monitor ao receber `InfoMonitores`; clique envia `SelecionarMonitor`.

### Fase 9 — Modo privacidade
- [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs): `ModoPrivacidade=70`.
- Novo [src/AcessoRemoto.App/Win32/ModoPrivacidade.cs](src/AcessoRemoto.App/Win32/ModoPrivacidade.cs): forms pretos fullscreen por monitor, `BlockInput(true)`, label "Sessão em andamento".
- **Importante**: DXGI continua capturando a tela real por baixo (`BlockInput` só bloqueia entrada física). Verificar que os forms pretos não aparecem na captura — usar `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` (Win10 2004+) para garantir que a tela preta local não "apareça" ao suporte. Sem isso, o remoto veria preto junto. Solução alternativa: excluir os forms via flag.
- Integrado em `PainelCompartilhar` como toggle, comandado por mensagem do suporte.

### Fase 11 — Acesso autônomo (senha pré-definida)
- [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs): `SolicitarAcessoAutonomo=71`, `SenhaAutonoma=72`.
- Novo [src/AcessoRemoto.App/Services/ServicoAcessoAutonomo.cs](src/AcessoRemoto.App/Services/ServicoAcessoAutonomo.cs): PBKDF2-SHA256 (100k iter, salt 16B), arquivo `%APPDATA%/AcessoRemoto/autonomo.json`. Métodos `DefinirSenha`, `ValidarSenha`, `Habilitado`.
- `ServicoCompartilhamento`: quando `Habilitado`, pular `SolicitacaoConexao` e validar contra `SenhaAutonoma` enviada pelo suporte.
- [src/AcessoRemoto.App/UI/FormPrincipal.cs](src/AcessoRemoto.App/UI/FormPrincipal.cs): `NotifyIcon` no tray, minimizar para tray quando autônomo ativo, menu "Sair".

### Fase 12 — Reinício remoto com reconexão
- Depende de Fase 7 (token).
- [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs): `ReinicioRemoto=73`.
- Novo [src/AcessoRemoto.App/Win32/GerenciadorSistema.cs](src/AcessoRemoto.App/Win32/GerenciadorSistema.cs):
  - Salva token de reconexão em `%APPDATA%/AcessoRemoto/reconexao_token.txt`.
  - Grava `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\AcessoRemotoReconexao="<exe> --reconectar"`.
  - `shutdown /r /t 5`.
- `Program.cs`: se argumento `--reconectar`, ler token, chamar `ServicoConexao.ReconectarAsync` automaticamente, apagar token e chave Run após sucesso.

### Fase 13 — Whiteboard / anotações
- [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs): `Anotacao=80`, `LimparAnotacoes=81`.
- Modelo `DadosAnotacao { Tipo, X1, Y1, X2, Y2, Cor, Espessura, Texto }` (coordenadas 0–1 relativas).
- [src/AcessoRemoto.App/UI/FormTelaRemota.cs](src/AcessoRemoto.App/UI/FormTelaRemota.cs): `Panel` transparente sobre o PictureBox, lista de anotações, `Paint` desenha baseando-se em `ClientSize` atual. Toolbar: Linha/Seta/Retângulo/Círculo/Texto/Limpar. Mouse no modo anotação não envia eventos para o host.
- `ServicoCompartilhamento` no lado do host não desenha nada; apenas o lado visualizador renderiza, mas ambos recebem o mesmo stream. Para compartilhar entre dois visualizadores (futuro), adiar.

---

## Grupo E — Android (MAUI)

Nota geral: criar o projeto depois que Grupos A–D estão estáveis. `AcessoRemoto.Comum` é 100% portável; reutilizar direto.

### Fase 14 — Android controller (acessar PCs pelo celular)
- Novo `src/AcessoRemoto.Mobile/` com `TargetFramework=net10.0-android`, `UseMaui=true`, ref para `AcessoRemoto.Comum`.
- Reutilizar `ServicoConexao` e `ServicoVisualizacao`.
- **Problema**: `DecoderH264` atual usa Media Foundation (Windows-only). Para Android, criar `AcessoRemoto.Mobile/Video/DecoderH264Android.cs` usando `Android.Media.MediaCodec`. Abstrair por interface `IDecoderH264` em `AcessoRemoto.Comum` e injetar.
- Páginas MAUI: `PaginaConectar.xaml` (servidor/porta/código), `PaginaTelaRemota.xaml` (Image + gestos), `PaginaChat.xaml`.
- `TouchInputHandler`: tap→click, long press→right-click, pan→move, scroll→wheel. Envia `EventoMouse` com coords relativas.

### Fase 15 — Android host (ser acessado a partir de PC)
- Novo `TipoMensagem.RegistrarClienteAndroid=12` (servidor só trata como `RegistrarCliente` + flag).
- `Services/ServicoCapturaTelaAndroid.cs`: `MediaProjection` → `VirtualDisplay` → `ImageReader` → bitmap.
- **Codec**: em vez de JPEG do plano original, usar `MediaCodec` H.264 para produzir NAL units, empacotar em segmentos compatíveis com `DecoderH264` (Media Foundation do PC). Se o encapsulamento mp4 fragmentado for complexo no Android, alternativa: enviar Annex-B NAL units dentro de um novo `TipoMensagem.FrameH264Raw=26`, e no PC implementar caminho paralelo no `DecoderH264` que aceita Annex-B (MF aceita via `MFVideoFormat_H264`). **Recomendação**: NAL raw com novo tipo.
- `Services/ServicoAcessibilidade.cs`: `AccessibilityService` + `GestureDescription` para tap, long press, swipe, pinch, scroll. XML `@xml/accessibility_service_config`.
- `Services/ForegroundService.cs`: `TypeMediaProjection`, canal de notificação "Low".
- `Services/ServicoCompartilhamentoAndroid.cs`: orquestra captura + acessibilidade + conexão.
- `Pages/PaginaCompartilhar.xaml[.cs]`: UI + solicitação de `MediaProjection` via `StartActivityForResult`.
- `MainActivity.cs`: `OnActivityResult` entrega `MediaProjection` à página.
- `AndroidManifest.xml`: permissões `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_MEDIA_PROJECTION`, `INTERNET`, `POST_NOTIFICATIONS`.

---

## Arquivos críticos a editar/criar

**Editar:**
- [src/AcessoRemoto.Comum/TipoMensagem.cs](src/AcessoRemoto.Comum/TipoMensagem.cs) — +~18 tipos novos
- [src/AcessoRemoto.Comum/Modelos.cs](src/AcessoRemoto.Comum/Modelos.cs) — novos DTOs + constantes
- [src/AcessoRemoto.Comum/ProtocoloStream.cs](src/AcessoRemoto.Comum/ProtocoloStream.cs) — `ReceberComTimeoutAsync`
- [src/AcessoRemoto.Servidor/ServidorRelay.cs](src/AcessoRemoto.Servidor/ServidorRelay.cs) — limites, rate, timeout, reconexão
- [src/AcessoRemoto.App/Services/ServicoConexao.cs](src/AcessoRemoto.App/Services/ServicoConexao.cs) — reconexão automática
- [src/AcessoRemoto.App/Services/ServicoCompartilhamento.cs](src/AcessoRemoto.App/Services/ServicoCompartilhamento.cs) — monitores, privacidade, autônomo
- [src/AcessoRemoto.App/Services/ServicoVisualizacao.cs](src/AcessoRemoto.App/Services/ServicoVisualizacao.cs) — evento `OnSegmentoRecebido`, chat bind
- [src/AcessoRemoto.App/Video/CapturaDxgi.cs](src/AcessoRemoto.App/Video/CapturaDxgi.cs) — suporte a monitor específico
- [src/AcessoRemoto.App/UI/FormPrincipal.cs](src/AcessoRemoto.App/UI/FormPrincipal.cs) — tray, autônomo
- [src/AcessoRemoto.App/UI/FormTelaRemota.cs](src/AcessoRemoto.App/UI/FormTelaRemota.cs) — chat, gravação, multi-monitor, anotações
- [src/AcessoRemoto.App/UI/PainelCompartilhar.cs](src/AcessoRemoto.App/UI/PainelCompartilhar.cs) — clipboard/privacidade/autônomo toggles
- [src/AcessoRemoto.App/Program.cs](src/AcessoRemoto.App/Program.cs) — flag `--reconectar`

**Criar (novos arquivos):**
- `src/AcessoRemoto.App/Services/ServicoChat.cs`
- `src/AcessoRemoto.App/Services/ServicoClipboard.cs`
- `src/AcessoRemoto.App/Services/ServicoTransferenciaArquivos.cs`
- `src/AcessoRemoto.App/Services/ServicoGravacao.cs`
- `src/AcessoRemoto.App/Services/ServicoAcessoAutonomo.cs`
- `src/AcessoRemoto.App/UI/PainelChat.cs`
- `src/AcessoRemoto.App/UI/FormFileManager.cs`
- `src/AcessoRemoto.App/Win32/ClipboardMonitor.cs`
- `src/AcessoRemoto.App/Win32/ModoPrivacidade.cs`
- `src/AcessoRemoto.App/Win32/GerenciadorSistema.cs`
- Estrutura Android: `src/AcessoRemoto.Mobile/*` (Fases 14–15)

---

## Verificação end-to-end

### Sanity por grupo
- **Grupo A**: na VM, `free -h` mostra swap 2G; `journalctl -u acesso-remoto -f` mostra log de recursos a cada 5 min; abrir 6 conexões do mesmo IP deve recusar a 6ª; deixar sessão ativa ociosa 31 min → removida.
- **Grupo B**: chat bilateral durante sessão; copiar texto/imagem num lado aparece no outro em <1s; kill -9 no cliente → servidor aguarda 2 min; cliente relança com `--reconectar` → sessão retoma, vídeo volta com keyframe.
- **Grupo C**: enviar arquivo de 100 MB com barra de progresso; SHA-256 confere no destino; durante sessão toggle "Gravar" → pasta `Gravacoes/<codigo>/` com `seg_*.mp4` + `manifest.json`; concatenar manualmente via `ffmpeg` dá vídeo reproduzível.
- **Grupo D**: toolbar lista N monitores; clicar troca o alvo (flash de keyframe); modo privacidade: tela local fica preta, remoto continua vendo desktop real (graças a `WDA_EXCLUDEFROMCAPTURE`); reinício remoto reboota e após login o app volta conectado.
- **Grupo E**: APK instala; "Conectar" abre stream H.264 de PC num Image; "Compartilhar" no celular dá código de 6 dígitos e PC consegue ver/clicar na tela Android.

### Build checks
```bash
dotnet build src/AcessoRemoto.Comum
dotnet build src/AcessoRemoto.Servidor
dotnet build src/AcessoRemoto.App
# após Fase 14:
dotnet build src/AcessoRemoto.Mobile -f net10.0-android
```

### Riscos
1. **Rate limit vs vídeo** — vídeo H.264 gera muitas mensagens; se a Fase 17 estrangular, a tela trava. Mitigação: whitelist `FrameVideo`, `AckFrame`, `SolicitarKeyframe`, `Heartbeat` no throttle ou bucket separado.
2. **Reconexão + decoder** — após reconectar, decoder H.264 precisa ser recriado e o próximo segmento precisa ser keyframe; garantir `SolicitarKeyframe` antes de retomar relay.
3. **Privacidade captura-se a si mesma** — sem `WDA_EXCLUDEFROMCAPTURE`, a tela preta aparece no suporte. Validar na API real.
4. **Multi-monitor com resolução diferente** — reinicializar `EncoderH264` invalida o stream; o lado visualizador deve receber `NegociarVideo` atualizada e recriar decoder.
5. **Android H.264** — formato de saída do `MediaCodec` pode não casar direto com `DecoderH264` (MF). Começar por Annex-B raw num tipo dedicado.
