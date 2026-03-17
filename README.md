<div align="center">

# 🖥️ Acesso Remoto

### Sistema próprio de suporte remoto para empresas

![.NET](https://img.shields.io/badge/.NET-9.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-13-239120?style=for-the-badge&logo=csharp&logoColor=white)
![Windows](https://img.shields.io/badge/Windows-Forms-0078D6?style=for-the-badge&logo=windows&logoColor=white)
![License](https://img.shields.io/badge/Licença-MIT-green?style=for-the-badge)

**Alternativa própria ao AnyDesk e Assistência Rápida do Windows.**
Totalmente customizável e integrável ao seu sistema desktop.

[Começar](#-como-usar) · [Funcionalidades](#-funcionalidades) · [Integração](#-integração-com-seu-sistema-desktop) · [Publicação](#-publicação)

---

</div>

## 💡 Por que usar?

| | AnyDesk | Assistência Rápida | **Acesso Remoto** |
|:---|:---:|:---:|:---:|
| Gratuito sem limites | ❌ Limitado | ✅ | ✅ |
| Código customizável | ❌ | ❌ | ✅ |
| Integra com seu sistema | ❌ | ❌ | ✅ |
| Funciona atrás de NAT | ✅ | ✅ | ✅ |
| Sem dependência externa | ❌ | ❌ Microsoft | ✅ |
| Controle total da empresa | ❌ | ❌ | ✅ |

---

## 📋 Arquitetura

O sistema é composto por **3 módulos** que se comunicam via TCP:

```
┌──────────────────┐          ┌───────────────────┐          ┌──────────────────┐
│    📱 CLIENTE     │          │  🌐 SERVIDOR RELAY │          │   🛠️ SUPORTE     │
│                  │          │                   │          │                  │
│  Máquina do      │◄────────►│  Servidor central  │◄────────►│  Equipe técnica  │
│  usuário         │   TCP    │                   │   TCP    │                  │
│                  │          │  • Gerencia sessões│          │  • Visualiza tela│
│  • Gera código   │          │  • Relay de dados  │          │  • Controla mouse│
│  • Compartilha   │          │  • Heartbeat       │          │  • Controla      │
│    tela          │          │  • Auto-limpeza    │          │    teclado       │
│  • Recebe input  │          │                   │          │                  │
└──────────────────┘          └───────────────────┘          └──────────────────┘
```

### Fluxo de uma sessão

```
1. Usuário abre o Cliente → conecta ao Servidor → recebe código (ex: 847293)
2. Usuário informa o código ao suporte (telefone, chat, etc)
3. Suporte digita o código no app de Suporte → conecta ao Servidor
4. Servidor pergunta ao Cliente: "Aceita a conexão?"
5. Usuário clica "Sim" → tela é compartilhada em tempo real
6. Suporte controla mouse e teclado remotamente
```

---

## 🚀 Como Usar

### Pré-requisitos

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) instalado
- Windows 10/11

### 1️⃣ Iniciar o Servidor Relay

O servidor relay é o intermediário central. Deve rodar em uma máquina com IP acessível (servidor da empresa, VPS, etc).

```bash
cd src/AcessoRemoto.Servidor
dotnet run
```

> Porta padrão: **7890**. Use `dotnet run -- 8080` para porta personalizada.

### 2️⃣ No computador do USUÁRIO (que precisa de suporte)

```bash
cd src/AcessoRemoto.Cliente
dotnet run
```

1. Informe o endereço do servidor relay (ex: `192.168.1.100`)
2. Clique em **"Gerar Código de Sessão"**
3. Um **código de 6 dígitos** será gerado
4. Informe este código ao suporte técnico
5. Quando o suporte se conectar, **aprove a conexão**

### 3️⃣ Na máquina do SUPORTE TÉCNICO

```bash
cd src/AcessoRemoto.Suporte
dotnet run
```

1. Informe o endereço do servidor relay
2. Digite o **código de 6 dígitos** fornecido pelo usuário
3. Clique em **"Conectar"**
4. Aguarde o cliente aprovar
5. A tela remota será exibida em tempo real
6. Use mouse e teclado para controlar remotamente

> 💡 Desmarque **"Controle Remoto"** para modo somente visualização.

---

## ✅ Funcionalidades

| Funcionalidade | Status |
|:---|:---:|
| Compartilhamento de tela em tempo real | ✅ |
| Controle de mouse (mover, clicar, scroll) | ✅ |
| Controle de teclado completo | ✅ |
| Código de sessão de 6 dígitos | ✅ |
| Aprovação obrigatória pelo cliente | ✅ |
| Servidor relay (funciona atrás de NAT/firewall) | ✅ |
| Heartbeat (detecção automática de desconexão) | ✅ |
| Compressão JPEG dos frames | ✅ |
| Limpeza automática de sessões expiradas | ✅ |
| Interface dark mode moderna | ✅ |
| Modo somente visualização | ✅ |

---

## 🏗️ Estrutura do Projeto

```
AcessoRemoto/
├── AcessoRemoto.sln                   # Solução principal
├── README.md
├── .gitignore
│
└── src/
    ├── AcessoRemoto.Comum/            # 📦 Biblioteca compartilhada
    │   ├── TipoMensagem.cs            #    Enum dos tipos de mensagem
    │   ├── Mensagem.cs                #    Serialização do protocolo
    │   ├── ProtocoloStream.cs         #    Leitura/escrita sobre TCP
    │   └── Modelos.cs                 #    DTOs e configurações
    │
    ├── AcessoRemoto.Servidor/         # 🌐 Servidor Relay (Console)
    │   ├── Program.cs                 #    Ponto de entrada
    │   └── ServidorRelay.cs           #    Lógica do relay
    │
    ├── AcessoRemoto.Cliente/          # 📱 App do Usuário (WinForms)
    │   ├── Program.cs
    │   ├── FormCliente.cs             #    Formulário + lógica
    │   ├── Form1.Designer.cs          #    Layout da interface
    │   ├── CapturaTela.cs             #    Captura via Win32 API
    │   └── SimuladorEntrada.cs        #    Simula mouse/teclado
    │
    └── AcessoRemoto.Suporte/         # 🛠️ App do Suporte (WinForms)
        ├── Program.cs
        ├── FormSuporte.cs             #    Formulário + lógica
        └── Form1.Designer.cs          #    Layout da interface
```

---

## 🔌 Integração com seu Sistema Desktop

### Opção 1: Botão "Solicitar Suporte"

Adicione referência aos projetos `AcessoRemoto.Comum` e `AcessoRemoto.Cliente`:

```csharp
// No seu sistema desktop, adicione um botão "Solicitar Suporte"
private void BtnSuporte_Click(object sender, EventArgs e)
{
    var formCliente = new AcessoRemoto.Cliente.FormCliente();
    formCliente.Show();
}
```

### Opção 2: Integração profunda

Use as classes `ProtocoloStream`, `CapturaTela` e `SimuladorEntrada` diretamente no seu código para uma integração customizada.

---

## ⚙️ Configurações

Configurações padrão em `src/AcessoRemoto.Comum/Modelos.cs`:

| Parâmetro | Valor Padrão | Descrição |
|:---|:---:|:---|
| `PortaPadrao` | `7890` | Porta TCP do servidor relay |
| `QualidadeJpegPadrao` | `40` | Qualidade JPEG (1-100). Menor = menos banda |
| `IntervaloCapturaMs` | `150` | Intervalo entre frames (~6-7 FPS) |
| `HeartbeatIntervalMs` | `5000` | Intervalo de heartbeat |
| `TimeoutConexaoMs` | `15000` | Timeout de conexão |

---

## 🔒 Segurança

- **Aprovação obrigatória** — O cliente sempre precisa aceitar a conexão
- **Códigos criptográficos** — Gerados com `RandomNumberGenerator`
- **Expiração automática** — Sessões não utilizadas são removidas após 30 min
- **Limite de tamanho** — Mensagens limitadas a 10MB para prevenir abusos

### Recomendações para produção

| Recomendação | Descrição |
|:---|:---|
| 🔐 TLS/SSL | Configure certificado SSL para criptografar o tráfego |
| 👤 Autenticação | Adicione login para a equipe de suporte |
| 📝 Auditoria | Registre todas as sessões em log persistente |
| 🛡️ Firewall | Libere apenas a porta do relay no firewall |

---

## 📦 Publicação

Crie executáveis independentes (sem necessidade de .NET instalado na máquina destino):

```bash
# Servidor (para o servidor da empresa)
dotnet publish src/AcessoRemoto.Servidor -c Release -r win-x64 --self-contained -o publish/Servidor

# Cliente (para distribuir aos usuários)
dotnet publish src/AcessoRemoto.Cliente -c Release -r win-x64 --self-contained -o publish/Cliente

# Suporte (para a equipe técnica)
dotnet publish src/AcessoRemoto.Suporte -c Release -r win-x64 --self-contained -o publish/Suporte
```

---

## 🛣️ Roadmap

- [ ] Chat integrado entre suporte e cliente
- [ ] Transferência de arquivos
- [ ] Gravação de sessões
- [ ] Criptografia TLS nativa
- [ ] Suporte a múltiplos monitores
- [ ] Autenticação da equipe de suporte
- [ ] Dashboard web para gerenciar sessões

---

## 📄 Licença

Este projeto está sob a licença MIT. Veja o arquivo [LICENSE](LICENSE) para detalhes.

---

<div align="center">

**Feito com ❤️ em C# .NET 9**

</div>
