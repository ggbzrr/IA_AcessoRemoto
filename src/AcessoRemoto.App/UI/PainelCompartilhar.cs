using AcessoRemoto.App.Services;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.UI;

public class PainelCompartilhar : UserControl
{
    private ServicoConexao? _conexao;
    private ServicoCompartilhamento? _compartilhamento;
    private readonly ServicoAcessoAutonomo _autonomo = new();
    private ServicoChat? _chat;
    private ServicoTransferenciaArquivos? _transferencia;
    private CancellationTokenSource? _cts;
    private bool _sessaoAtiva;
    private int _bitrateMaxKbps = 2000;

    private Button _btnGerar = null!;
    private Button _btnEncerrar = null!;
    private Label _lblCodigo = null!;
    private Label _lblStatus = null!;
    private Panel _panelIndicador = null!;
    private TextBox _txtLog = null!;
    private ComboBox _cmbQualidade = null!;
    private Button _btnChat = null!;
    private bool _chatAberto;

    public PainelChat ChatPanel { get; } = new PainelChat();
    public event Action<PainelChat, bool>? OnChatToggle;

    public Func<(string servidor, int porta)>? ObterConfigServidor;

    public PainelCompartilhar()
    {
        InitUI();
    }

    private void InitUI()
    {
        Size = new Size(320, 780);
        BackColor = Color.FromArgb(30, 30, 46);

        var lblTitulo = new Label
        {
            Text = "Compartilhar Tela",
            Font = new Font("Segoe UI", 13F, FontStyle.Bold),
            ForeColor = Color.FromArgb(137, 180, 250),
            AutoSize = true,
            Location = new Point(10, 8)
        };

        var lblSubtitulo = new Label
        {
            Text = "Gere um codigo para receber suporte",
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.FromArgb(166, 173, 200),
            AutoSize = true,
            Location = new Point(12, 32)
        };

        _btnGerar = new Button
        {
            Text = "Gerar Codigo de Sessao",
            Location = new Point(10, 60),
            Size = new Size(300, 40),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(137, 180, 250),
            ForeColor = Color.FromArgb(30, 30, 46),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnGerar.FlatAppearance.BorderSize = 0;
        _btnGerar.Click += BtnGerar_Click;

        var panelCodigo = new Panel
        {
            Location = new Point(10, 110),
            Size = new Size(300, 85),
            BackColor = Color.FromArgb(40, 40, 60)
        };

        var lblCodigoLabel = new Label
        {
            Text = "Codigo da Sessao:",
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(166, 173, 200),
            Location = new Point(10, 8),
            AutoSize = true
        };

        _lblCodigo = new Label
        {
            Text = "------",
            Font = new Font("Segoe UI", 28F, FontStyle.Bold),
            ForeColor = Color.FromArgb(166, 227, 161),
            TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(10, 30),
            Size = new Size(280, 48)
        };

        panelCodigo.Controls.Add(lblCodigoLabel);
        panelCodigo.Controls.Add(_lblCodigo);

        _lblStatus = new Label
        {
            Text = "Desconectado",
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(243, 139, 168),
            Location = new Point(10, 205),
            AutoSize = true
        };

        _panelIndicador = new Panel
        {
            Size = new Size(10, 10),
            Location = new Point(300, 208),
            BackColor = Color.FromArgb(243, 139, 168)
        };

        _btnEncerrar = new Button
        {
            Text = "Encerrar Sessao",
            Location = new Point(160, 200),
            Size = new Size(150, 28),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(243, 139, 168),
            ForeColor = Color.FromArgb(30, 30, 46),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Visible = false,
            Cursor = Cursors.Hand
        };
        _btnEncerrar.FlatAppearance.BorderSize = 0;
        _btnEncerrar.Click += BtnEncerrar_Click;

        var grpConfig = new GroupBox
        {
            Text = "Qualidade maxima",
            ForeColor = Color.FromArgb(166, 173, 200),
            Font = new Font("Segoe UI", 8.5F),
            Location = new Point(10, 235),
            Size = new Size(300, 70)
        };

        _cmbQualidade = new ComboBox
        {
            Location = new Point(10, 25),
            Size = new Size(280, 28),
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(40, 40, 60),
            ForeColor = Color.FromArgb(205, 214, 244),
            Font = new Font("Segoe UI", 9F)
        };
        _cmbQualidade.Items.AddRange(new object[]
        {
            "Baixa (500 kbps)",
            "Media (2 Mbps)",
            "Alta (5 Mbps)",
            "Ultra (10 Mbps)"
        });
        _cmbQualidade.SelectedIndex = 1;
        _cmbQualidade.SelectedIndexChanged += (_, _) =>
        {
            _bitrateMaxKbps = _cmbQualidade.SelectedIndex switch
            {
                0 => 500,
                1 => 2000,
                2 => 5000,
                3 => 10000,
                _ => 2000
            };
        };
        grpConfig.Controls.Add(_cmbQualidade);

        _txtLog = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Location = new Point(10, 315),
            Size = new Size(300, 100),
            BackColor = Color.FromArgb(24, 24, 37),
            ForeColor = Color.FromArgb(166, 173, 200),
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 8.5F)
        };

