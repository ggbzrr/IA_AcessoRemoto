# Script de Teste Manual — Acesso Remoto

> Execute este script após qualquer alteração nos arquivos principais para garantir que os fluxos críticos continuam funcionando.

---

## Preparação

- Compilar a solução em modo Release
- Ter dois computadores (ou duas sessões na mesma máquina em janelas separadas)
- Máquina A = **Cliente** (quem compartilha a tela)
- Máquina B = **Suporte** (quem visualiza e controla)

---

## Teste 1 — Fluxo Básico de Conexão

**Objetivo**: Verificar que a sessão se conecta e desconecta corretamente.

| # | Ação | Resultado Esperado |
|---|------|--------------------|
| 1 | Abrir app na Máquina A, clicar "Compartilhar" | Código de 6 dígitos aparece na tela |
| 2 | Abrir app na Máquina B, inserir o código e clicar "Conectar" | Máquina A exibe dialogo "Suporte quer conectar" |
| 3 | Aceitar a conexão na Máquina A | Máquina B abre a janela de tela remota com a imagem da tela A |
| 4 | Fechar a janela na Máquina B | Máquina A mostra mensagem de desconexão |
| 5 | Repetir, mas recusar na etapa 3 | Máquina B exibe mensagem de recusa |

---

## Teste 2 — Controle de Mouse (Monitor Principal)

**Objetivo**: Verificar que cliques e movimentos chegam nas coordenadas corretas.

| # | Ação | Resultado Esperado |
|---|------|--------------------|
| 1 | Conectar sessão normalmente | Tela remota visível na Máquina B |
| 2 | Na Máquina B, mover o mouse sobre a tela remota | Cursor se move na Máquina A na posição correspondente |
| 3 | Clicar no canto superior esquerdo da tela remota | Clique ocorre no canto superior esquerdo da Máquina A |
| 4 | Clicar no canto inferior direito | Clique ocorre no canto inferior direito |
| 5 | Clicar no centro da tela | Clique ocorre no centro |
| 6 | Testar clique direito | Menu de contexto abre na Máquina A |
| 7 | Testar scroll | Página rola na Máquina A |

---

## Teste 3 — Segundo Monitor

**Objetivo**: Verificar que cliques no segundo monitor chegam nas coordenadas corretas.

**Pré-requisito**: Máquina A com dois monitores conectados.

| # | Ação | Resultado Esperado |
|---|------|--------------------|
| 1 | Conectar sessão | Botões "Mon 1" e "Mon 2" aparecem na toolbar da Máquina B |
| 2 | Clicar "Mon 2" na Máquina B | Tela remota muda para mostrar o segundo monitor |
| 3 | Mover mouse sobre a tela remota | Cursor se move no segundo monitor da Máquina A |
| 4 | Clicar no canto superior esquerdo do segundo monitor | Clique ocorre no canto superior esquerdo do segundo monitor (não no primeiro) |
| 5 | Clicar no centro da tela remota | Clique ocorre no centro do segundo monitor |
| 6 | Voltar para "Mon 1" | Tela muda para o primeiro monitor, cliques voltam a funcionar corretamente |

**Indicador de falha**: Se clicar no segundo monitor e o clique ocorrer no primeiro monitor, o bug de offset de coordenadas voltou.

---

## Teste 4 — Clipboard de Texto

**Objetivo**: Verificar que cópia de texto funciona sem travar o sistema.

| # | Ação | Resultado Esperado |
|---|------|--------------------|
| 1 | Conectar sessão | Sessão ativa |
| 2 | Na Máquina A, selecionar e copiar um texto curto (Ctrl+C) | Mesmo texto disponível para colar na Máquina B |
| 3 | Na Máquina B, colar (Ctrl+V) em um editor | Texto aparece corretamente |
| 4 | Na Máquina B, copiar outro texto | Texto disponível para colar na Máquina A |
| 5 | **Teste de stress**: Copiar textos diferentes rapidamente (5x em sequência) | Teclado e mouse NÃO travam, último texto copiado é sincronizado |
| 6 | Copiar um texto com 500+ caracteres | Sincroniza sem erros |

**Indicador de falha**: Se teclado ou mouse travarem após Ctrl+C, o bug do Thread.Sleep voltou.

---

## Teste 5 — Transferência de Arquivo

**Objetivo**: Verificar que transferência de arquivos funciona completamente.

