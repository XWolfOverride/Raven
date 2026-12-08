using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Raven.Avatar;

/// <summary>
/// Bocadillo de cómic: ventana en capas propia (alfa por píxel), con la forma dibujada a mano (rectángulo redondeado
/// con cola, suavizado por supermuestreo) y el texto con GDI. Vive en el hilo de la ventana del avatar.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class SpeechBubble : IDisposable
{
    private const int TailH = 22, Pad = 14, MaxTextW = 250, Radius = 16, SS = 3;
    private nint _hwnd, _mem, _dib;
    private long _until;
    private byte* _bits;
    private int _w, _h;
    private static SpeechBubble? s_current;

    private readonly List<RECT> _buttons = [];
    private readonly List<string> _buttonText = [];

    public event Action? Clicked;
    /// <summary>Se pulsó el botón con ese índice.</summary>
    public event Action<int>? Chosen;
    /// <summary>Se descartó con el botón derecho (un bocadillo con botones solo se cierra así, al pulsar uno o al caducar).</summary>
    public event Action? Dismissed;
    public bool HasButtons => _buttons.Count > 0;
    public bool Visible => _hwnd != 0 && _until > Environment.TickCount64;

    /// <summary>Muestra el texto durante <paramref name="ttlMs"/>; la cola apunta hacia (tailX, tailY) en pantalla. Con botones, el clic en uno llama a <see cref="Chosen"/>.</summary>
    public void Show(string text, int ttlMs, int tailX, int tailY, double scale, IReadOnlyList<string>? buttons = null)
    {
        Hide();
        s_current = this;
        text = text.Length > 400 ? text[..400] + "…" : text;
        nint screen = GetDC(0);
        nint dc = CreateCompatibleDC(screen);
        int fh = (int)(-15 * scale);
        nint font;
        fixed (char* face = "Segoe Print") font = CreateFontW(fh, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 4, 0, face);
        // Segoe Print puede no existir: GDI sustituye por una de respaldo; la medida usa la misma fuente.
        SelectObject(dc, font);
        RECT tr = new() { right = (int)(MaxTextW * scale) };
        fixed (char* t = text) DrawTextW(dc, t, text.Length, &tr, DT_CALCRECT | DT_WORDBREAK | DT_NOPREFIX);
        int pad = (int)(Pad * scale), tail = (int)(TailH * scale);

        // botones: se miden y se reparten en filas
        _buttons.Clear(); _buttonText.Clear();
        int contentW = tr.right, extraH = 0;
        if (buttons is { Count: > 0 })
        {
            int bpad = (int)(10 * scale), gap = (int)(8 * scale), rowW = Math.Max(tr.right, (int)(220 * scale));
            int x = 0, y = 0, bh = 0;
            foreach (var label in buttons)
            {
                RECT br = new() { right = rowW };
                fixed (char* t = label) DrawTextW(dc, t, label.Length, &br, DT_CALCRECT | DT_SINGLELINE | DT_NOPREFIX);
                int bw = br.right + bpad * 2; bh = br.bottom + (int)(10 * scale);
                if (x > 0 && x + bw > rowW) { x = 0; y += bh + gap; }
                _buttons.Add(new RECT { left = x, top = y, right = x + bw, bottom = y + bh });
                _buttonText.Add(label);
                x += bw + gap; contentW = Math.Max(contentW, x - gap);
            }
            extraH = gap + y + bh;
        }
        _w = contentW + pad * 2; _h = tr.bottom + extraH + pad * 2 + tail;
        int bodyH = _h - tail;
        int oy = pad + tr.bottom + (int)(8 * scale);
        for (int i = 0; i < _buttons.Count; i++)
        {
            var b = _buttons[i];
            _buttons[i] = new RECT { left = b.left + pad, top = b.top + oy, right = b.right + pad, bottom = b.bottom + oy };
        }

        var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = _w, biHeight = -_h, biPlanes = 1, biBitCount = 32 };
        nint bits;
        _dib = CreateDIBSection(dc, &bi, 0, &bits, 0, 0);
        _bits = (byte*)bits; _mem = dc;
        SelectObject(dc, _dib); SelectObject(dc, font);

        // forma: máscara (0..255) del cuerpo y del borde, por supermuestreo
        var fill = new byte[_w * _h]; var edge = new byte[_w * _h];
        double r = Radius * scale, bw2 = 2.2 * scale;
        double tx0 = _w - pad - 46 * scale, tx1 = tx0 + 26 * scale, tipX = _w - pad + 6 * scale, tipY = _h - 1;
        for (int y = 0; y < _h; y++)
            for (int x = 0; x < _w; x++)
            {
                int inF = 0, inE = 0;
                for (int sy = 0; sy < SS; sy++)
                    for (int sx = 0; sx < SS; sx++)
                    {
                        double px = x + (sx + .5) / SS, py = y + (sy + .5) / SS;
                        double d = Dist(px, py, _w, bodyH, r, tx0, tx1, tipX, tipY, bw2);
                        if (d <= 0) inF++;
                        if (d <= 0 && d > -bw2) inE++;
                    }
                fill[y * _w + x] = (byte)(inF * 255 / (SS * SS));
                edge[y * _w + x] = (byte)(inE * 255 / (SS * SS));
            }
        // pintar: relleno claro y borde oscuro (premultiplicado)
        for (int i = 0; i < _w * _h; i++)
        {
            int a = fill[i], e = edge[i];
            int v = (255 * (a - e) + 30 * e) / 255;       // mezcla blanco/borde
            byte* p = _bits + i * 4;
            p[0] = p[1] = p[2] = (byte)(v * a / 255 > 255 ? 255 : v * a / 255);
            p[3] = (byte)a;
        }
        foreach (var b in _buttons) PaintButton(b, scale);
        // texto con GDI (borra el alfa de lo que toca) y luego se restaura desde la máscara
        SetBkMode(dc, 1); SetTextColor(dc, 0x201818);
        RECT dr = new() { left = pad, top = pad, right = pad + tr.right, bottom = pad + tr.bottom };
        fixed (char* t = text) DrawTextW(dc, t, text.Length, &dr, DT_WORDBREAK | DT_NOPREFIX);
        SetTextColor(dc, 0x602818);
        for (int i = 0; i < _buttons.Count; i++)
        {
            var b = _buttons[i];
            var lr = b;
            fixed (char* t = _buttonText[i]) DrawTextW(dc, t, _buttonText[i].Length, &lr, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
        }
        for (int i = 0; i < _w * _h; i++) _bits[i * 4 + 3] = fill[i];
        DeleteObject(font);

        RECT wa; SystemParametersInfoW(0x0030, 0, &wa, 0);
        int x0 = Math.Clamp(tailX - (_w - pad - 20), wa.left, Math.Max(wa.left, wa.right - _w));
        int y0 = Math.Clamp(tailY - _h, wa.top, Math.Max(wa.top, wa.bottom - _h));

        nint hInst = GetModuleHandleW(0);
        fixed (char* cls = "RavenBubble")
        {
            var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &WndProc, hInstance = hInst, hCursor = LoadCursorW(0, 32649), lpszClassName = cls };
            RegisterClassExW(&wc);
            _hwnd = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, cls, cls, WS_POPUP, x0, y0, _w, _h, 0, 0, hInst, 0);
        }
        POINT dst = new() { x = x0, y = y0 }, src = default;
        SIZE size = new() { cx = _w, cy = _h };
        BLENDFUNCTION bf = new() { SourceConstantAlpha = 255, AlphaFormat = 1 };
        UpdateLayeredWindow(_hwnd, screen, &dst, &size, _mem, &src, 0, &bf, 2);
        ShowWindow(_hwnd, 8);
        ReleaseDC(0, screen);
        _until = Environment.TickCount64 + ttlMs;
    }

    /// <summary>Botón redondeado azul claro con borde, dentro del bocadillo (que ya es opaco ahí).</summary>
    private void PaintButton(RECT b, double scale)
    {
        double r = 9 * scale, bd = 1.6 * scale;
        double cx = (b.left + b.right) / 2.0, cy = (b.top + b.bottom) / 2.0, hx = (b.right - b.left) / 2.0, hy = (b.bottom - b.top) / 2.0;
        for (int y = Math.Max(0, b.top - 1); y < Math.Min(_h, b.bottom + 1); y++)
            for (int x = Math.Max(0, b.left - 1); x < Math.Min(_w, b.right + 1); x++)
            {
                int inF = 0, inE = 0;
                for (int sy = 0; sy < SS; sy++)
                    for (int sx = 0; sx < SS; sx++)
                    {
                        double qx = Math.Abs(x + (sx + .5) / SS - cx) - (hx - r), qy = Math.Abs(y + (sy + .5) / SS - cy) - (hy - r);
                        double d = Math.Min(Math.Max(qx, qy), 0) + Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0)) - r;
                        if (d <= 0) inF++;
                        if (d <= 0 && d > -bd) inE++;
                    }
                if (inF == 0) continue;
                byte* p = _bits + (y * _w + x) * 4;
                double cov = inF / (double)(SS * SS), eShare = inE / (double)inF;
                // colores (B, G, R): relleno azul claro, borde azul oscuro
                double[] f = [255, 232, 214], e = [160, 100, 50];
                for (int c = 0; c < 3; c++)
                    p[c] = (byte)(p[c] * (1 - cov) + (f[c] * (1 - eShare) + e[c] * eShare) * cov);
            }
    }

    /// <summary>Distancia con signo a la forma (negativa dentro): rectángulo redondeado más un triángulo de cola.</summary>
    private static double Dist(double px, double py, int w, int bodyH, double r, double tx0, double tx1, double tipX, double tipY, double bw)
    {
        // rectángulo redondeado, con 1 px de margen para el borde
        double hx = w / 2.0 - 1, hy = bodyH / 2.0 - 1, cx = w / 2.0, cy = bodyH / 2.0;
        double qx = Math.Abs(px - cx) - (hx - r), qy = Math.Abs(py - cy) - (hy - r);
        double d = Math.Min(Math.Max(qx, qy), 0) + Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0)) - r;
        // triángulo (tx0,bodyH-bw) (tx1,bodyH-bw) (tipX,tipY)
        double y0 = bodyH - bw * 2;
        if (py >= y0 && py <= tipY)
        {
            double f = (py - y0) / (tipY - y0);
            double l = tx0 + (tipX - tx0) * f, rr = tx1 + (tipX - tx1) * f;
            double dt = Math.Min(px - l, rr - px);        // positivo dentro
            if (dt > 0) d = dt > bw && py < bodyH ? -2 * bw : Math.Min(d, -dt);
        }
        return d;
    }

    public void Tick()
    {
        if (_hwnd == 0 || _until > Environment.TickCount64) return;
        bool had = _buttons.Count > 0;
        Hide();
        if (had) Dismissed?.Invoke();
    }

    public void Hide()
    {
        if (_hwnd != 0) { DestroyWindow(_hwnd); _hwnd = 0; }
        if (_dib != 0) { DeleteObject(_dib); _dib = 0; }
        if (_mem != 0) { DeleteDC(_mem); _mem = 0; }
        _bits = null;
    }

    public void Dispose() => Hide();

    private nint Handle(nint h, uint msg, nint w, nint l)
    {
        switch (msg)
        {
            case WM_NCHITTEST: return 1;                       // HTCLIENT
            case WM_LBUTTONUP:
                if (_buttons.Count == 0) { Hide(); Clicked?.Invoke(); return 0; }
                int mx = (short)(l & 0xFFFF), my = (short)((l >> 16) & 0xFFFF);
                for (int i = 0; i < _buttons.Count; i++)
                {
                    var b = _buttons[i];
                    if (mx >= b.left && mx < b.right && my >= b.top && my < b.bottom) { Hide(); Chosen?.Invoke(i); return 0; }
                }
                return 0;
            case WM_RBUTTONUP: bool had = _buttons.Count > 0; Hide(); if (had) Dismissed?.Invoke(); return 0;
            case WM_MOUSEACTIVATE: return 3;                   // MA_NOACTIVATE
        }
        return DefWindowProcW(h, msg, w, l);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static nint WndProc(nint h, uint msg, nint w, nint l) =>
        s_current is { } b ? b.Handle(h, msg, w, l) : DefWindowProcW(h, msg, w, l);

    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    private const uint WM_NCHITTEST = 0x84, WM_LBUTTONUP = 0x202, WM_RBUTTONUP = 0x205, WM_MOUSEACTIVATE = 0x21;
    private const uint DT_CENTER = 0x1, DT_VCENTER = 0x4, DT_SINGLELINE = 0x20, DT_WORDBREAK = 0x10, DT_CALCRECT = 0x400, DT_NOPREFIX = 0x800;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }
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
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint inst, nint id);
    [DllImport("user32.dll")] private static extern nint GetDC(nint h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint h, nint dc);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint h, nint dst, POINT* pdst, SIZE* size, nint src, POINT* psrc, uint key, BLENDFUNCTION* bf, uint flags);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint p1, RECT* p2, uint flags);
    [DllImport("user32.dll")] private static extern int DrawTextW(nint dc, char* text, int n, RECT* r, uint fmt);
    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(nint name);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, BITMAPINFOHEADER* bi, uint usage, nint* bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32.dll")] private static extern nint CreateFontW(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, char* face);
}
