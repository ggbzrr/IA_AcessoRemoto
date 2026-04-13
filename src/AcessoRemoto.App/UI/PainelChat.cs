using AcessoRemoto.App.Services;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.UI;

public class PainelChat : UserControl
{
    private readonly RichTextBox _rtb;
    private readonly TextBox _txtEntrada;
    private readonly Button _btnEnviar;
    private ServicoChat? _chat;
    private Action<DadosChat>? _handler;

    public bool EntradaComFoco { get; private set; }

    public PainelChat()
    {
        Dock = DockStyle.Fill;

        _rtb = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9f),
            BorderStyle = BorderStyle.None,
            HideSelection = true
        };

        var rodape = new Panel { Dock = DockStyle.Bottom, Height = 36, Padding = new Padding(4) };
        _txtEntrada = new TextBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9f) };
        _btnEnviar = new Button { Dock = DockStyle.Right, Text = "Enviar", Width = 72 };

        _txtEntrada.GotFocus += (_, _) => EntradaComFoco = true;
        _txtEntrada.LostFocus += (_, _) => EntradaComFoco = false;
        _txtEntrada.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                _ = EnviarAsync();
            }
        };
        _btnEnviar.Click += async (_, _) => await EnviarAsync();

        rodape.Controls.Add(_txtEntrada);
        rodape.Controls.Add(_btnEnviar);

        var titulo = new Label
        {
            Dock = DockStyle.Top,
            Height = 24,
            Text = " Chat",
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Color.FromArgb(240, 240, 240),
            Font = new Font("Segoe UI", 9f, FontStyle.Bold)
        };

        Controls.Add(_rtb);
        Controls.Add(rodape);
        Controls.Add(titulo);
    }

    public void Vincular(ServicoChat chat)
    {
        Desvincular();
        _chat = chat;
        _handler = OnMensagem;
        _chat.OnMensagemRecebida += _handler;

        _rtb.Clear();
        foreach (var m in _chat.Historico)
            Renderizar(m);
    }

    public void Desvincular()
    {
        if (_chat != null && _handler != null)
            _chat.OnMensagemRecebida -= _handler;
        _chat = null;
        _handler = null;
    }

    private void OnMensagem(DadosChat dados)
    {
        if (IsHandleCreated)
            BeginInvoke(new Action(() => Renderizar(dados)));
        else
            Renderizar(dados);
    }

    private void Renderizar(DadosChat dados)
    {
        var hora = dados.HoraUtc.ToLocalTime().ToString("HH:mm");
        var ehLocal = _chat != null && dados.Remetente == _chat.NomeLocal;

        _rtb.SelectionStart = _rtb.TextLength;
        _rtb.SelectionLength = 0;

        _rtb.SelectionColor = Color.Gray;
        _rtb.AppendText($"[{hora}] ");

        _rtb.SelectionColor = ehLocal ? Color.Gray : Color.Black;
        _rtb.SelectionFont = new Font("Segoe UI", 9f, FontStyle.Bold);
        _rtb.AppendText($"{dados.Remetente}: ");

        _rtb.SelectionFont = new Font("Segoe UI", 9f, FontStyle.Regular);
        _rtb.SelectionColor = ehLocal ? Color.Gray : Color.Black;
        _rtb.AppendText($"{dados.Texto}{Environment.NewLine}");

        _rtb.SelectionStart = _rtb.TextLength;
        _rtb.ScrollToCaret();
    }

    private async Task EnviarAsync()
    {
        if (_chat == null) return;
        var texto = _txtEntrada.Text;
        if (string.IsNullOrWhiteSpace(texto)) return;
        _txtEntrada.Clear();
        await _chat.EnviarAsync(texto);
    }
}