        _btnChat = new Button
        {
            Text = "Chat ▶",
            AutoSize = false,
            Size = new Size(300, 28),
            Location = new Point(10, 425),
            ForeColor = Color.White,
            BackColor = Color.FromArgb(60, 60, 90),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F),
            Enabled = false,
            Cursor = Cursors.Hand
        };
        _btnChat.FlatAppearance.BorderSize = 0;
        _btnChat.Click += (_, _) => ToggleChat();

        Controls.Add(lblTitulo);
        Controls.Add(lblSubtitulo);
        Controls.Add(_btnGerar);
        Controls.Add(panelCodigo);
        Controls.Add(_lblStatus);
        Controls.Add(_panelIndicador);
        Controls.Add(_btnEncerrar);
        Controls.Add(grpConfig);
        Controls.Add(_txtLog);
        Controls.Add(_btnChat);
    }

    private void ToggleChat()
    {
        _chatAberto = !_chatAberto;
        _btnChat.Text = _chatAberto ? "Chat ◀" : "Chat ▶";
        OnChatToggle?.Invoke(ChatPanel, _chatAberto);
    }

    private void FecharChat()
    {
        if (!_chatAberto) return;
        _chatAberto = false;
        _btnChat.Text = "Chat ▶";
        OnChatToggle?.Invoke(ChatPanel, false);
    }

    private void Log(string texto)
    {
        if (InvokeRequired) { Invoke(() => Log(texto)); return; }
        _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {texto}\r\n");
    }

    private void AtualizarStatus(string texto, Color cor)
    {
        if (InvokeRequired) { Invoke(() => AtualizarStatus(texto, cor)); return; }
        _lblStatus.Text = texto;
        _lblStatus.ForeColor = cor;
        _panelIndicador.BackColor = cor;
    }

    private async void BtnGerar_Click(object? sender, EventArgs e)
    {
        if (_sessaoAtiva) return;
        _sessaoAtiva = true;
        _btnGerar.Enabled = false;

        var (servidor, porta) = ObterConfigServidor!();
        _cts = new CancellationTokenSource();

        try
        {
            AtualizarStatus("Conectando...", Color.FromArgb(249, 226, 175));
            Log($"Conectando a {servidor}:{porta}...");

            _conexao = new ServicoConexao();
            _compartilhamento = new ServicoCompartilhamento(_conexao, _autonomo);

            _conexao.OnLog += Log;
            _compartilhamento.OnLog += Log;

            _compartilhamento.OnCodigoRecebido += codigo =>
            {
                if (InvokeRequired)
                    Invoke(() =>
                    {
                        _lblCodigo.Text = codigo;
                        _btnEncerrar.Visible = true;
                    });
            };

            _compartilhamento.OnSuporteConectou += () =>
            {
                AtualizarStatus("Suporte conectado!", Color.FromArgb(166, 227, 161));
                Log("Suporte conectado! Compartilhando tela...");
                _chat = new ServicoChat(_conexao!, "Host");
                _transferencia = new ServicoTransferenciaArquivos(_conexao!);
                _transferencia.OnLog += Log;
                Invoke(() =>
                {
                    ChatPanel.Vincular(_chat);
                    _btnChat.Enabled = true;
                });
                _ = Task.Run(() => _compartilhamento!.EnviarVideoAsync(_cts!.Token, _bitrateMaxKbps));
            };

            _compartilhamento.OnSolicitacaoConexao += () =>
            {
                var result = DialogResult.None;
                Invoke(() => result = MessageBox.Show(
                    FindForm(),
                    "O suporte técnico deseja se conectar ao seu computador.\n\n" +
                    "Ele poderá ver sua tela e controlar mouse e teclado.\n\n" +
                    "Deseja permitir?",
                    "Solicitação de Acesso Remoto",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question));
                return Task.FromResult(result == DialogResult.Yes);
            };

            _compartilhamento.OnSuporteDesconectou += () =>
            {
                AtualizarStatus("Suporte desconectou", Color.FromArgb(249, 226, 175));
                Log("Suporte desconectou.");
                Invoke(() =>
                {
                    FecharChat();
                    ChatPanel.Desvincular();
                    _btnChat.Enabled = false;
                });
            };

            await _conexao.ConectarAsync(servidor, porta, _cts.Token);

            // Bug #9: start receive BEFORE register
            _ = Task.Run(() => _conexao.IniciarRecebimentoAsync(_cts.Token));
            await _compartilhamento.RegistrarAsync(_cts.Token);

            AtualizarStatus("Aguardando suporte...", Color.FromArgb(249, 226, 175));
            Log("Código gerado. Informe ao suporte técnico.");
        }
        catch (Exception ex)
        {
            Log($"Erro: {ex.Message}");
            AtualizarStatus("Erro na conexão", Color.FromArgb(243, 139, 168));
            ResetarUI();
        }
    }

    private void BtnEncerrar_Click(object? sender, EventArgs e)
    {
        try
        {
            _conexao?.EnviarAsync(Mensagem.Simples(TipoMensagem.Desconectar)).Wait();
        }
        catch { }
        Log("Sessão encerrada pelo usuário.");
        _conexao?.Desconectar();
        ResetarUI();
    }

    private void ResetarUI()
    {
        if (InvokeRequired) { Invoke(ResetarUI); return; }
        FecharChat();
        ChatPanel.Desvincular();
        _btnChat.Enabled = false;
        _sessaoAtiva = false;
        _btnGerar.Enabled = true;
        _btnEncerrar.Visible = false;
        _lblCodigo.Text = "------";
        AtualizarStatus("Desconectado", Color.FromArgb(243, 139, 168));
    }

    public void Encerrar()
    {
        try { _chat?.Dispose(); } catch { }
        try { _transferencia?.Dispose(); } catch { }
        _chat = null;
        _transferencia = null;
        try
        {
            _conexao?.EnviarAsync(Mensagem.Simples(TipoMensagem.Desconectar)).Wait();
        }
        catch { }
        _cts?.Cancel();
        _conexao?.Desconectar();
    }
}
