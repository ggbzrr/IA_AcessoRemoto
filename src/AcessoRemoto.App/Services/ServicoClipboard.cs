using System.Runtime.InteropServices;
using System.Windows.Forms;
using AcessoRemoto.Comum;

namespace AcessoRemoto.App.Services;

// Sincroniza area de transferencia (apenas texto) entre host e suporte.
// Escuta WM_CLIPBOARDUPDATE via AddClipboardFormatListener numa NativeWindow
// invisivel criada internamente. Quando o clipboard local muda, dispara
// OnClipboardLocalMudou; quando chega um clipboard remoto, AplicarClipboardRemoto
// seta o Clipboard.SetText marcando o conteudo para ignorar o proprio eco.
public sealed class ServicoClipboard : IDisposable
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int TamanhoMaximo = 1_000_000; // ~1 MB de texto

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    private sealed class JanelaListener : NativeWindow
    {
        public event Action? OnClipboardUpdate;
        public JanelaListener() { CreateHandle(new CreateParams()); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CLIPBOARDUPDATE) OnClipboardUpdate?.Invoke();
            base.WndProc(ref m);
        }
    }

    private readonly JanelaListener _janela;
    private readonly SynchronizationContext? _uiCtx;
    private string? _ultimoAplicadoConteudo;
    private bool _registrado;
    private bool _disposed;

    public event Action<DadosClipboard>? OnClipboardLocalMudou;
    public event Action<string>? OnLog;

    public ServicoClipboard()
    {
        _uiCtx = SynchronizationContext.Current;
        _janela = new JanelaListener();
        _janela.OnClipboardUpdate += TratarMudancaLocal;
        _registrado = AddClipboardFormatListener(_janela.Handle);
    }

    private void TratarMudancaLocal()
    {
        if (_disposed) return;
        // Delay fora do WndProc para não bloquear o message pump do Windows.
        // Thread.Sleep aqui causaria freeze de teclado e mouse.
        _ = Task.Run(async () =>
        {
            await Task.Delay(50);
            if (_disposed) return;
            _uiCtx?.Post(_ => LerClipboard(), null);
        });
    }

    private void LerClipboard()
    {
        if (_disposed) return;
        try
        {
            if (!Clipboard.ContainsText()) return;
            string texto = Clipboard.GetText();
            if (string.IsNullOrEmpty(texto)) return;
            if (texto.Length > TamanhoMaximo)
            {
                OnLog?.Invoke($"Clipboard ignorado: {texto.Length} chars > limite");
                return;
            }
            if (_ultimoAplicadoConteudo != null && texto == _ultimoAplicadoConteudo)
                return; // eco do AplicarClipboardRemoto
            OnClipboardLocalMudou?.Invoke(new DadosClipboard { Conteudo = texto });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ServicoClipboard.TratarMudancaLocal: {ex.Message}");
        }
    }

    public void AplicarClipboardRemoto(DadosClipboard dados)
    {
        if (_disposed || dados == null) return;
        string texto = dados.Conteudo ?? "";
        if (texto.Length > TamanhoMaximo) return;

        void Aplicar()
        {
            try
            {
                _ultimoAplicadoConteudo = texto;
                if (string.IsNullOrEmpty(texto)) Clipboard.Clear();
                else Clipboard.SetText(texto);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ServicoClipboard.Aplicar: {ex.Message}");
            }
        }

        if (_uiCtx != null) _uiCtx.Post(_ => Aplicar(), null);
        else Aplicar();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { if (_registrado) RemoveClipboardFormatListener(_janela.Handle); } catch { }
        try { _janela.DestroyHandle(); } catch { }
    }
}
