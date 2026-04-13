using AcessoRemoto.App.Services;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.UI;

public class FormFileManager : Form
{
    private readonly ServicoTransferenciaArquivos _servico;
    private readonly CancellationTokenSource _cts = new();

    private TextBox _txtCaminhoLocal = null!;
    private TextBox _txtCaminhoRemoto = null!;
    private ListView _lvLocal = null!;
    private ListView _lvRemoto = null!;
    private ProgressBar _progresso = null!;
    private Label _lblStatus = null!;
    private Button _btnEnviar = null!;
    private Button _btnCancelar = null!;

    private string _caminhoLocalAtual = "";
    private string _caminhoRemotoAtual = "";
    private string? _idTransferenciaAtiva;

    public FormFileManager(ServicoTransferenciaArquivos servico)
    {
        _servico = servico;
        InitUI();
        WireEvents();
    }

    private void InitUI()
    {
        Text = "Gerenciador de Arquivos";
        ClientSize = new Size(920, 600);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(30, 30, 46);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9F);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6
        };

        split.Panel1.Controls.Add(CriarPainel(true, out _txtCaminhoLocal, out _lvLocal, "Local"));
        split.Panel2.Controls.Add(CriarPainel(false, out _txtCaminhoRemoto, out _lvRemoto, "Remoto (Host)"));

        var rodape = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Color.FromArgb(40, 40, 60), Padding = new Padding(8) };
        _btnEnviar = new Button
        {
            Text = "Enviar →",
            Location = new Point(8, 8),
            Size = new Size(100, 30),
            BackColor = Color.FromArgb(137, 180, 250),
            ForeColor = Color.FromArgb(30, 30, 46),
            FlatStyle = FlatStyle.Flat
        };
        _btnEnviar.Click += async (_, _) => await EnviarSelecionadosAsync();

        _btnCancelar = new Button
        {
            Text = "Cancelar",
            Location = new Point(116, 8),
            Size = new Size(90, 30),
            BackColor = Color.FromArgb(243, 139, 168),
            ForeColor = Color.FromArgb(30, 30, 46),
            FlatStyle = FlatStyle.Flat,
            Enabled = false
        };
        _btnCancelar.Click += (_, _) =>
        {
            if (_idTransferenciaAtiva != null)
                _servico.CancelarTransferencia(_idTransferenciaAtiva);
        };

        _progresso = new ProgressBar { Location = new Point(216, 10), Size = new Size(400, 24), Maximum = 1000 };
        _lblStatus = new Label { Location = new Point(624, 14), AutoSize = true, ForeColor = Color.FromArgb(166, 173, 200), Text = "Pronto" };

        rodape.Controls.Add(_btnEnviar);
        rodape.Controls.Add(_btnCancelar);
        rodape.Controls.Add(_progresso);
        rodape.Controls.Add(_lblStatus);

        Controls.Add(split);
        Controls.Add(rodape);
    }

    private Panel CriarPainel(bool local, out TextBox txtCaminho, out ListView lv, string titulo)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(30, 30, 46) };

        var lbl = new Label { Text = titulo, Dock = DockStyle.Top, Height = 22, ForeColor = Color.FromArgb(137, 180, 250), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold), Padding = new Padding(4, 4, 0, 0) };

        var topBar = new Panel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(4) };
        txtCaminho = new TextBox { Dock = DockStyle.Fill, BackColor = Color.FromArgb(40, 40, 60), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        var btnAcima = new Button { Text = "▲", Dock = DockStyle.Right, Width = 34, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(60, 60, 90), ForeColor = Color.White };
        var btnIr = new Button { Text = "Ir", Dock = DockStyle.Right, Width = 40, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(60, 60, 90), ForeColor = Color.White };
        topBar.Controls.Add(txtCaminho);
        topBar.Controls.Add(btnIr);
        topBar.Controls.Add(btnAcima);

        lv = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = true,
            BackColor = Color.FromArgb(24, 24, 37),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.None
        };
        lv.Columns.Add("Nome", 280);
        lv.Columns.Add("Tamanho", 100);
        lv.Columns.Add("Modificado", 140);

        var lvLocalRef = lv;
        var txtRef = txtCaminho;
        btnIr.Click += (_, _) =>
        {
            if (local) NavegarLocal(txtRef.Text);
            else _ = _servico.SolicitarDiretorioAsync(txtRef.Text);
        };
        btnAcima.Click += (_, _) =>
        {
            var alvo = local ? _caminhoLocalAtual : _caminhoRemotoAtual;
            var parent = Path.GetDirectoryName(alvo?.TrimEnd('\\', '/'));
            if (local) NavegarLocal(parent ?? "");
            else _ = _servico.SolicitarDiretorioAsync(parent ?? "");
        };
        lv.DoubleClick += (_, _) =>
        {
            if (lvLocalRef.SelectedItems.Count == 0) return;
            var item = lvLocalRef.SelectedItems[0];
            if (item.Tag is ItemDiretorio di && di.EhPasta)
            {
                var novo = local
                    ? Path.Combine(_caminhoLocalAtual, di.Nome)
                    : (string.IsNullOrEmpty(_caminhoRemotoAtual) ? di.Nome : Path.Combine(_caminhoRemotoAtual, di.Nome));
                if (local) NavegarLocal(novo);
                else _ = _servico.SolicitarDiretorioAsync(novo);
            }
        };

        panel.Controls.Add(lv);
        panel.Controls.Add(topBar);
        panel.Controls.Add(lbl);
        return panel;
    }

    private void WireEvents()
    {
        _servico.OnDiretorioRecebido += resp =>
        {
            if (IsDisposed) return;
            try { BeginInvoke(new Action(() => PopularListaRemota(resp))); }
            catch (ObjectDisposedException) { }
        };
        _servico.OnProgresso += (id, bytes, total, dir) =>
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    _idTransferenciaAtiva = id;
                    _btnCancelar.Enabled = true;
                    _progresso.Value = (int)Math.Min(1000, (bytes * 1000L) / Math.Max(1, total));
                    _lblStatus.Text = $"{dir} {bytes / 1024} / {total / 1024} KB";
                }));
            }
            catch (ObjectDisposedException) { }
        };
        _servico.OnEnvioConcluido += (id, caminho, ok, erro) =>
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    _idTransferenciaAtiva = null;
                    _btnCancelar.Enabled = false;
                    _progresso.Value = 0;
                    _lblStatus.Text = ok ? "Envio concluído" : $"Envio falhou: {erro}";
                }));
            }
            catch (ObjectDisposedException) { }
        };

        Load += async (_, _) =>
        {
            NavegarLocal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            await _servico.SolicitarDiretorioAsync("");
        };
        FormClosed += (_, _) =>
        {
            _cts.Cancel();
        };
    }

    private void NavegarLocal(string caminho)
    {
        try
        {
            if (string.IsNullOrEmpty(caminho) || !Directory.Exists(caminho))
            {
                _caminhoLocalAtual = "";
                _txtCaminhoLocal.Text = "";
                _lvLocal.Items.Clear();
                foreach (var drv in DriveInfo.GetDrives())
                {
                    var item = new ListViewItem(drv.Name) { Tag = new ItemDiretorio { Nome = drv.Name, EhPasta = true } };
                    item.SubItems.Add("");
                    item.SubItems.Add("");
                    _lvLocal.Items.Add(item);
                }
                return;
            }
            _caminhoLocalAtual = caminho;
            _txtCaminhoLocal.Text = caminho;
            _lvLocal.Items.Clear();
            var di = new DirectoryInfo(caminho);
            foreach (var sub in di.EnumerateDirectories())
            {
                var it = new ListViewItem("[" + sub.Name + "]") { Tag = new ItemDiretorio { Nome = sub.Name, EhPasta = true } };
                it.SubItems.Add("");
                it.SubItems.Add(sub.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                _lvLocal.Items.Add(it);
            }
            foreach (var f in di.EnumerateFiles())
            {
                var it = new ListViewItem(f.Name) { Tag = new ItemDiretorio { Nome = f.Name, EhPasta = false, Tamanho = f.Length } };
                it.SubItems.Add((f.Length / 1024) + " KB");
                it.SubItems.Add(f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                _lvLocal.Items.Add(it);
            }
        }
        catch (Exception ex)
        {
            _lblStatus.Text = "Erro: " + ex.Message;
        }
    }

    private void PopularListaRemota(RespostaDiretorio resp)
    {
        _caminhoRemotoAtual = resp.Caminho;
        _txtCaminhoRemoto.Text = resp.Caminho;
        _lvRemoto.Items.Clear();
        if (!string.IsNullOrEmpty(resp.Erro))
        {
            _lblStatus.Text = "Remoto: " + resp.Erro;
            return;
        }
        foreach (var it in resp.Itens.OrderByDescending(x => x.EhPasta).ThenBy(x => x.Nome))
        {
            var lvi = new ListViewItem(it.EhPasta ? "[" + it.Nome + "]" : it.Nome) { Tag = it };
            lvi.SubItems.Add(it.EhPasta ? "" : (it.Tamanho / 1024) + " KB");
            lvi.SubItems.Add(it.DataModificacaoUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            _lvRemoto.Items.Add(lvi);
        }
    }

    private async Task EnviarSelecionadosAsync()
    {
        if (_lvLocal.SelectedItems.Count == 0) return;
        foreach (ListViewItem item in _lvLocal.SelectedItems)
        {
            if (item.Tag is not ItemDiretorio di || di.EhPasta) continue;
            var caminho = Path.Combine(_caminhoLocalAtual, di.Nome);
            _ = Task.Run(() => _servico.EnviarArquivoAsync(caminho, _cts.Token))
                .ContinueWith(t =>
                {
                    if (t.IsFaulted && t.Exception != null)
                        _lblStatus.Text = "Erro: " + t.Exception.GetBaseException().Message;
                }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        await Task.CompletedTask;
    }
}
