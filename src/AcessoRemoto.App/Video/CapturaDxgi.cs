using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Vortice.DXGI;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace AcessoRemoto.App.Video;

// Captura de tela Fase 3.5.
// Caminho preferido: DXGI Desktop Duplication (GPU -> staging -> CPU BGRA).
// Fallback: System.Drawing.Graphics.CopyFromScreen (funciona em qualquer Windows,
// usado em notebooks Optimus onde DDA nao enumera outputs). Ambos produzem BGRA byte[]
// que eh convertido para NV12 pelo ConversorNv12 antes do encoder.
internal sealed class CapturaDxgi : IDisposable
{
    public int Largura { get; private set; }
    public int Altura { get; private set; }
    public string ModoCaptura => _dxgiOk ? "DXGI Desktop Duplication (GPU)" : "GDI CopyFromScreen (CPU fallback)";

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDXGIOutputDuplication? _duplication;
    private ID3D11Texture2D? _staging;
    private bool _dxgiOk;

    public CapturaDxgi()
    {
        TentarInicializarDxgi();
        if (!_dxgiOk)
        {
            // Fallback — usa resolucao da tela virtual primaria.
            var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
            Largura = bounds.Width;
            Altura = bounds.Height;
        }
    }

    private void TentarInicializarDxgi()
    {
        try
        {
            DXGI.CreateDXGIFactory1<IDXGIFactory1>(out var factory).CheckError();

            IDXGIAdapter1? adapter = null;
            if (factory is IDXGIFactory6 factory6)
            {
                factory6.EnumAdapterByGpuPreference(0u, GpuPreference.Unspecified, out adapter);
            }
            if (adapter == null)
                factory.EnumAdapters1(0u, out adapter);
            if (adapter == null) { factory.Dispose(); return; }

            var featureLevels = new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };
            var hr = D3D11.D3D11CreateDevice(
                adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
                featureLevels, out _device, out _context);
            if (hr.Failure || _device == null) { adapter.Dispose(); factory.Dispose(); return; }

            // Procura um output com DDA valido.
            for (uint i = 0; ; i++)
            {
                if (adapter.EnumOutputs(i, out var output).Failure || output == null) break;
                try
                {
                    var o1 = output.QueryInterface<IDXGIOutput1>();
                    try
                    {
                        _duplication = o1.DuplicateOutput(_device);
                        var desc = _duplication.Description;
                        Largura = (int)desc.ModeDescription.Width;
                        Altura = (int)desc.ModeDescription.Height;
                        CriarStaging();
                        _dxgiOk = true;
                        break;
                    }
                    finally { o1.Dispose(); }
                }
                catch { /* proximo output */ }
                finally { output.Dispose(); }
            }

            adapter.Dispose();
            factory.Dispose();
        }
        catch
        {
            _dxgiOk = false;
        }
        if (!_dxgiOk)
        {
            try { _duplication?.Dispose(); } catch { }
            try { _context?.Dispose(); } catch { }
            try { _device?.Dispose(); } catch { }
            _duplication = null; _context = null; _device = null;
        }
    }

    private void CriarStaging()
    {
        var desc = new Texture2DDescription
        {
            Width = (uint)Largura,
            Height = (uint)Altura,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
            MiscFlags = ResourceOptionFlags.None
        };
        _staging = _device!.CreateTexture2D(desc);
    }

    // Retorna BGRA (stride = width*4) ou null se nao houve frame novo.
    public byte[]? CapturarBgra(int timeoutMs)
    {
        if (_dxgiOk)
            return CapturarBgraDxgi(timeoutMs);
        return CapturarBgraGdi();
    }

    private byte[]? CapturarBgraDxgi(int timeoutMs)
    {
        try
        {
            var hr = _duplication!.AcquireNextFrame((uint)timeoutMs, out var info, out var desktopRes);
            if (hr.Code == unchecked((int)0x887A0027)) return null; // DXGI_ERROR_WAIT_TIMEOUT
            if (hr.Failure) { RecriarDuplicacao(); return null; }
            try
            {
                using var tex = desktopRes.QueryInterface<ID3D11Texture2D>();
                _context!.CopyResource(_staging!, tex);
            }
            finally
            {
                desktopRes.Dispose();
                _duplication.ReleaseFrame();
            }

            var mapped = _context!.Map(_staging!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                var bytes = new byte[Largura * Altura * 4];
                int rowBytes = Largura * 4;
                unsafe
                {
                    byte* src = (byte*)mapped.DataPointer;
                    fixed (byte* dst = bytes)
                    {
                        for (int y = 0; y < Altura; y++)
                        {
                            Buffer.MemoryCopy(src + y * mapped.RowPitch, dst + y * rowBytes, rowBytes, rowBytes);
                        }
                    }
                }
                return bytes;
            }
            finally { _context.Unmap(_staging!, 0); }
        }
        catch
        {
            RecriarDuplicacao();
            return null;
        }
    }

    private void RecriarDuplicacao()
    {
        try { _duplication?.Dispose(); } catch { }
        _duplication = null;
        _dxgiOk = false;
        // Proximas chamadas caem no GDI fallback ate restart manual.
    }

    private byte[]? CapturarBgraGdi()
    {
        try
        {
            using var bmp = new Bitmap(Largura, Altura, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
                g.CopyFromScreen(0, 0, 0, 0, new Size(Largura, Altura), CopyPixelOperation.SourceCopy);

            var data = bmp.LockBits(
                new Rectangle(0, 0, Largura, Altura),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var bytes = new byte[Largura * Altura * 4];
                int stride = data.Stride;
                int row = Largura * 4;
                unsafe
                {
                    byte* src = (byte*)data.Scan0;
                    fixed (byte* dst = bytes)
                    {
                        for (int y = 0; y < Altura; y++)
                            Buffer.MemoryCopy(src + y * stride, dst + y * row, row, row);
                    }
                }
                return bytes;
            }
            finally { bmp.UnlockBits(data); }
        }
        catch { return null; }
    }

    public void Dispose()
    {
        try { _staging?.Dispose(); } catch { }
        try { _duplication?.Dispose(); } catch { }
        try { _context?.Dispose(); } catch { }
        try { _device?.Dispose(); } catch { }
    }
}
