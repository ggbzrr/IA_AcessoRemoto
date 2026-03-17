using System.Net.Sockets;
using AcessoRemoto.Comum;

namespace AcessoRemoto.Suporte;

public partial class FormSuporte : Form
{
    private TcpClient? _tcpClient;
    private ProtocoloStream? _protocolo;
    private CancellationTokenSource? _cts;
    private bool _conectado;
    private int _telaRemotaLargura;
    private int _telaRemotaAltura;
    private int _frameCount;
    private DateTime _ultimoFps = DateTime.UtcNow;

    public FormSuporte()
    {
        InitializeComponent();
        this.FormClosing += FormSuporte_FormClosing;
    }

    private void AtualizarStatus(string texto, Color cor)
    {
        if (InvokeRequired) { Invoke(() => AtualizarStatus(texto, cor)); return; }
        lblStatus.Text = texto;
        lblStatus.ForeColor = cor;
    }

    private async void BtnConectar_Click(object? sender, EventArgs e)
    {
        if (_conectado) return;

        var servidor = txtServidor.Text.Trim();
        var codigo = txtCodigo.Text.Trim();

        if (string.IsNullOrEmpty(codigo) || codigo.Length != 6)
        {
            MessageBox.Show("Digite o código de 6 dígitos fornecido pelo cliente.",
                "Código Inválido", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!int.TryParse(txtPorta.Text.Trim(), out var porta))
        {
            MessageBox.Show("Porta inválida.", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        btnConectar.Enabled = false;
        _cts = new CancellationTokenSource();

        try
        {
            AtualizarStatus("Conectando...", Color.FromArgb(249, 226, 175));

            _tcpClient = new TcpClient();
            await _tcpClient.ConnectAsync(servidor, porta, _cts.Token);
            _protocolo = new ProtocoloStream(_tcpClient.GetStream());

            // Enviar código para conectar como suporte
            await _protocolo.EnviarAsync(
                Mensagem.DeTexto(TipoMensagem.ConectarSuporte, codigo), _cts.Token);

            AtualizarStatus("Aguardando aprovação do cliente...", Color.FromArgb(249, 226, 175));

            // Aguardar resposta
            var resposta = await _protocolo.ReceberAsync(_cts.Token);
            if (resposta == null)
                throw new Exception("Sem resposta do servidor");

            if (resposta.Tipo == TipoMensagem.SessaoRecusada)
                throw new Exception(resposta.PayloadTexto);

            if (resposta.Tipo != TipoMensagem.SessaoAceita)
                throw new Exception("Resposta inesperada do servidor");

            _conectado = true;
            AtualizarStatus("Conectado - Recebendo tela...", Color.FromArgb(166, 227, 161));

            Invoke(() =>
            {
                btnConectar.Visible = false;
                btnDesconectar.Visible = true;
                chkControle.Visible = true;
                txtCodigo.Enabled = false;
                txtServidor.Enabled = false;
                txtPorta.Enabled = false;
            });

            _ = Task.Run(() => ReceberFramesAsync(_cts.Token), _cts.Token);
        }
        catch (Exception ex)
        {
            AtualizarStatus($"Erro: {ex.Message}", Color.FromArgb(243, 139, 168));
            Desconectar();
        }
    }

    private async Task ReceberFramesAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _protocolo != null)
            {
                var mensagem = await _protocolo.ReceberAsync(ct);
                if (mensagem == null)
                {
                    AtualizarStatus("Conexão perdida", Color.FromArgb(243, 139, 168));
                    break;
                }

                switch (mensagem.Tipo)
                {
                    case TipoMensagem.SolicitarFrame:
                        var info = mensagem.PayloadJson<InfoFrame>();
                        if (info != null)
                        {
                            _telaRemotaLargura = info.LarguraOriginal;
                            _telaRemotaAltura = info.AlturaOriginal;
                        }
                        break;

                    case TipoMensagem.FrameTela:
                        ExibirFrame(mensagem.Payload);
                        break;

                    case TipoMensagem.MensagemChat:
                        // Pode adicionar chat no futuro
                        break;

                    case TipoMensagem.Desconectar:
                        AtualizarStatus("Cliente desconectou", Color.FromArgb(243, 139, 168));
                        Invoke(Desconectar);
                        return;

                    case TipoMensagem.Heartbeat:
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AtualizarStatus($"Erro: {ex.Message}", Color.FromArgb(243, 139, 168));
        }
        finally
        {
            Invoke(Desconectar);
        }
    }

    private void ExibirFrame(byte[] dadosJpeg)
    {
        try
        {
            using var ms = new MemoryStream(dadosJpeg);
            var novaImagem = Image.FromStream(ms);

            if (InvokeRequired)
            {
                Invoke(() =>
                {
                    var antiga = picTela.Image;
                    picTela.Image = novaImagem;
                    antiga?.Dispose();
                });
            }
            else
            {
                var antiga = picTela.Image;
                picTela.Image = novaImagem;
                antiga?.Dispose();
            }

            // Contar FPS
            _frameCount++;
            var agora = DateTime.UtcNow;
            if ((agora - _ultimoFps).TotalSeconds >= 1)
            {
                var fps = _frameCount;
                _frameCount = 0;
                _ultimoFps = agora;
                Invoke(() => lblFps.Text = $"FPS: {fps} | Resolução remota: {_telaRemotaLargura}x{_telaRemotaAltura}");
            }
        }
        catch { /* Frame corrompido, ignora */ }
    }

    /// <summary>
    /// Calcula a posição relativa do mouse sobre a imagem dentro do PictureBox (modo Zoom).
    /// </summary>
    private (double x, double y)? CalcularPosicaoRelativa(int mouseX, int mouseY)
    {
        if (picTela.Image == null) return null;

        var imgW = picTela.Image.Width;
        var imgH = picTela.Image.Height;
        var boxW = picTela.ClientSize.Width;
        var boxH = picTela.ClientSize.Height;

        // Calcular área real da imagem dentro do PictureBox (modo Zoom)
        double ratioX = (double)boxW / imgW;
        double ratioY = (double)boxH / imgH;
        double ratio = Math.Min(ratioX, ratioY);

        int realW = (int)(imgW * ratio);
        int realH = (int)(imgH * ratio);
        int offsetX = (boxW - realW) / 2;
        int offsetY = (boxH - realH) / 2;

        // Verificar se o mouse está dentro da área da imagem
        if (mouseX < offsetX || mouseX >= offsetX + realW ||
            mouseY < offsetY || mouseY >= offsetY + realH)
            return null;

        double relX = (double)(mouseX - offsetX) / realW;
        double relY = (double)(mouseY - offsetY) / realH;

        return (Math.Clamp(relX, 0, 1), Math.Clamp(relY, 0, 1));
    }

    private async void PicTela_MouseMove(object? sender, MouseEventArgs e)
    {
        if (!_conectado || !chkControle.Checked || _protocolo == null) return;

        var pos = CalcularPosicaoRelativa(e.X, e.Y);
        if (pos == null) return;

        try
        {
            var dados = new DadosMouse { X = pos.Value.x, Y = pos.Value.y, Evento = "Move" };
            await _protocolo.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoMouse, dados));
        }
        catch { }
    }

