using System.Runtime.InteropServices;

namespace AcessoRemoto.Cliente;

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

    /// <summary>
    /// Move o mouse para posição relativa (0.0 a 1.0) da tela.
    /// </summary>
    public static void MoverMouse(double xRelativo, double yRelativo)
    {
        var bounds = Screen.PrimaryScreen!.Bounds;
        int x = (int)(xRelativo * bounds.Width);
        int y = (int)(yRelativo * bounds.Height);
        SetCursorPos(x, y);
    }

    /// <summary>
    /// Simula um clique de mouse na posição relativa.
    /// </summary>
    public static void CliqueMouseEsquerdo(double xRelativo, double yRelativo)
    {
        MoverMouse(xRelativo, yRelativo);

        var bounds = Screen.PrimaryScreen!.Bounds;
        int absX = (int)(xRelativo * 65535);
        int absY = (int)(yRelativo * 65535);

        var inputs = new INPUT[2];
        inputs[0] = CriarMouseInput(absX, absY, MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTDOWN);
        inputs[1] = CriarMouseInput(absX, absY, MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_LEFTUP);
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void MouseDown(double xRelativo, double yRelativo, string botao)
    {
        MoverMouse(xRelativo, yRelativo);
        int absX = (int)(xRelativo * 65535);
        int absY = (int)(yRelativo * 65535);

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
        int absX = (int)(xRelativo * 65535);
        int absY = (int)(yRelativo * 65535);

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

    /// <summary>
    /// Simula scroll do mouse.
    /// </summary>
    public static void ScrollMouse(int delta)
    {
        var input = new INPUT[1];
        input[0].type = INPUT_MOUSE;
        input[0].union.mi.dwFlags = MOUSEEVENTF_WHEEL;
        input[0].union.mi.mouseData = delta;
        SendInput(1, input, Marshal.SizeOf<INPUT>());
    }

    /// <summary>
    /// Simula tecla pressionada ou liberada.
    /// </summary>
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
