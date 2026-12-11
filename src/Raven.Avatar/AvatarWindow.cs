using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Raven.Avatar;

/// <summary>
/// Ventana transparente, siempre encima y sin barra de tareas con el avatar (Windows). Ventana en capas con
/// alfa por píxel: lo transparente deja pasar los clics y el cuerpo se arrastra con el ratón.
/// Es la pieza provisional hasta que WolfGlue tenga <c>GlueSurfaceWindow</c> (ver su DOC/VENTANAS-ACELERADAS.md).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class AvatarWindow : IDisposable
{
    private readonly AvatarModel _model;
    private readonly Animator _animator;
    private readonly int _logicalW, _logicalH;
    private readonly string _openText, _closeText;
    private Thread? _thread;
    private volatile nint _hwnd;
    private volatile bool _closing;
    private byte* _bits;
    private int _w, _h;
    private static AvatarWindow? s_current;

    /// <summary>Doble clic sobre el avatar o «Abrir chat» del menú.</summary>
    public event Action? OpenRequested;
    /// <summary>La ventana se cerró (por el menú o por <see cref="Dispose"/>).</summary>
    public event Action? Closed;
    /// <summary>El usuario eligió «Ocultar avatar» en su menú (distinto de un cierre por salir de la app).</summary>
    public event Action? HideRequested;

    public AvatarWindow(AvatarModel model, int width = 340, int height = 500, string openText = "Open chat", string closeText = "Hide avatar")
    {
        _model = model; _animator = new Animator(model);
        _logicalW = width; _logicalH = height; _openText = openText; _closeText = closeText;
    }

    /// <summary>«Vulkan (GPU)» o «CPU», y el motivo si cayó a CPU.</summary>
    public string RendererName { get; private set; } = "";
    public string? RendererNote { get; private set; }

    public bool IsOpen => _hwnd != 0 && !_closing;

    public bool Speaking { get => _animator.Speaking; set => _animator.Speaking = value; }

    public void SetExpression(string name, float weight) => _animator.SetExpression(name, weight);

    /// <summary>Emoción por nombre (neutral, happy, playful, smug, surprised, thinking, bored, sad, annoyed, angry).</summary>
    public void SetEmotion(string name) => _animator.SetEmotion(name);

    /// <summary>Si la mirada sigue al cursor (por defecto sí).</summary>
    public bool FollowCursor { get; set; } = true;

    private readonly SpeechBubble _bubble = new();

    /// <summary>Distancia en píxeles del cursor a la cabeza del avatar (se actualiza cada fotograma).</summary>
    public double CursorDistance { get; private set; } = double.NaN;

    /// <summary>El usuario ha pulsado sobre el avatar.</summary>
    public event Action? Poked;
    private (string Text, int Ttl, IReadOnlyList<string>? Buttons)? _say;
    private readonly object _sayLock = new();

    /// <summary>El usuario hizo clic en el bocadillo.</summary>
    public event Action? BubbleClicked { add => _bubble.Clicked += value; remove => _bubble.Clicked -= value; }

    /// <summary>Muestra un bocadillo de cómic junto al avatar durante <paramref name="ttlMs"/> milisegundos.</summary>
    public void Say(string text, int ttlMs = 9000) { lock (_sayLock) _say = (text, ttlMs, null); }

    /// <summary>Pregunta con botones en el bocadillo. Al pulsar uno se dispara <see cref="ChoiceMade"/>; si se descarta o caduca, <see cref="ChoiceDismissed"/>.</summary>
    public void Ask(string text, IReadOnlyList<string> buttons, int ttlMs) { lock (_sayLock) _say = (text, ttlMs, buttons); }

    public event Action<int> ChoiceMade { add => _bubble.Chosen += value; remove => _bubble.Chosen -= value; }
    public event Action ChoiceDismissed { add => _bubble.Dismissed += value; remove => _bubble.Dismissed -= value; }

    /// <summary>true mientras hay un bocadillo en pantalla.</summary>
    public bool BubbleVisible => _bubble.Visible;

    public void Show()
    {
        if (_thread != null) return;
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Raven avatar" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait(5000);
    }

    public void Dispose()
    {
        _closing = true;
        if (_hwnd != 0) PostMessageW(_hwnd, WM_CLOSE, 0, 0);
        _thread?.Join(2000);
    }

    // ---------- hilo de la ventana ----------

    private void Run(ManualResetEventSlim ready)
    {
        s_current = this;
        timeBeginPeriod(1);
        try
        {
            double scale = Math.Max(1, GetDpiForSystem() / 96.0);
            _w = (int)(_logicalW * scale); _h = (int)(_logicalH * scale);
            using var rast = AvatarRenderers.Create(_model, _w, _h, out var note);
            RendererName = rast.Name; RendererNote = note;

            nint hInst = GetModuleHandleW(0);
            fixed (char* cls = "RavenAvatar")
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = &WndProc,
                    hInstance = hInst,
                    hCursor = LoadCursorW(0, 32512),
                    lpszClassName = cls,
                };
                RegisterClassExW(&wc);
                RECT wa; SystemParametersInfoW(0x0030, 0, &wa, 0);
                int x = wa.right - _w - 24, y = wa.bottom - _h - 8;
                _hwnd = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                    cls, cls, WS_POPUP, x, y, _w, _h, 0, 0, hInst, 0);
            }
            if (_hwnd == 0) return;

            nint screen = GetDC(0);
            nint mem = CreateCompatibleDC(screen);
            var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = _w, biHeight = -_h, biPlanes = 1, biBitCount = 32 };
            nint bits;
            nint dib = CreateDIBSection(mem, &bi, 0, &bits, 0, 0);
            SelectObject(mem, dib);
            _bits = (byte*)bits;
            ShowWindow(_hwnd, 8 /* SW_SHOWNA */);
            ready.Set();

            var clock = Stopwatch.StartNew();
            while (!_closing)
            {
                MSG msg;
                while (PeekMessageW(&msg, 0, 0, 0, 1))
                {
                    if (msg.message == WM_QUIT) { _closing = true; break; }
                    TranslateMessage(&msg); DispatchMessageW(&msg);
                }
                if (_closing) break;
                long t0 = clock.ElapsedMilliseconds;
                UpdateGaze();
                EnsureOnScreen();
                ShowPendingBubble();
                _bubble.Tick();
                _animator.Update(clock.Elapsed.TotalSeconds);
                rast.Render(_bits);
                POINT src = default;
                SIZE size = new() { cx = _w, cy = _h };
                BLENDFUNCTION bf = new() { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                UpdateLayeredWindow(_hwnd, screen, null, &size, mem, &src, 0, &bf, 2);
                long left = 33 - (clock.ElapsedMilliseconds - t0);
                if (left > 0) Thread.Sleep((int)left);
            }

            _bubble.Dispose();
            DestroyWindow(_hwnd);
            DeleteObject(dib); DeleteDC(mem); ReleaseDC(0, screen);
        }
        finally
        {
            timeEndPeriod(1);
            _hwnd = 0; _bits = null;
            ready.Set();
            s_current = null;
            Closed?.Invoke();
        }
    }

    /// <summary>Mirada hacia el cursor: ángulos desde el centro de la cabeza (aprox. 28 % desde arriba de la ventana).</summary>
    private void UpdateGaze()
    {
        if (_hwnd == 0) return;
        RECT r; GetWindowRect(_hwnd, &r);
        POINT p; GetCursorPos(&p);
        double cx = (r.left + r.right) / 2.0, cy = r.top + (r.bottom - r.top) * 0.28;
        CursorDistance = Math.Sqrt((p.x - cx) * (p.x - cx) + (p.y - cy) * (p.y - cy));
        if (!FollowCursor) { _animator.CursorGaze = 0; return; }
        double d = Math.Max(300, _h * 0.9);
        _animator.CursorGaze = 1;
        _animator.SetGaze((float)Math.Atan2(p.x - cx, d), (float)Math.Atan2(p.y - cy, d));
    }

    private volatile bool _bring;
    private long _lastCheck;

    /// <summary>Lo devuelve a la esquina visible de la pantalla (por si quedó fuera, p. ej. tras quitar un monitor).</summary>
    public void BringToScreen() => _bring = true;

    /// <summary>Cada segundo comprueba que la ventana toca algún monitor; si no, o si se pidió, la recoloca.</summary>
    private void EnsureOnScreen()
    {
        long now = Environment.TickCount64;
        if (!_bring && now - _lastCheck < 1000) return;
        _lastCheck = now;
        if (_hwnd == 0) return;
        RECT r; GetWindowRect(_hwnd, &r);
        if (!_bring && MonitorFromRect(&r, 0 /* MONITOR_DEFAULTTONULL */) != 0) return;
        _bring = false;
        RECT wa; SystemParametersInfoW(0x0030, 0, &wa, 0);
        SetWindowPos(_hwnd, -1 /* HWND_TOPMOST */, wa.right - _w - 24, wa.bottom - _h - 8, 0, 0, 0x0001 | 0x0010 /* NOSIZE | NOACTIVATE */);
    }

    private void ShowPendingBubble()

    {
        (string Text, int Ttl, IReadOnlyList<string>? Buttons)? s;
        lock (_sayLock) { s = _say; _say = null; }
        if (s is not { } v || _hwnd == 0) return;
        RECT r; GetWindowRect(_hwnd, &r);
        _bubble.Show(v.Text, v.Ttl, r.left + (int)(_w * 0.42), r.top + (int)(_h * 0.16), Math.Max(1, GetDpiForSystem() / 96.0), v.Buttons);
    }

    private nint HandleMessage(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_NCHITTEST:
                return HTCAPTION;                                  // arrastrar desde el cuerpo
            case WM_NCLBUTTONDOWN:
                Poked?.Invoke();
                break;                                             // sigue el arrastre normal
            case WM_NCLBUTTONDBLCLK:
                OpenRequested?.Invoke();
                return 0;
            case WM_NCRBUTTONUP:
                ShowMenu(hwnd);
                return 0;
            case WM_CLOSE:
                _closing = true;
                return 0;
            case WM_NCACTIVATE:
                return 1;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu(nint hwnd)
    {
        nint menu = CreatePopupMenu();
        fixed (char* a = _openText) fixed (char* b = _closeText)
        {
            AppendMenuW(menu, 0, 1, a);
            AppendMenuW(menu, 0, 2, b);
        }
        POINT p; GetCursorPos(&p);
        SetForegroundWindow(hwnd);
        int cmd = TrackPopupMenu(menu, 0x0100 /* TPM_RETURNCMD */, p.x, p.y, 0, hwnd, 0);
        DestroyMenu(menu);
        if (cmd == 1) OpenRequested?.Invoke();
        else if (cmd == 2) { HideRequested?.Invoke(); _closing = true; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam) =>
        s_current is { } w ? w.HandleMessage(hwnd, msg, wParam, lParam) : DefWindowProcW(hwnd, msg, wParam, lParam);

    // ---------- Win32 ----------

    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    private const uint WM_CLOSE = 0x10, WM_QUIT = 0x12, WM_NCHITTEST = 0x84, WM_NCACTIVATE = 0x86, WM_NCLBUTTONDOWN = 0xA1, WM_NCLBUTTONDBLCLK = 0xA3, WM_NCRBUTTONUP = 0xA5;
    private const nint HTCAPTION = 2;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public POINT pt; public uint lPrivate; }
    [StructLayout(LayoutKind.Sequential)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style; public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> lpfnWndProc;
        public int cbClsExtra, cbWndExtra; public nint hInstance, hIcon, hCursor, hbrBackground; public char* lpszMenuName, lpszClassName; public nint hIconSm;
    }

    [DllImport("user32.dll")] private static extern ushort RegisterClassExW(WNDCLASSEXW* wc);
    [DllImport("user32.dll")] private static extern nint CreateWindowExW(uint ex, char* cls, char* name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint h, uint m, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(MSG* m, nint h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(MSG* m);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(MSG* m);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint h);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint h, uint m, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint inst, nint id);
    [DllImport("user32.dll")] private static extern nint GetDC(nint h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint h, nint dc);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint h, nint dst, POINT* pdst, SIZE* size, nint src, POINT* psrc, uint key, BLENDFUNCTION* bf, uint flags);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint p1, RECT* p2, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, char* text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(POINT* p);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, RECT* r);
    [DllImport("user32.dll")] private static extern nint MonitorFromRect(RECT* r, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(nint name);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, BITMAPINFOHEADER* bi, uint usage, nint* bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);
}
