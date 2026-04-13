using AcessoRemoto.App.Services;

namespace AcessoRemoto.App.UI;

public class PainelConectar : UserControl
{
    private ServicoConexao? _conexao;
    private ServicoVisualizacao? _visualizacao;
    private CancellationTokenSource? _cts;

    private TextBox _txtCodigo = null!;
    private TextBox _txtSenhaAutonoma = null!;
    private Button _btnConectar = null!;
    private Label _lblStatus = null!;
    private Panel _panelIndicador = null!;

    public Func<(string servidor, int porta)>? ObterConfigServidor;

    public PainelConectar()
    {
        InitUI();
    }

    private void InitUI()
    {
        Size = new Size(320, 380);
        BackColor = Color.FromArgb(30, 30, 46);

        var lblTitulo = new Label
        {
            Text = "Conectar a PC Remoto",
            Font = new Font("Segoe UI", 13F, FontStyle.Bold),
            ForeColor = Color.FromArgb(137, 180, 250),
            AutoSize = true,
            Location = new Point(10, 8)
        };

        var lblSubtitulo = new Label
        {
            Text = "Insira o codigo para dar suporte",
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.FromArgb(166, 173, 200),
            AutoSize = true,
            Location = new Point(12, 32)
        };

        var lblCodigoLabel = new Label
        {
            Text = "Codigo de 6 digitos:",
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(166, 173, 200),
            AutoSize = true,
            Location = new Point(10, 68)
        };

        _txtCodigo = new TextBox
        {
            Location = new Point(10, 90),
            Size = new Size(200, 35),
            BackColor = Color.FromArgb(49, 50, 68),
            ForeColor = Color.FromArgb(166, 227, 161),
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 16F, FontStyle.Bold),
            MaxLength = 6,
            TextAlign = HorizontalAlignment.Center
        };

        _btnConectar = new Button
        {
            Text = "Conectar",
            Location = new Point(220, 90),
            Size = new Size(90, 35),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(137, 180, 250),
            ForeColor = Color.FromArgb(30, 30, 46),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnConectar.FlatAppearance.BorderSize = 0;
        _btnConectar.Click += BtnConectar_Click;

        _lblStatus = new Label
        {
            Text = "",
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(166, 173, 200),
            Location = new Point(10, 140),
            AutoSize = true
        };

        _panelIndicador = new Panel
        {
            Size = new Size(10, 10),
            Location = new Point(300, 143),
            BackColor = Color.FromArgb(30, 30, 46)
        };

        var lblSenha = new Label
        {
            Text = "Senha autônoma (opcional):",
            Font = new Font("Segoe UI", 8.5F),
            ForeColor = Color.FromArgb(166, 173, 200),
            AutoSize = true,
            Location = new Point(10, 170)
        };
        _txtSenhaAutonoma = new TextBox
        {
            Location = new Point(10, 190),
            Size = new Size(300, 26),
            BackColor = Color.FromArgb(49, 50, 68),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            UseSystemPasswordChar = true
        };
        Controls.Add(lblSenha);
        Controls.Add(_txtSenhaAutonoma);

        Controls.Add(lblTitulo);
        Controls.Add(lblSubtitulo);
        Controls.Add(lblCodigoLabel);
        Controls.Add(_txtCodigo);
        Controls.Add(_btnConectar);
        Controls.Add(_lblStatus);
        Controls.Add(_panelIndicador);
    }

    private void AtualizarStatus(string texto, Color cor)
    {
        if (InvokeRequired) { Invoke(() => AtualizarStatus(texto, cor)); return; }
        _lblStatus.Text = texto;
        _lblStatus.ForeColor = cor;
        _panelIndicador.BackColor = cor;
    }

    private async void BtnConectar_Click(object? sender, EventArgs e)
    {
        var codigo = _txtCodigo.Text.Trim();
        if (string.IsNullOrEmpty(codigo) || codigo.Length != 6)
        {
            MessageBox.Show("Digite o código de 6 dígitos fornecido pelo cliente.",
                "Código Inválido", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!int.TryParse(ObterConfigServidor!().porta.ToString(), out _))
        {
            MessageBox.Show("Porta inválida.", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _btnConectar.Enabled = false;
        _txtCodigo.Enabled = false;
        _cts = new CancellationTokenSource();

        try
        {
            var (servidor, porta) = ObterConfigServidor!();
            AtualizarStatus("Conectando...", Color.FromArgb(249, 226, 175));

            _conexao = new ServicoConexao();
            _visualizacao = new ServicoVisualizacao(_conexao);
            _visualizacao.OnLog += msg => Console.WriteLine($"[Visualizacao {DateTime.Now:HH:mm:ss}] {msg}");
            _conexao.OnLog += msg => Console.WriteLine($"[Conexao {DateTime.Now:HH:mm:ss}] {msg}");

            // Bug #1: open form via event, not inline
            _visualizacao.OnSessaoAceita += () =>
            {
                if (IsDisposed) return;
                try
                {
                    Invoke(() =>
                    {
                        AtualizarStatus("Conectado!", Color.FromArgb(166, 227, 161));
                        var formRemota = new FormTelaRemota(_conexao!, _visualizacao!);
                        formRemota.FormClosed += (_, _) => ResetarUI();
                        formRemota.Show();
                    });
                }
                catch (ObjectDisposedException) { }
            };

            // Bug #3: handle refusal via event
            _visualizacao.OnSessaoRecusada += msg =>
            {
                if (IsDisposed) return;
                try
                {
                    Invoke(() =>
                    {
                        AtualizarStatus("Recusado", Color.FromArgb(243, 139, 168));
                        MessageBox.Show(FindForm(), msg, "Sessão Recusada",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        _conexao?.Desconectar();
                        ResetarUI();
                    });
                }
                catch (ObjectDisposedException) { }
            };

            _visualizacao.OnClienteDesconectou += () =>
            {
                // FormTelaRemota handles its own close; just reset this panel
                if (IsDisposed) return;
                try { Invoke(ResetarUI); }
                catch (ObjectDisposedException) { }
            };

            await _conexao.ConectarAsync(servidor, porta, _cts.Token);
            _ = Task.Run(() => _conexao.IniciarRecebimentoAsync(_cts.Token));
            await _visualizacao.ConectarComoSuporteAsync(codigo, _cts.Token,
                string.IsNullOrEmpty(_txtSenhaAutonoma.Text) ? null : _txtSenhaAutonoma.Text);

            AtualizarStatus("Aguardando aprovação...", Color.FromArgb(249, 226, 175));
        }
        catch (Exception ex)
        {
            AtualizarStatus($"Erro: {ex.Message}", Color.FromArgb(243, 139, 168));
            _conexao?.Desconectar();
            ResetarUI();
        }
    }

    private void ResetarUI()
    {
        if (InvokeRequired) { Invoke(ResetarUI); return; }
        _btnConectar.Enabled = true;
        _txtCodigo.Enabled = true;
        _lblStatus.Text = "";
        _panelIndicador.BackColor = Color.FromArgb(30, 30, 46);
    }

    public void Encerrar()
    {
        _cts?.Cancel();
        _conexao?.Desconectar();
    }
}
