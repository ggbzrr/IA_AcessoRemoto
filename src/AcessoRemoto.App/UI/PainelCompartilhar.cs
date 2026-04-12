using AcessoRemoto.App.Services;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.UI;

public class PainelCompartilhar : UserControl
{
    private ServicoConexao? _conexao;
    private ServicoCompartilhamento? _compartilhamento;
    private CancellationTokenSource? _cts;
    private bool _sessaoAtiva;
    private readonly ConfiguracaoCaptura _config = new();

    private Button _btnGerar = null!;
    private Button _btnEncerrar = null!;
    private Label _lblCodigo = null!;
    private Label _lblStatus = null!;
    private Panel _panelIndicador = null!;
    private TextBox _txtLog = null!;
    private TrackBar _trkQualidade = null!;
    private TrackBar _trkFps = null!;
    private TrackBar _trkEscala = null!;
    private Label _lblQualidade = null!;
    private Label _lblFps = null!;
    private Label _lblEscala = null!;

    public Func<(string servidor, int porta)>? ObterConfigServidor;

    public PainelCompartilhar()
    {
        InitUI();
    }

    private void InitUI()
    {
        Size = new Size(320, 560);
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
            Text = "Qualidade",
            ForeColor = Color.FromArgb(166, 173, 200),
            Font = new Font("Segoe UI", 8.5F),
            Location = new Point(10, 235),
            Size = new Size(300, 170)
        };

        _lblQualidade = NovoLabelConfig("Qualidade JPEG: 40", 15);
        _trkQualidade = NovoTrackBar(30, 15, 95, 40);
        _trkQualidade.Scroll += (_, _) =>
        {
            _config.AtualizarDoUI(alvo: _trkQualidade.Value);
            _lblQualidade.Text = $"Qualidade JPEG: {_trkQualidade.Value}";
        };

        _lblFps = NovoLabelConfig("FPS alvo: 7", 75);
        _trkFps = NovoTrackBar(90, 1, 30, 7);
        _trkFps.Scroll += (_, _) =>
        {
            _config.AtualizarDoUI(intervalo: 1000 / _trkFps.Value);
            _lblFps.Text = $"FPS alvo: {_trkFps.Value}";
        };

        _lblEscala = NovoLabelConfig("Escala: 50%", 135);
        _trkEscala = NovoTrackBar(150, 25, 100, 50);
        _trkEscala.Scroll += (_, _) =>
        {
            _config.AtualizarDoUI(escala: _trkEscala.Value / 100.0);
            _lblEscala.Text = $"Escala: {_trkEscala.Value}%";
        };

        grpConfig.Controls.Add(_lblQualidade);
        grpConfig.Controls.Add(_trkQualidade);
        grpConfig.Controls.Add(_lblFps);
        grpConfig.Controls.Add(_trkFps);
        grpConfig.Controls.Add(_lblEscala);
        grpConfig.Controls.Add(_trkEscala);

        _txtLog = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Location = new Point(10, 415),
            Size = new Size(300, 135),
            BackColor = Color.FromArgb(24, 24, 37),
            ForeColor = Color.FromArgb(166, 173, 200),
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 8.5F)
        };

        Controls.Add(lblTitulo);
        Controls.Add(lblSubtitulo);
        Controls.Add(_btnGerar);
        Controls.Add(panelCodigo);
        Controls.Add(_lblStatus);
        Controls.Add(_panelIndicador);
        Controls.Add(_btnEncerrar);
        Controls.Add(grpConfig);
        Controls.Add(_txtLog);
    }

    private static Label NovoLabelConfig(string texto, int y) => new()
    {
        Text = texto,
        ForeColor = Color.FromArgb(205, 214, 244),
        Font = new Font("Segoe UI", 8.5F),
        Location = new Point(8, y),
        AutoSize = true
    };

    private static TrackBar NovoTrackBar(int y, int min, int max, int value) => new()
    {
        Location = new Point(5, y),
        Size = new Size(285, 45),
        Minimum = min,
        Maximum = max,
        Value = value,
        TickFrequency = Math.Max(1, (max - min) / 10),
        BackColor = Color.FromArgb(30, 30, 46)
    };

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
            _compartilhamento = new ServicoCompartilhamento(_conexao);

            _conexao.OnLog += Log;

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
                _ = Task.Run(() => _compartilhamento.EnviarFramesAsync(_cts!.Token, _config));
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
        _sessaoAtiva = false;
        _btnGerar.Enabled = true;
        _btnEncerrar.Visible = false;
        _lblCodigo.Text = "------";
        AtualizarStatus("Desconectado", Color.FromArgb(243, 139, 168));
    }

    public void Encerrar()
    {
        try
        {
            _conexao?.EnviarAsync(Mensagem.Simples(TipoMensagem.Desconectar)).Wait();
        }
        catch { }
        _cts?.Cancel();
        _conexao?.Desconectar();
    }
}
