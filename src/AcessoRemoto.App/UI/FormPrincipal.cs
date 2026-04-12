namespace AcessoRemoto.App.UI;

public class FormPrincipal : Form
{
    private TextBox _txtServidor = null!;
    private TextBox _txtPorta = null!;
    private PainelCompartilhar _painelCompartilhar = null!;
    private PainelConectar _painelConectar = null!;

    public FormPrincipal()
    {
        InitUI();
        this.FormClosing += FormPrincipal_FormClosing;
    }

    private void InitUI()
    {
        Text = "Acesso Remoto";
        ClientSize = new Size(700, 680);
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
            Location = new Point(15, 8)
        };

        var lblServidorLabel = new Label
        {
            Text = "Servidor:",
            AutoSize = true,
            Location = new Point(15, 45),
            ForeColor = Color.FromArgb(166, 173, 200),
            Font = new Font("Segoe UI", 9F)
        };

        _txtServidor = new TextBox
        {
            Text = "64.181.179.174",
            Location = new Point(80, 42),
            Size = new Size(150, 25),
            BackColor = Color.FromArgb(49, 50, 68),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        var lblPortaLabel = new Label
        {
            Text = ":",
            AutoSize = true,
            Location = new Point(234, 45),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold)
        };

        _txtPorta = new TextBox
        {
            Text = "7890",
            Location = new Point(245, 42),
            Size = new Size(55, 25),
            BackColor = Color.FromArgb(49, 50, 68),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        panelTopo.Controls.Add(lblTitulo);
        panelTopo.Controls.Add(lblServidorLabel);
        panelTopo.Controls.Add(_txtServidor);
        panelTopo.Controls.Add(lblPortaLabel);
        panelTopo.Controls.Add(_txtPorta);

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

    private (string servidor, int porta) ObterConfig()
    {
        var servidor = _txtServidor.Text.Trim();
        if (!int.TryParse(_txtPorta.Text.Trim(), out var porta))
            porta = 7890;
        return (servidor, porta);
    }

    private void FormPrincipal_FormClosing(object? sender, FormClosingEventArgs e)
    {
        _painelCompartilhar.Encerrar();
        _painelConectar.Encerrar();
    }
}
