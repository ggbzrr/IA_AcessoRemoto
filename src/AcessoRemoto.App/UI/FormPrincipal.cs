namespace AcessoRemoto.App.UI;

public class FormPrincipal : Form
{
    private PainelCompartilhar _painelCompartilhar = null!;
    private PainelConectar _painelConectar = null!;
    private bool _chatAberto;
    private const int LarguraBase = 700;
    private const int LarguraChat = 320;

    private const string ServidorRelayHost = "64.181.179.174";
    private const int ServidorRelayPorta = 7890;

    public FormPrincipal()
    {
        InitUI();
        this.FormClosing += FormPrincipal_FormClosing;
    }

    private void InitUI()
    {
        Text = "Acesso Remoto";
        ClientSize = new Size(LarguraBase, 680);
        BackColor = Color.FromArgb(30, 30, 46);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10F);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;

        // Header
        var panelTopo = new Panel
        {
            Dock = DockStyle.Top,
            Height = 75,
            BackColor = Color.FromArgb(40, 40, 60),
            Padding = new Padding(15, 10, 15, 10)
        };

        var lblTitulo = new Label
        {
            Text = "Acesso Remoto",
            Font = new Font("Segoe UI", 18F, FontStyle.Bold),
            ForeColor = Color.FromArgb(137, 180, 250),
            AutoSize = true,
            Location = new Point(15, 20)
        };

        panelTopo.Controls.Add(lblTitulo);

        // Separator
        var separator = new Panel
        {
            Location = new Point(345, 85),
            Size = new Size(2, 570),
            BackColor = Color.FromArgb(49, 50, 68)
        };

        // Left panel - Share
        _painelCompartilhar = new PainelCompartilhar
        {
            Location = new Point(10, 85),
            ObterConfigServidor = ObterConfig
        };
        _painelCompartilhar.OnChatToggle += AbrirFecharChat;

        // Right panel - Connect
        _painelConectar = new PainelConectar
        {
            Location = new Point(360, 85),
            ObterConfigServidor = ObterConfig
        };

        Controls.Add(panelTopo);
        Controls.Add(separator);
        Controls.Add(_painelCompartilhar);
        Controls.Add(_painelConectar);
    }

    private void AbrirFecharChat(PainelChat painel, bool abrir)
    {
        if (abrir && !_chatAberto)
        {
            ClientSize = new Size(LarguraBase + LarguraChat, ClientSize.Height);
            painel.Location = new Point(LarguraBase + 5, 85);
            painel.Size = new Size(LarguraChat - 10, ClientSize.Height - 90);
            Controls.Add(painel);
            painel.Visible = true;
            _chatAberto = true;
        }
        else if (!abrir && _chatAberto)
        {
            Controls.Remove(painel);
            painel.Visible = false;
            ClientSize = new Size(LarguraBase, ClientSize.Height);
            _chatAberto = false;
        }
    }

    private (string servidor, int porta) ObterConfig() =>
        (ServidorRelayHost, ServidorRelayPorta);

    private void FormPrincipal_FormClosing(object? sender, FormClosingEventArgs e)
    {
        _painelCompartilhar.Encerrar();
        _painelConectar.Encerrar();
    }
}
