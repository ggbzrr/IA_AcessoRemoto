namespace AcessoRemoto.Suporte;

partial class FormSuporte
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
        this.ClientSize = new System.Drawing.Size(1100, 700);
        this.Text = "Acesso Remoto - Suporte Técnico";
        this.StartPosition = FormStartPosition.CenterScreen;
        this.BackColor = Color.FromArgb(30, 30, 46);
        this.ForeColor = Color.White;
        this.Font = new Font("Segoe UI", 10F);
        this.KeyPreview = true;

        // === Painel Superior (Toolbar) ===
        panelToolbar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 55,
            BackColor = Color.FromArgb(40, 40, 60),
            Padding = new Padding(10, 5, 10, 5)
        };

        lblTitulo = new Label
        {
            Text = "🛠️ Suporte Técnico",
            Font = new Font("Segoe UI", 14F, FontStyle.Bold),
            ForeColor = Color.FromArgb(137, 180, 250),
            AutoSize = true,
            Location = new Point(10, 15)
        };

        lblServidorLabel = new Label
        {
            Text = "Servidor:",
            AutoSize = true,
            Location = new Point(230, 18),
            ForeColor = Color.FromArgb(166, 173, 200),
            Font = new Font("Segoe UI", 9F)
        };

        txtServidor = new TextBox
        {
            Text = "64.181.179.174",
            Location = new Point(295, 15),
            Size = new Size(130, 25),
            BackColor = Color.FromArgb(49, 50, 68),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        txtPorta = new TextBox
        {
            Text = "7890",
            Location = new Point(435, 15),
            Size = new Size(55, 25),
            BackColor = Color.FromArgb(49, 50, 68),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        lblCodigoLabel = new Label
        {
            Text = "Código:",
            AutoSize = true,
            Location = new Point(510, 18),
            ForeColor = Color.FromArgb(166, 173, 200),
            Font = new Font("Segoe UI", 9F)
        };

        txtCodigo = new TextBox
        {
            Location = new Point(568, 15),
            Size = new Size(90, 25),
            BackColor = Color.FromArgb(49, 50, 68),
            ForeColor = Color.FromArgb(166, 227, 161),
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            MaxLength = 6,
            TextAlign = HorizontalAlignment.Center
        };

        btnConectar = new Button
        {
            Text = "🔗 Conectar",
            Location = new Point(670, 12),
            Size = new Size(120, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(137, 180, 250),
            ForeColor = Color.FromArgb(30, 30, 46),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btnConectar.FlatAppearance.BorderSize = 0;
        btnConectar.Click += BtnConectar_Click;

        btnDesconectar = new Button
        {
            Text = "❌ Desconectar",
            Location = new Point(800, 12),
            Size = new Size(130, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(243, 139, 168),
            ForeColor = Color.FromArgb(30, 30, 46),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Visible = false,
            Cursor = Cursors.Hand
        };
        btnDesconectar.FlatAppearance.BorderSize = 0;
        btnDesconectar.Click += BtnDesconectar_Click;

        chkControle = new CheckBox
        {
            Text = "Controle Remoto",
            AutoSize = true,
            Location = new Point(945, 18),
            ForeColor = Color.FromArgb(166, 173, 200),
            Font = new Font("Segoe UI", 9F),
            Checked = true,
            Visible = false
        };

        panelToolbar.Controls.Add(lblTitulo);
        panelToolbar.Controls.Add(lblServidorLabel);
        panelToolbar.Controls.Add(txtServidor);
        panelToolbar.Controls.Add(txtPorta);
        panelToolbar.Controls.Add(lblCodigoLabel);
        panelToolbar.Controls.Add(txtCodigo);
        panelToolbar.Controls.Add(btnConectar);
        panelToolbar.Controls.Add(btnDesconectar);
        panelToolbar.Controls.Add(chkControle);

        // === Barra de status inferior ===
        panelStatus = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            BackColor = Color.FromArgb(40, 40, 60),
            Padding = new Padding(10, 5, 10, 5)
        };

        lblStatus = new Label
        {
            Text = "Desconectado",
            AutoSize = true,
            Location = new Point(10, 6),
            ForeColor = Color.FromArgb(243, 139, 168),
            Font = new Font("Segoe UI", 9F)
        };

        lblFps = new Label
        {
            Text = "",
            AutoSize = true,
            Location = new Point(300, 6),
            ForeColor = Color.FromArgb(166, 173, 200),
            Font = new Font("Segoe UI", 9F)
        };

        panelStatus.Controls.Add(lblStatus);
        panelStatus.Controls.Add(lblFps);

        // === Área de visualização da tela remota ===
        picTela = new PictureBox
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(24, 24, 37),
            SizeMode = PictureBoxSizeMode.Zoom,
            Cursor = Cursors.Cross
        };
        picTela.MouseMove += PicTela_MouseMove;
        picTela.MouseDown += PicTela_MouseDown;
        picTela.MouseUp += PicTela_MouseUp;
        picTela.MouseWheel += PicTela_MouseWheel;

        // Adicionar ao form (ordem importa para Dock)
        this.Controls.Add(picTela);
        this.Controls.Add(panelStatus);
        this.Controls.Add(panelToolbar);

        this.KeyDown += FormSuporte_KeyDown;
        this.KeyUp += FormSuporte_KeyUp;
    }

    #endregion

    private Panel panelToolbar;
    private Label lblTitulo;
    private Label lblServidorLabel;
    private TextBox txtServidor;
    private TextBox txtPorta;
    private Label lblCodigoLabel;
    private TextBox txtCodigo;
    private Button btnConectar;
    private Button btnDesconectar;
    private CheckBox chkControle;
    private Panel panelStatus;
    private Label lblStatus;
    private Label lblFps;
    private PictureBox picTela;
}
