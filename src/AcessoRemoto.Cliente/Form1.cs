using System.Net.Sockets;
using AcessoRemoto.Comum;

namespace AcessoRemoto.Cliente;

public partial class FormCliente : Form
{
    private TcpClient? _tcpClient;
    private ProtocoloStream? _protocolo;
    private CancellationTokenSource? _cts;
    private bool _sessaoAtiva;
    private bool _suporteConectado;

    public FormCliente()
    {
        InitializeComponent();
        this.FormClosing += FormCliente_FormClosing;
    }

    private void Log(string texto)
    {
        if (InvokeRequired)
        {
            Invoke(() => Log(texto));
            return;
        }
        txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {texto}\r\n");
    }

    private void AtualizarStatus(string texto, Color cor)
    {
        if (InvokeRequired)
        {
            Invoke(() => AtualizarStatus(texto, cor));
            return;
        }
        lblStatus.Text = texto;
        lblStatus.ForeColor = cor;
        panelIndicador.BackColor = cor;
    }

    private async void BtnConectar_Click(object? sender, EventArgs e)
    {
        if (_sessaoAtiva)
            return;

        var servidor = txtServidor.Text.Trim();
        if (!int.TryParse(txtPorta.Text.Trim(), out var porta))
        {
            MessageBox.Show("Porta inválida.", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        btnConectar.Enabled = false;
        grpServidor.Enabled = false;
        _cts = new CancellationTokenSource();

        try
        {
            AtualizarStatus("Conectando ao servidor...", Color.FromArgb(249, 226, 175));
            Log($"Conectando a {servidor}:{porta}...");

            _tcpClient = new TcpClient();
            await _tcpClient.ConnectAsync(servidor, porta, _cts.Token);
            _protocolo = new ProtocoloStream(_tcpClient.GetStream());

            // Registrar como cliente
            await _protocolo.EnviarAsync(Mensagem.Simples(TipoMensagem.RegistrarCliente), _cts.Token);

            // Aguardar código da sessão
            var resposta = await _protocolo.ReceberAsync(_cts.Token);
            if (resposta == null || resposta.Tipo != TipoMensagem.CodigoSessao)
            {
                throw new Exception("Não foi possível obter código da sessão");
            }

            var codigo = resposta.PayloadTexto;
            _sessaoAtiva = true;

            Invoke(() =>
            {
                panelCodigo.Visible = true;
                lblCodigo.Text = codigo;
                btnDesconectar.Visible = true;
            });

            AtualizarStatus("Aguardando suporte...", Color.FromArgb(249, 226, 175));
            Log($"Código de sessão: {codigo}");
            Log("Informe este código ao suporte técnico.");

            // Loop para aguardar conexão do suporte
            _ = Task.Run(() => ProcessarMensagensAsync(_cts.Token), _cts.Token);
        }
        catch (Exception ex)
        {
            Log($"Erro: {ex.Message}");
            AtualizarStatus("Erro na conexão", Color.FromArgb(243, 139, 168));
            Desconectar();
        }
    }

    private async Task ProcessarMensagensAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _protocolo != null)
            {
                var mensagem = await _protocolo.ReceberAsync(ct);
                if (mensagem == null)
                {
                    Log("Conexão com servidor perdida.");
                    break;
                }

                switch (mensagem.Tipo)
                {
                    case TipoMensagem.Heartbeat:
                        break;

                    case TipoMensagem.SolicitacaoConexao:
                        await TratarSolicitacaoConexao(ct);
                        break;

                    case TipoMensagem.SessaoAceita:
                        _suporteConectado = true;
                        AtualizarStatus("Suporte conectado!", Color.FromArgb(166, 227, 161));
                        Log("Suporte conectado! Compartilhando tela...");
                        _ = Task.Run(() => EnviarFramesAsync(ct), ct);
                        break;

                    case TipoMensagem.EventoMouse:
                        TratarEventoMouse(mensagem);
                        break;

                    case TipoMensagem.EventoTeclado:
                        TratarEventoTeclado(mensagem);
                        break;

                    case TipoMensagem.MensagemChat:
                        Log($"[Suporte]: {mensagem.PayloadTexto}");
                        break;

                    case TipoMensagem.Desconectar:
                        Log("Suporte desconectou.");
                        _suporteConectado = false;
                        AtualizarStatus("Suporte desconectado", Color.FromArgb(249, 226, 175));
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log($"Erro: {ex.Message}");
        }
        finally
        {
            Invoke(Desconectar);
        }
    }

    private async Task TratarSolicitacaoConexao(CancellationToken ct)
    {
        var resultado = DialogResult.None;
        Invoke(() =>
        {
            resultado = MessageBox.Show(
                this,
                "O suporte técnico deseja se conectar ao seu computador.\n\n" +
                "Ele poderá ver sua tela e controlar mouse e teclado.\n\n" +
                "Deseja permitir?",
                "Solicitação de Acesso Remoto",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
        });

        if (resultado == DialogResult.Yes)
        {
            Log("Conexão aceita pelo usuário.");
            await _protocolo!.EnviarAsync(
                Mensagem.DeTexto(TipoMensagem.RespostaConexao, "aceitar"), ct);
        }
        else
        {
            Log("Conexão recusada pelo usuário.");
            await _protocolo!.EnviarAsync(
                Mensagem.DeTexto(TipoMensagem.RespostaConexao, "recusar"), ct);
        }
    }

    private async Task EnviarFramesAsync(CancellationToken ct)
    {
        Log("Iniciando compartilhamento de tela...");

        while (!ct.IsCancellationRequested && _suporteConectado)
        {
            try
            {
                var (dados, largura, altura) = CapturaTela.CapturarTelaJpeg(Configuracao.QualidadeJpegPadrao);

                // Enviar info do frame primeiro
                var info = new InfoFrame
                {
                    LarguraOriginal = largura,
                    AlturaOriginal = altura,
                    Qualidade = Configuracao.QualidadeJpegPadrao
                };
                await _protocolo!.EnviarAsync(Mensagem.DeJson(TipoMensagem.SolicitarFrame, info), ct);

                // Enviar frame
                await _protocolo!.EnviarAsync(Mensagem.DeBytes(TipoMensagem.FrameTela, dados), ct);

                await Task.Delay(Configuracao.IntervaloCapturaMs, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log($"Erro ao capturar tela: {ex.Message}");
                await Task.Delay(1000, ct);
            }
        }
    }

    private void TratarEventoMouse(Mensagem mensagem)
    {
        var dados = mensagem.PayloadJson<DadosMouse>();
        if (dados == null) return;

        switch (dados.Evento)
        {
            case "Move":
                SimuladorEntrada.MoverMouse(dados.X, dados.Y);
                break;
            case "LeftDown":
                SimuladorEntrada.MouseDown(dados.X, dados.Y, "Left");
                break;
            case "LeftUp":
                SimuladorEntrada.MouseUp(dados.X, dados.Y, "Left");
                break;
            case "RightDown":
                SimuladorEntrada.MouseDown(dados.X, dados.Y, "Right");
                break;
            case "RightUp":
                SimuladorEntrada.MouseUp(dados.X, dados.Y, "Right");
                break;
            case "Scroll":
                SimuladorEntrada.ScrollMouse(dados.ScrollDelta);
                break;
        }
    }

    private void TratarEventoTeclado(Mensagem mensagem)
    {
        var dados = mensagem.PayloadJson<DadosTeclado>();
        if (dados == null) return;

        SimuladorEntrada.SimularTecla(dados.CodigoTecla, dados.Pressionada);
    }

    private void Desconectar()
    {
        if (InvokeRequired)
        {
            Invoke(Desconectar);
            return;
        }

        _sessaoAtiva = false;
        _suporteConectado = false;
        _cts?.Cancel();

        try { _protocolo?.Dispose(); } catch { }
        try { _tcpClient?.Dispose(); } catch { }
        _protocolo = null;
        _tcpClient = null;

        panelCodigo.Visible = false;
        btnDesconectar.Visible = false;
        btnConectar.Enabled = true;
        grpServidor.Enabled = true;
        lblCodigo.Text = "------";

        AtualizarStatus("Desconectado", Color.FromArgb(243, 139, 168));
    }

    private void BtnDesconectar_Click(object? sender, EventArgs e)
    {
        try
        {
            _protocolo?.EnviarAsync(Mensagem.Simples(TipoMensagem.Desconectar)).Wait();
        }
        catch { }
        Log("Sessão encerrada pelo usuário.");
        Desconectar();
    }

    private void FormCliente_FormClosing(object? sender, FormClosingEventArgs e)
    {
        try
        {
            _protocolo?.EnviarAsync(Mensagem.Simples(TipoMensagem.Desconectar)).Wait();
        }
        catch { }
        _cts?.Cancel();
    }
}