| # | Ação | Resultado Esperado |
|---|------|--------------------|
| 1 | Conectar sessão | Sessão ativa |
| 2 | Na Máquina B, clicar "Arquivos" | Janela de gerenciador de arquivos abre |
| 3 | Enviar um arquivo pequeno (< 1 MB) | Arquivo chega na Máquina A sem erro |
| 4 | Enviar um arquivo médio (5-10 MB) | Arquivo chega completo, sem corrupção |
| 5 | Enviar um arquivo grande (> 50 MB) | Transferência completa, progresso visível |
| 6 | Verificar integridade: comparar hash MD5 do arquivo original e recebido | Hashes iguais |

**Indicador de falha**: Transferência que para no meio ou arquivo corrompido indica que chunks ainda estão sendo rate-limited.

---

## Teste 6 — Teclado Remoto

**Objetivo**: Verificar que teclas chegam corretamente.

| # | Ação | Resultado Esperado |
|---|------|--------------------|
| 1 | Conectar sessão com "Controle Remoto" ativado | Sessão ativa |
| 2 | Abrir Bloco de Notas na Máquina A via controle | Abre corretamente |
| 3 | Digitar texto no teclado da Máquina B | Texto aparece no Bloco de Notas da Máquina A |
| 4 | Testar Ctrl+A, Ctrl+C, Ctrl+V | Funcionam corretamente |
| 5 | Testar teclas especiais: Enter, Backspace, Delete, Tab | Todas funcionam |
| 6 | Clicar fora da janela de tela remota (perder foco) | Teclas modificadoras (Ctrl, Shift, Alt) são liberadas na Máquina A |

---

## Teste 7 — Desconexão e Reconexão

**Objetivo**: Verificar que desconexões inesperadas são tratadas corretamente.

| # | Ação | Resultado Esperado |
|---|------|--------------------|
| 1 | Conectar sessão | Sessão ativa |
| 2 | Matar o processo da Máquina A (fechar forçado) | Máquina B exibe mensagem de desconexão e fecha a janela |
| 3 | Matar o processo da Máquina B | Máquina A retorna ao estado inicial sem travar |
| 4 | Conectar normalmente, depois cair internet por 30s | App aguarda ou mostra erro adequado |

---

## Teste 8 — Tela Cheia e Zoom

**Objetivo**: Verificar modos de visualização.

| # | Ação | Resultado Esperado |
|---|------|--------------------|
| 1 | Conectar sessão | Sessão ativa |
| 2 | Clicar "Tela Cheia" | Janela ocupa a tela toda, toolbar some |
| 3 | Testar cliques em tela cheia | Coordenadas corretas |
| 4 | Pressionar F11 ou Escape | Sai do modo tela cheia |
| 5 | Usar Ctrl+Scroll para zoom in | Imagem aumenta, scroll aparece |
| 6 | Clicar em elementos com zoom ativo | Coordenadas corretas mesmo com zoom |
| 7 | Pressionar Ctrl+0 | Zoom volta ao normal |

---

## Teste 9 — Chat

**Objetivo**: Verificar que o chat funciona durante a sessão.

| # | Ação | Resultado Esperado |
|---|------|--------------------|
| 1 | Conectar sessão | Sessão ativa |
| 2 | Ativar Chat na Máquina B | Painel de chat aparece |
| 3 | Enviar mensagem da Máquina B | Aparece na Máquina A |
| 4 | Responder da Máquina A | Aparece na Máquina B |
| 5 | Digitar no chat e usar teclado remoto ao mesmo tempo | Input do chat não vaza para controle remoto |

---

## Checklist de Regressão Rápida (após pequenas mudanças)

Execute este subset para validações rápidas:

- [ ] Conexão básica funciona (Teste 1, passos 1-4)
- [ ] Mouse clica no lugar certo no monitor principal (Teste 2, passos 3-5)
- [ ] Clipboard não trava o sistema (Teste 4, passo 5)
- [ ] Arquivo pequeno transfere corretamente (Teste 5, passo 3)
- [ ] Teclado funciona (Teste 6, passos 3-4)

---

## Registro de Bugs

Ao encontrar um bug durante os testes, registrar:

```
Data: ___________
Teste: ___________
Passo: ___________
Resultado obtido: ___________
Resultado esperado: ___________
Frequência: (sempre / às vezes / uma vez)
```
