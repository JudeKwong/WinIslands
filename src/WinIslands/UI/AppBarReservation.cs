using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace WinIslands.UI;

/// <summary>
/// 把窗口注册为 Windows AppBar（SHAppBarMessage），让最大化窗口避开它：
/// 顶部菜单栏（ABE_TOP）或底部 Dock（ABE_BOTTOM）。参考 MacDock 的 AppBar 用法（MIT）；
/// 注册失败（低完整性/被占用）时静默降级为普通置顶浮条。
/// </summary>
internal sealed class AppBarReservation : IDisposable
{
    public const uint EdgeTop = 1;
    public const uint EdgeBottom = 3;

    private const uint ABM_NEW = 0x00000000;
    private const uint ABM_REMOVE = 0x00000001;
    private const uint ABM_QUERYPOS = 0x00000002;
    private const uint ABM_SETPOS = 0x00000003;
    private const uint CallbackMessage = 0x0400 + 0x9B;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    private IntPtr _hwnd;
    private bool _registered;
    private bool _hasReserved;
    private uint _edge = EdgeTop;
    private RECT _last;

    public bool IsRegistered => _registered;

    public void Attach(IntPtr hwnd, uint edge = EdgeTop)
    {
        if (hwnd == IntPtr.Zero) return;
        if (_registered && _hwnd == hwnd && _edge == edge) return;
        if (_registered) Release();
        _hwnd = hwnd;
        _edge = edge;
        var data = Create(hwnd);
        try { _registered = SHAppBarMessage(ABM_NEW, ref data) != UIntPtr.Zero; }
        catch { _registered = false; }
        _hasReserved = false;
    }

    /// <summary>顶部菜单栏：把条固定在 (left, top) 起、宽 width 高 height 的物理像素矩形。</summary>
    public void Reserve(int leftPx, int topPx, int widthPx, int heightPx)
        => ReserveBand(leftPx, topPx, topPx + heightPx, widthPx, heightPx, EdgeTop);

    /// <summary>底部 Dock：在 workAreaBottomPx 之上预留 heightPx 的底边带。</summary>
    public void ReserveBottom(int leftPx, int workAreaBottomPx, int widthPx, int heightPx)
        => ReserveBand(leftPx, workAreaBottomPx - heightPx, workAreaBottomPx, widthPx, heightPx, EdgeBottom);

    private void ReserveBand(int leftPx, int proposedTop, int proposedBottom, int widthPx, int heightPx, uint edge)
    {
        if (!_registered || widthPx <= 0 || heightPx <= 0) return;
        if (_edge != edge)
        {
            Attach(_hwnd, edge);
            if (!_registered) return;
        }
        if (_hasReserved && _last.Left == leftPx && _last.Top == proposedTop
            && _last.Right == leftPx + widthPx && _last.Bottom == proposedBottom)
            return;

        var data = Create(_hwnd);
        data.uEdge = edge;
        data.rc = new RECT { Left = leftPx, Top = proposedTop, Right = leftPx + widthPx, Bottom = proposedBottom };
        try
        {
            SHAppBarMessage(ABM_QUERYPOS, ref data);
            if (edge == EdgeBottom) data.rc.Top = data.rc.Bottom - heightPx;
            else data.rc.Bottom = data.rc.Top + heightPx;
            SHAppBarMessage(ABM_SETPOS, ref data);
            _last = data.rc;
            _hasReserved = true;
        }
        catch { /* 保持普通浮条 */ }
    }

    public void Release()
    {
        if (_registered && _hwnd != IntPtr.Zero)
        {
            var data = Create(_hwnd);
            try { SHAppBarMessage(ABM_REMOVE, ref data); } catch { }
        }
        _registered = false;
        _hasReserved = false;
        _hwnd = IntPtr.Zero;
    }

    private static APPBARDATA Create(IntPtr hwnd) => new()
    {
        cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
        hWnd = hwnd,
        uCallbackMessage = CallbackMessage,
    };

    public void Dispose() => Release();
}
