using System.Runtime.InteropServices;

namespace AcessoRemoto.App.Win32;

/// <summary>
/// Simula entrada de mouse e teclado no computador local.
/// </summary>
public static class SimuladorEntrada
{
    #region Structs e flags do Windows

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public int mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    private const uint KEYEVENTF_KEYUP = 0x0002;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int X, int Y);

    #endregion

    private static Rectangle _monitorAlvo = Rectangle.Empty;

    public static void DefinirMonitorAlvo(int left, int top, int largura, int altura)
    {
        _monitorAlvo = new Rectangle(left, top, largura, altura);
    }

    public static void MoverMouse(double xRelativo, double yRelativo)
    {
        Rectangle bounds = _monitorAlvo.IsEmpty
            ? (Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080))
            : _monitorAlvo;
        int x = bounds.Left + (int)(xRelativo * bounds.Width);
        int y = bounds.Top + (int)(yRelativo * bounds.Height);
        SetCursorPos(x, y);
    }

    // Converte coordenada relativa ao monitor alvo para o espaço virtual do Windows
    // MOUSEEVENTF_ABSOLUTE usa 0-65535 cobrindo o desktop virtual inteiro (todos os monitores).
    private static (int absX, int absY) RelativoParaAbsoluto(double xRelativo, double yRelativo)
    {
        Rectangle bounds = _monitorAlvo.IsEmpty
            ? (Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080))
            : _monitorAlvo;

        // Posição física em pixels dentro do desktop virtual
        int pixelX = bounds.Left + (int)(xRelativo * bounds.Width);
        int pixelY = bounds.Top + (int)(yRelativo * bounds.Height);

        // Desktop virtual: pode ter monitores à esquerda/acima com coordenadas negativas.
        // GetSystemMetrics(SM_XVIRTUALSCREEN/SM_YVIRTUALSCREEN) retorna a origem do desktop virtual.
        int vLeft = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vTop = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vWidth = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vHeight = GetSystemMetrics(SM_CYVIRTUALSCREEN);

        if (vWidth <= 0) vWidth = 1920;
        if (vHeight <= 0) vHeight = 1080;

        int absX = (int)((double)(pixelX - vLeft) / vWidth * 65535);
        int absY = (int)((double)(pixelY - vTop) / vHeight * 65535);
        return (Math.Clamp(absX, 0, 65535), Math.Clamp(absY, 0, 65535));
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    public static void CliqueMouseEsquerdo(double xRelativo, double yRelativo)
    {
        MoverMouse(xRelativo, yRelativo);
        var (absX, absY) = RelativoParaAbsoluto(xRelativo, yRelativo);

        var inputs = new INPUT[2];
        inputs[0] = CriarMouseInput(absX, absY, MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTDOWN);
        inputs[1] = CriarMouseInput(absX, absY, MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTUP);
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void MouseDown(double xRelativo, double yRelativo, string botao)
    {
        MoverMouse(xRelativo, yRelativo);
        var (absX, absY) = RelativoParaAbsoluto(xRelativo, yRelativo);

        uint flag = botao switch
        {
            "Left" => MOUSEEVENTF_LEFTDOWN,
            "Right" => MOUSEEVENTF_RIGHTDOWN,
            "Middle" => MOUSEEVENTF_MIDDLEDOWN,
            _ => MOUSEEVENTF_LEFTDOWN
        };

        var input = new INPUT[] { CriarMouseInput(absX, absY, MOUSEEVENTF_ABSOLUTE | flag) };
        SendInput(1, input, Marshal.SizeOf<INPUT>());
    }

    public static void MouseUp(double xRelativo, double yRelativo, string botao)
    {
        var (absX, absY) = RelativoParaAbsoluto(xRelativo, yRelativo);

        uint flag = botao switch
        {
            "Left" => MOUSEEVENTF_LEFTUP,
            "Right" => MOUSEEVENTF_RIGHTUP,
            "Middle" => MOUSEEVENTF_MIDDLEUP,
            _ => MOUSEEVENTF_LEFTUP
        };

        var input = new INPUT[] { CriarMouseInput(absX, absY, MOUSEEVENTF_ABSOLUTE | flag) };
        SendInput(1, input, Marshal.SizeOf<INPUT>());
    }

    public static void ScrollMouse(int delta)
    {
        var input = new INPUT[1];
        input[0].type = INPUT_MOUSE;
        input[0].union.mi.dwFlags = MOUSEEVENTF_WHEEL;
        input[0].union.mi.mouseData = delta;
        SendInput(1, input, Marshal.SizeOf<INPUT>());
    }

    public static void SimularTecla(int codigoTecla, bool pressionada)
    {
        var input = new INPUT[1];
        input[0].type = INPUT_KEYBOARD;
        input[0].union.ki.wVk = (ushort)codigoTecla;
        input[0].union.ki.dwFlags = pressionada ? 0 : KEYEVENTF_KEYUP;
        SendInput(1, input, Marshal.SizeOf<INPUT>());
    }

    private static INPUT CriarMouseInput(int dx, int dy, uint flags)
    {
        return new INPUT
        {
            type = INPUT_MOUSE,
            union = new INPUTUNION
            {
                mi = new MOUSEINPUT
                {
                    dx = dx,
                    dy = dy,
                    dwFlags = flags,
                    mouseData = 0,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero
                }
            }
        };
    }
}
