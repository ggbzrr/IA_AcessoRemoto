using AcessoRemoto.Comum;
using AcessoRemoto.App.Services;

namespace AcessoRemoto.App.UI;

public class FormTelaRemota : Form
{
    private readonly ServicoConexao _conexao;
    private readonly ServicoVisualizacao _visualizacao;
    private readonly ServicoChat _chat;
    private readonly ServicoTransferenciaArquivos _transferencia;
    private PictureBox _picTela = null!;
    private CheckBox _chkControle = null!;
    private Label _lblFps = null!;
    private Label _lblStatus = null!;
    private SplitContainer _split = null!;
    private PainelChat _painelChat = null!;
    private CheckBox _chkChat = null!;
    private Button _btnArquivos = null!;
    private FlowLayoutPanel _panelMonitores = null!;
    private readonly List<RadioButton> _botoesMonitor = new();

    public FormTelaRemota(ServicoConexao conexao, ServicoVisualizacao visualizacao)
    {
        _conexao = conexao;
        _visualizacao = visualizacao;
        _chat = new ServicoChat(_conexao, "Suporte");
        _transferencia = new ServicoTransferenciaArquivos(_conexao);
        InitUI();
        WireEvents();
        _painelChat.Vincular(_chat);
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

        _chkChat = new CheckBox
        {
            Appearance = Appearance.Button,
            Text = "Chat",
            AutoSize = false,
            Size = new Size(60, 28),
            Location = new Point(310, 6),
            ForeColor = Color.White,
            BackColor = Color.FromArgb(60, 60, 90),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F)
        };
        _chkChat.CheckedChanged += (_, _) =>
        {
            _split.Panel2Collapsed = !_chkChat.Checked;
        };

        _btnArquivos = new Button
        {
            Text = "Arquivos",
            AutoSize = false,
            Size = new Size(80, 28),
            Location = new Point(380, 6),
            ForeColor = Color.White,
            BackColor = Color.FromArgb(60, 60, 90),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F)
        };
        _btnArquivos.Click += (_, _) =>
        {
            var f = new FormFileManager(_transferencia);
            f.Show(this);
        };

        _panelMonitores = new FlowLayoutPanel
        {
            Location = new Point(470, 6),
            Size = new Size(500, 32),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };

        panelToolbar.Controls.Add(lblTitulo);
        panelToolbar.Controls.Add(_chkControle);
        panelToolbar.Controls.Add(_chkChat);
        panelToolbar.Controls.Add(_btnArquivos);
        panelToolbar.Controls.Add(_panelMonitores);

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

        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 4,
            BackColor = Color.FromArgb(40, 40, 60)
        };
        _split.Panel1.Controls.Add(_picTela);

        _painelChat = new PainelChat { Dock = DockStyle.Fill };
        _split.Panel2.Controls.Add(_painelChat);
        _split.Panel2Collapsed = true;
        _split.HandleCreated += (_, _) =>
        {
            try { _split.SplitterDistance = Math.Max(100, _split.Width - 300); } catch { }
        };

        // Order matters for Dock
        Controls.Add(_split);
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
            if (!_chkControle.Checked || _painelChat.EntradaComFoco) return;
            await _visualizacao.EnviarEventoTecladoAsync(
                new DadosTeclado { CodigoTecla = (int)e.KeyCode, Pressionada = true });
            e.Handled = true;
        };
        KeyUp += async (s, e) =>
        {
            if (!_chkControle.Checked || _painelChat.EntradaComFoco) return;
            await _visualizacao.EnviarEventoTecladoAsync(
                new DadosTeclado { CodigoTecla = (int)e.KeyCode, Pressionada = false });
            e.Handled = true;
        };

        _visualizacao.OnMonitoresRecebidos += OnMonitores;
    }

    private void OnMonitores(RespostaMonitores resp)
    {
        if (IsDisposed) return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                _panelMonitores.Controls.Clear();
                _botoesMonitor.Clear();
                if (resp.Monitores.Count <= 1) return;
                foreach (var m in resp.Monitores)
                {
                    var rb = new RadioButton
                    {
                        Appearance = Appearance.Button,
                        Text = $"Mon {m.Indice + 1} ({m.Largura}×{m.Altura}){(m.EPrimario ? " ★" : "")}",
                        AutoSize = false,
                        Size = new Size(140, 28),
                        ForeColor = Color.White,
                        BackColor = Color.FromArgb(60, 60, 90),
                        FlatStyle = FlatStyle.Flat,
                        Font = new Font("Segoe UI", 8.5F),
                        Checked = m.Indice == resp.IndiceAtivo,
                        Tag = m.Indice
                    };
                    rb.Click += async (_, _) =>
                    {
                        if (rb.Tag is int idx)
                            await _visualizacao.SelecionarMonitorAsync(idx);
                    };
                    _panelMonitores.Controls.Add(rb);
                    _botoesMonitor.Add(rb);
                }
            }));
        }
        catch (ObjectDisposedException) { }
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

    private void ExibirFrame(Bitmap novaImagem)
    {
        if (IsDisposed) { novaImagem.Dispose(); return; }
        try
        {
            Invoke(() =>
            {
                var antiga = _picTela.Image;
                _picTela.Image = novaImagem;
                antiga?.Dispose();
            });
        }
        catch (ObjectDisposedException) { novaImagem.Dispose(); }
    }

    private void FormTelaRemota_FormClosing(object? sender, FormClosingEventArgs e)
    {
        try { _painelChat.Desvincular(); } catch { }
        try { _chat.Dispose(); } catch { }
        try { _transferencia.Dispose(); } catch { }
        try
        {
            _conexao.EnviarAsync(Mensagem.Simples(TipoMensagem.Desconectar)).Wait();
        }
        catch { }
        _conexao.Desconectar();
    }
}
