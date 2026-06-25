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
    private Panel _containerTela = null!;
    private Panel _panelToolbar = null!;
    private Panel _panelStatus = null!;
    private CheckBox _chkControle = null!;
    private Label _lblFps = null!;
    private Label _lblStatus = null!;
    private SplitContainer _split = null!;
    private PainelChat _painelChat = null!;
    private CheckBox _chkChat = null!;
    private Button _btnArquivos = null!;
    private Button _btnTelaCheia = null!;
    private FlowLayoutPanel _panelMonitores = null!;
    private readonly List<RadioButton> _botoesMonitor = new();

    private double _fatorZoom = 1.0;
    private bool _zoomManual;
    private bool _emTelaCheia;
    private FormBorderStyle _bordaAnterior;
    private FormWindowState _estadoAnterior;
    private Rectangle _boundsAnterior;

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
        _panelToolbar = new Panel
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
            if (_chkChat.Checked && _split.Width > 0)
                try { _split.SplitterDistance = Math.Max(100, _split.Width - 300); } catch { }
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

        _btnTelaCheia = new Button
        {
            Text = "Tela Cheia",
            AutoSize = false,
            Size = new Size(90, 28),
            Location = new Point(470, 6),
            ForeColor = Color.White,
            BackColor = Color.FromArgb(60, 60, 90),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F)
        };
        _btnTelaCheia.Click += (_, _) => AlternarTelaCheia();

        _panelMonitores = new FlowLayoutPanel
        {
            Location = new Point(570, 6),
            Size = new Size(500, 32),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };

        _panelToolbar.Controls.Add(lblTitulo);
        _panelToolbar.Controls.Add(_chkControle);
        _panelToolbar.Controls.Add(_chkChat);
        _panelToolbar.Controls.Add(_btnArquivos);
        _panelToolbar.Controls.Add(_btnTelaCheia);
        _panelToolbar.Controls.Add(_panelMonitores);

        // Status bar
        _panelStatus = new Panel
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

        _panelStatus.Controls.Add(_lblStatus);
        _panelStatus.Controls.Add(_lblFps);

        // Container com scroll para permitir zoom
        _containerTela = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(24, 24, 37),
            AutoScroll = true
        };

        // PictureBox
        _picTela = new PictureBox
        {
            BackColor = Color.FromArgb(24, 24, 37),
            SizeMode = PictureBoxSizeMode.Zoom,
            Cursor = Cursors.Cross,
            Location = new Point(0, 0)
        };
        _picTela.MouseEnter += (_, _) => _picTela.Focus();
        _containerTela.Controls.Add(_picTela);
        _containerTela.Resize += (_, _) => { if (!_zoomManual) AjustarFit(); };

        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 4,
            BackColor = Color.FromArgb(40, 40, 60)
        };
        _split.Panel1.Controls.Add(_containerTela);

        _painelChat = new PainelChat { Dock = DockStyle.Fill };
        _split.Panel2.Controls.Add(_painelChat);
        _split.Panel2Collapsed = true;
        _split.HandleCreated += (_, _) =>
        {
            try { _split.SplitterDistance = Math.Max(100, _split.Width - 300); } catch { }
        };

        // Order matters for Dock
        Controls.Add(_split);
        Controls.Add(_panelStatus);
        Controls.Add(_panelToolbar);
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
            if (ModifierKeys == Keys.Control)
            {
                AplicarZoom(e.Delta, e.Location);
                return;
            }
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
            if (e.KeyCode == Keys.F11)
            {
                AlternarTelaCheia();
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Escape && _emTelaCheia)
            {
                AlternarTelaCheia();
                e.Handled = true;
                return;
            }
            if (e.Control && e.KeyCode == Keys.D0)
            {
                ResetarZoom();
                e.Handled = true;
                return;
            }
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

        // Quando o form perde foco, libera teclas modificadoras presas no cliente
        Deactivate += async (s, e) => await LiberarTeclasModificadorasAsync();

        _visualizacao.OnMonitoresRecebidos += OnMonitores;
    }

    private static readonly Keys[] _teclasModificadoras =
    [
        Keys.LMenu, Keys.RMenu,       // Alt esquerdo / direito
        Keys.LControlKey, Keys.RControlKey,
        Keys.LShiftKey, Keys.RShiftKey,
        Keys.LWin, Keys.RWin,
    ];

    private async Task LiberarTeclasModificadorasAsync()
    {
        if (!_chkControle.Checked) return;
        foreach (var k in _teclasModificadoras)
            await _visualizacao.EnviarEventoTecladoAsync(
                new DadosTeclado { CodigoTecla = (int)k, Pressionada = false });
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

        (double x, double y)? pos;
        if (_zoomManual)
        {
            // SizeMode.StretchImage: imagem ocupa 100% do PictureBox, sem letterbox
            double rx = (double)e.X / _picTela.Width;
            double ry = (double)e.Y / _picTela.Height;
            if (rx < 0 || rx > 1 || ry < 0 || ry > 1) return;
            pos = (Math.Clamp(rx, 0, 1), Math.Clamp(ry, 0, 1));
        }
        else
        {
            pos = ServicoVisualizacao.CalcularPosicaoRelativa(
                e.X, e.Y, _picTela.Image.Width, _picTela.Image.Height,
                _picTela.ClientSize.Width, _picTela.ClientSize.Height);
            if (pos == null) return;
        }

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
                if (_zoomManual) AplicarTamanhoZoom();
                else AjustarFit();
            });
        }
        catch (ObjectDisposedException) { novaImagem.Dispose(); }
    }

    private void AjustarFit()
    {
        _picTela.SizeMode = PictureBoxSizeMode.Zoom;
        _picTela.Size = _containerTela.ClientSize;
        _picTela.Location = new Point(0, 0);
    }

    private void AplicarTamanhoZoom()
    {
        if (_picTela.Image == null) return;
        _picTela.SizeMode = PictureBoxSizeMode.StretchImage;
        int w = Math.Max(1, (int)(_picTela.Image.Width * _fatorZoom));
        int h = Math.Max(1, (int)(_picTela.Image.Height * _fatorZoom));
        _picTela.Size = new Size(w, h);
    }

    private void AplicarZoom(int delta, Point ancora)
    {
        if (_picTela.Image == null) return;
        double passo = delta > 0 ? 1.1 : 1 / 1.1;
        double novo = Math.Max(0.25, Math.Min(4.0, _fatorZoom * passo));
        if (Math.Abs(novo - _fatorZoom) < 0.001) return;

        // Ponto na imagem sob o cursor antes do zoom
        double relX = (ancora.X) / (double)_picTela.Width;
        double relY = (ancora.Y) / (double)_picTela.Height;

        _fatorZoom = novo;
        _zoomManual = Math.Abs(_fatorZoom - 1.0) > 0.001 || _zoomManual;
        AplicarTamanhoZoom();

        // Ajustar scroll para manter o ponto sob o cursor
        int novoX = (int)(relX * _picTela.Width) - (ancora.X - _containerTela.AutoScrollPosition.X);
        int novoY = (int)(relY * _picTela.Height) - (ancora.Y - _containerTela.AutoScrollPosition.Y);
        _containerTela.AutoScrollPosition = new Point(Math.Max(0, novoX), Math.Max(0, novoY));
    }

    private void ResetarZoom()
    {
        _fatorZoom = 1.0;
        _zoomManual = false;
        _picTela.SizeMode = PictureBoxSizeMode.Zoom;
        AjustarFit();
    }

    private void AlternarTelaCheia()
    {
        if (!_emTelaCheia)
        {
            _bordaAnterior = FormBorderStyle;
            _estadoAnterior = WindowState;
            _boundsAnterior = Bounds;
            _panelToolbar.Visible = false;
            _panelStatus.Visible = false;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = Screen.FromControl(this).Bounds;
            _emTelaCheia = true;
            _btnTelaCheia.Text = "Sair Tela Cheia";
        }
        else
        {
            FormBorderStyle = _bordaAnterior;
            WindowState = _estadoAnterior;
            if (_estadoAnterior == FormWindowState.Normal) Bounds = _boundsAnterior;
            _panelToolbar.Visible = true;
            _panelStatus.Visible = true;
            _emTelaCheia = false;
            _btnTelaCheia.Text = "Tela Cheia";
        }
        _picTela.Focus();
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
