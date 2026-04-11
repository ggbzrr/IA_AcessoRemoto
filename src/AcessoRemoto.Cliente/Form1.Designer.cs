namespace AcessoRemoto.Cliente;

partial class FormCliente
{
    /// <summary>
    ///  Required designer variable.
    /// </summary>
    private System.ComponentModel.IContainer components = null;

    /// <summary>
    ///  Clean up any resources being used.
    /// </summary>
    /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
        {
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    /// <summary>
    ///  Required method for Designer support - do not modify
    ///  the contents of this method with the code editor.
    /// </summary>
    private void InitializeComponent()
    {
        this.components = new System.ComponentModel.Container();
        this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
        this.ClientSize = new System.Drawing.Size(420, 500);
        this.Text = "Acesso Remoto - Cliente";
        this.StartPosition = FormStartPosition.CenterScreen;
        this.FormBorderStyle = FormBorderStyle.FixedSingle;
        this.MaximizeBox = false;
        this.BackColor = Color.FromArgb(30, 30, 46);
        this.ForeColor = Color.White;
        this.Font = new Font("Segoe UI", 10F);

        // === Painel Superior ===
        panelTopo = new Panel
        {
            Dock = DockStyle.Top,
            Height = 80,
            BackColor = Color.FromArgb(40, 40, 60),
            Padding = new Padding(15, 10, 15, 10)
        };

        lblTitulo = new Label
        {
            Text = "🖥️ Acesso Remoto",
            Font = new Font("Segoe UI", 18F, FontStyle.Bold),
            ForeColor = Color.FromArgb(137, 180, 250),
            AutoSize = true,
            Location = new Point(15, 10)
        };

        lblSubtitulo = new Label
        {
            Text = "Módulo Cliente - Receber Suporte",
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(166, 173, 200),
            AutoSize = true,
            Location = new Point(17, 48)
        };

        panelTopo.Controls.Add(lblTitulo);
        panelTopo.Controls.Add(lblSubtitulo);

        // === Grupo Servidor ===
        grpServidor = new GroupBox
        {
            Text = "Servidor Relay",
            ForeColor = Color.FromArgb(166, 173, 200),
            Font = new Font("Segoe UI", 9F),
            Location = new Point(15, 95),
            Size = new Size(385, 70)
        };

        lblEnderecoServidor = new Label
        {
            Text = "Endereço:",
            Location = new Point(10, 30),
            AutoSize = true,
            ForeColor = Color.White
        };

        txtServidor = new TextBox
        {
            Text = "64.181.179.174",
            Location = new Point(85, 27),
            Size = new Size(180, 25),
            BackColor = Color.FromArgb(49, 50, 68),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        txtPorta = new TextBox
        {
            Text = "7890",
            Location = new Point(275, 27),
            Size = new Size(60, 25),
            BackColor = Color.FromArgb(49, 50, 68),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        lblPorta = new Label
        {
            Text = ":",
            Location = new Point(268, 30),
            AutoSize = true,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold)
        };

        grpServidor.Controls.Add(lblEnderecoServidor);
        grpServidor.Controls.Add(txtServidor);
        grpServidor.Controls.Add(lblPorta);
        grpServidor.Controls.Add(txtPorta);

        // === Botão Conectar ===
        btnConectar = new Button
        {
            Text = "🔌  Gerar Código de Sessão",
            Location = new Point(15, 180),
            Size = new Size(385, 45),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(137, 180, 250),
            ForeColor = Color.FromArgb(30, 30, 46),
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btnConectar.FlatAppearance.BorderSize = 0;
        btnConectar.Click += BtnConectar_Click;

        // === Painel Código ===
        panelCodigo = new Panel
        {
            Location = new Point(15, 240),
            Size = new Size(385, 100),
            BackColor = Color.FromArgb(40, 40, 60),
            Visible = false
        };

        lblCodigoLabel = new Label
        {
            Text = "Código da Sessão:",
            Font = new Font("Segoe UI", 10F),
            ForeColor = Color.FromArgb(166, 173, 200),
            Location = new Point(10, 10),
            AutoSize = true
        };

        lblCodigo = new Label
        {
            Text = "------",
            Font = new Font("Segoe UI", 32F, FontStyle.Bold),
            ForeColor = Color.FromArgb(166, 227, 161),
            TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(10, 35),
            Size = new Size(365, 55)
        };

        panelCodigo.Controls.Add(lblCodigoLabel);
        panelCodigo.Controls.Add(lblCodigo);

        // === Status ===
        lblStatus = new Label
        {
            Text = "Desconectado",
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(243, 139, 168),
            Location = new Point(15, 350),
            AutoSize = true
        };

        // === Indicador de Status ===
        panelIndicador = new Panel
        {
            Size = new Size(12, 12),
            Location = new Point(395, 355),
            BackColor = Color.FromArgb(243, 139, 168)
        };

        // === Log ===
        txtLog = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Location = new Point(15, 380),
            Size = new Size(385, 100),
            BackColor = Color.FromArgb(24, 24, 37),
            ForeColor = Color.FromArgb(166, 173, 200),
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 8.5F)
        };

        // === Botão Desconectar ===
        btnDesconectar = new Button
        {
            Text = "❌  Encerrar Sessão",
            Location = new Point(215, 340),
            Size = new Size(185, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(243, 139, 168),
            ForeColor = Color.FromArgb(30, 30, 46),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Visible = false,
            Cursor = Cursors.Hand
        };
        btnDesconectar.FlatAppearance.BorderSize = 0;
        btnDesconectar.Click += BtnDesconectar_Click;

        // Adicionar controles ao form
        this.Controls.Add(panelTopo);
        this.Controls.Add(grpServidor);
        this.Controls.Add(btnConectar);
        this.Controls.Add(panelCodigo);
        this.Controls.Add(lblStatus);
        this.Controls.Add(panelIndicador);
        this.Controls.Add(btnDesconectar);
        this.Controls.Add(txtLog);
    }

    #endregion

    private Panel panelTopo;
    private Label lblTitulo;
    private Label lblSubtitulo;
    private GroupBox grpServidor;
    private Label lblEnderecoServidor;
    private TextBox txtServidor;
    private TextBox txtPorta;
    private Label lblPorta;
    private Button btnConectar;
    private Panel panelCodigo;
    private Label lblCodigoLabel;
    private Label lblCodigo;
    private Label lblStatus;
    private Panel panelIndicador;
    private TextBox txtLog;
    private Button btnDesconectar;
}
