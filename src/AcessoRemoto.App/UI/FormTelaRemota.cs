using AcessoRemoto.Comum;
using AcessoRemoto.App.Services;

namespace AcessoRemoto.App.UI;

public class FormTelaRemota : Form
{
    private readonly ServicoConexao _conexao;
    private readonly ServicoVisualizacao _visualizacao;
    private PictureBox _picTela = null!;
    private CheckBox _chkControle = null!;
    private Label _lblFps = null!;
    private Label _lblStatus = null!;

    public FormTelaRemota(ServicoConexao conexao, ServicoVisualizacao visualizacao)
    {
        _conexao = conexao;
        _visualizacao = visualizacao;
        InitUI();
        WireEvents();
        this.FormClosing += FormTelaRemota_FormClosing;
    }

    private void InitUI()
    {
        Text = "Acesso Remoto - Tela Remota";
        ClientSize = new Size(1100, 700);
        BackColor = Color.FromArgb(30, 30, 46);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10F);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        // Toolbar
        var panelToolbar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 45,
            BackColor = Color.FromArgb(40, 40, 60),
            Padding = new Padding(10, 5, 10, 5)
        };

        var lblTitulo = new Label
        {
            Text = "Tela Remota",
            Font = new Font("Segoe UI", 12F, FontStyle.Bold),
            ForeColor = Color.FromArgb(137, 180, 250),
            AutoSize = true,
            Location = new Point(10, 10)
        };

        _chkControle = new CheckBox
        {
            Text = "Controle Remoto",
            AutoSize = true,
            Location = new Point(180, 12),
            ForeColor = Color.FromArgb(166, 173, 200),
            Font = new Font("Segoe UI", 9F),
            Checked = true
        };

        panelToolbar.Controls.Add(lblTitulo);
        panelToolbar.Controls.Add(_chkControle);

        // Status bar
        var panelStatus = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 28,
            BackColor = Color.FromArgb(40, 40, 60),
            Padding = new Padding(10, 4, 10, 4)
        };

        _lblStatus = new Label
        {
            Text = "Conectado",
            AutoSize = true,
            Location = new Point(10, 5),
            ForeColor = Color.FromArgb(166, 227, 161),
            Font = new Font("Segoe UI", 9F)
        };

        _lblFps = new Label
        {
            Text = "",
            AutoSize = true,
            Location = new Point(300, 5),
            ForeColor = Color.FromArgb(166, 173, 200),
            Font = new Font("Segoe UI", 9F)
        };

        panelStatus.Controls.Add(_lblStatus);
        panelStatus.Controls.Add(_lblFps);

        // PictureBox
        _picTela = new PictureBox
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(24, 24, 37),
            SizeMode = PictureBoxSizeMode.Zoom,
            Cursor = Cursors.Cross
        };

        // Order matters for Dock
        Controls.Add(_picTela);
        Controls.Add(panelStatus);
        Controls.Add(panelToolbar);
    }

    private void WireEvents()
    {
        _visualizacao.OnFrameRecebido += ExibirFrame;
        _visualizacao.OnFpsAtualizado += fps =>
        {
            if (IsDisposed) return;
            try { Invoke(() => _lblFps.Text = $"FPS: {fps} | Resolução: {_visualizacao.TelaRemotaLargura}x{_visualizacao.TelaRemotaAltura}"); }
            catch (ObjectDisposedException) { }
        };
        _visualizacao.OnClienteDesconectou += () =>
        {
            if (IsDisposed) return;
            try
            {
                Invoke(() =>
                {
                    _lblStatus.Text = "Cliente desconectou";
                    _lblStatus.ForeColor = Color.FromArgb(243, 139, 168);
                    MessageBox.Show(this, "O cliente encerrou a sessão.", "Desconectado",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Close();
                });
            }
            catch (ObjectDisposedException) { }
        };

        // Mouse events
        _picTela.MouseMove += async (s, e) => await EnviarMouse(e, "Move");
        _picTela.MouseDown += async (s, e) =>
        {
            _picTela.Focus();
            string evento = e.Button switch
            {
                MouseButtons.Left => "LeftDown",
                MouseButtons.Right => "RightDown",
                MouseButtons.Middle => "MiddleDown",
                _ => "LeftDown"
            };
            await EnviarMouse(e, evento);
        };
        _picTela.MouseUp += async (s, e) =>
        {
            string evento = e.Button switch
            {
                MouseButtons.Left => "LeftUp",
                MouseButtons.Right => "RightUp",
                MouseButtons.Middle => "MiddleUp",
                _ => "LeftUp"
            };
            await EnviarMouse(e, evento);
        };
        _picTela.MouseWheel += async (s, e) =>
        {
            if (!_chkControle.Checked || _picTela.Image == null) return;
            var pos = ServicoVisualizacao.CalcularPosicaoRelativa(
                e.X, e.Y, _picTela.Image.Width, _picTela.Image.Height,
                _picTela.ClientSize.Width, _picTela.ClientSize.Height);
            if (pos == null) return;
            await _visualizacao.EnviarEventoMouseAsync(new DadosMouse
            {
                X = pos.Value.x, Y = pos.Value.y,
                Evento = "Scroll", ScrollDelta = e.Delta
            });
        };

        // Keyboard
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

    private void ExibirFrame(byte[] dadosJpeg)
    {
        try
        {
            var ms = new MemoryStream(dadosJpeg);
            var novaImagem = Image.FromStream(ms);

            if (IsDisposed) return;
            try
            {
                Invoke(() =>
                {
                    var antiga = _picTela.Image;
                    _picTela.Image = novaImagem;
                    antiga?.Dispose();
                });
            }
            catch (ObjectDisposedException) { }
        }
        catch { }
    }

    private void FormTelaRemota_FormClosing(object? sender, FormClosingEventArgs e)
    {
        try
        {
            _conexao.EnviarAsync(Mensagem.Simples(TipoMensagem.Desconectar)).Wait();
        }
        catch { }
        _conexao.Desconectar();
    }
}