    private async void PicTela_MouseDown(object? sender, MouseEventArgs e)
    {
        if (!_conectado || !chkControle.Checked || _protocolo == null) return;

        // Capturar foco para eventos de teclado
        picTela.Focus();

        var pos = CalcularPosicaoRelativa(e.X, e.Y);
        if (pos == null) return;

        string evento = e.Button switch
        {
            MouseButtons.Left => "LeftDown",
            MouseButtons.Right => "RightDown",
            MouseButtons.Middle => "MiddleDown",
            _ => "LeftDown"
        };

        try
        {
            var dados = new DadosMouse { X = pos.Value.x, Y = pos.Value.y, Evento = evento };
            await _protocolo.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoMouse, dados));
        }
        catch { }
    }

    private async void PicTela_MouseUp(object? sender, MouseEventArgs e)
    {
        if (!_conectado || !chkControle.Checked || _protocolo == null) return;

        var pos = CalcularPosicaoRelativa(e.X, e.Y);
        if (pos == null) return;

        string evento = e.Button switch
        {
            MouseButtons.Left => "LeftUp",
            MouseButtons.Right => "RightUp",
            MouseButtons.Middle => "MiddleUp",
            _ => "LeftUp"
        };

        try
        {
            var dados = new DadosMouse { X = pos.Value.x, Y = pos.Value.y, Evento = evento };
            await _protocolo.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoMouse, dados));
        }
        catch { }
    }

    private async void PicTela_MouseWheel(object? sender, MouseEventArgs e)
    {
        if (!_conectado || !chkControle.Checked || _protocolo == null) return;

        var pos = CalcularPosicaoRelativa(e.X, e.Y);
        if (pos == null) return;

        try
        {
            var dados = new DadosMouse
            {
                X = pos.Value.x,
                Y = pos.Value.y,
                Evento = "Scroll",
                ScrollDelta = e.Delta
            };
            await _protocolo.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoMouse, dados));
        }
        catch { }
    }

    private async void FormSuporte_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!_conectado || !chkControle.Checked || _protocolo == null) return;

        try
        {
            var dados = new DadosTeclado { CodigoTecla = (int)e.KeyCode, Pressionada = true };
            await _protocolo.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoTeclado, dados));
            e.Handled = true;
        }
        catch { }
    }

    private async void FormSuporte_KeyUp(object? sender, KeyEventArgs e)
    {
        if (!_conectado || !chkControle.Checked || _protocolo == null) return;

        try
        {
            var dados = new DadosTeclado { CodigoTecla = (int)e.KeyCode, Pressionada = false };
            await _protocolo.EnviarAsync(Mensagem.DeJson(TipoMensagem.EventoTeclado, dados));
            e.Handled = true;
        }
        catch { }
    }

    private void Desconectar()
    {
        if (InvokeRequired) { Invoke(Desconectar); return; }

        _conectado = false;
        _cts?.Cancel();

        try { _protocolo?.Dispose(); } catch { }
        try { _tcpClient?.Dispose(); } catch { }
        _protocolo = null;
        _tcpClient = null;

        btnConectar.Visible = true;
        btnConectar.Enabled = true;
        btnDesconectar.Visible = false;
        chkControle.Visible = false;
        txtCodigo.Enabled = true;
        txtServidor.Enabled = true;
        txtPorta.Enabled = true;
        lblFps.Text = "";

        AtualizarStatus("Desconectado", Color.FromArgb(243, 139, 168));
    }

    private void BtnDesconectar_Click(object? sender, EventArgs e)
    {
        try
        {
            _protocolo?.EnviarAsync(Mensagem.Simples(TipoMensagem.Desconectar)).Wait();
        }
        catch { }
        Desconectar();
    }

    private void FormSuporte_FormClosing(object? sender, FormClosingEventArgs e)
    {
        try
        {
            _protocolo?.EnviarAsync(Mensagem.Simples(TipoMensagem.Desconectar)).Wait();
        }
        catch { }
        _cts?.Cancel();
    }
}
