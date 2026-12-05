using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Microsoft.Win32;

namespace WinIslands.UI;

/// <summary>
/// Windows visual effects for the island window:
///  * Acrylic / blur-behind via SetWindowCompositionAttribute (Win10 + Win11)
///  * Immersive dark mode via DwmSetWindowAttribute
///  * True rounded window region via SetWindowRgn so the blur follows the capsule shape
/// </summary>
public static class WindowEffects
{
    // ── SetWindowCompositionAttribute (undocumented, works on Win10/11) ──
    private const int WCA_ACCENT_POLICY = 19;
    private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;
    private const int ACCENT_ENABLE_BLURBEHIND = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor; // 0xAABBGGRR
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    // ── DWM ──
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWCP_DONOTROUND = 1;
    private const int DWMWCP_ROUND = 2;
    // DWMWA_COLOR_NONE: tells DWM not to paint the 1 px window frame at all.
    private const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);
    private const int DWMSBT_TRANSIENTWINDOW = 3; // acrylic: blurs windows behind, not just the wallpaper

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    // ── Region (CreateRoundRectRgn lives in gdi32.dll on modern Windows) ──
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr hRgn, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    /// <summary>Apply acrylic blur-behind with a tint color.</summary>
    public static bool ApplyAcrylic(IntPtr hwnd, Color tint, double opacity)
    {
        try
        {
            // GradientColor format: 0xAABBGGRR (alpha first)
            var alpha = (int)(Math.Clamp(opacity, 0, 1) * 255);
            var argb = (alpha << 24)
                       | (tint.B << 16)
                       | (tint.G << 8)
                       | tint.R;

            var accent = new AccentPolicy
            {
                AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
                AccentFlags = 2,
                GradientColor = argb,
            };
            var data = new WindowCompositionAttributeData
            {
                Attribute = WCA_ACCENT_POLICY,
                Data = Marshal.AllocHGlobal(Marshal.SizeOf<AccentPolicy>()),
                SizeOfData = Marshal.SizeOf<AccentPolicy>(),
            };
            try
            {
                Marshal.StructureToPtr(accent, data.Data, false);
                return SetWindowCompositionAttribute(hwnd, ref data) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(data.Data);
            }
        }
        catch (Exception ex)
        {
            Services.AppLogger.Warn($"ApplyAcrylic failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Native frosted backdrop for the tool windows (settings, plugins, market...).
    ///
    /// Windows 11 22H2+ can hand the whole job to DWM: the window remains an
    /// ordinary hardware-composited HWND, DWM blurs whatever is behind it on the
    /// GPU at monitor refresh, and WPF keeps hardware acceleration. No desktop
    /// capture, snapshot texture, or custom shader is involved.
    ///
    /// Returns false when the OS cannot provide the material; callers then try
    /// the Windows 10 blur-behind fallback, and finally keep an opaque theme
    /// surface so the system wallpaper is never exposed.
    /// </summary>
    public static bool TryEnableSystemBackdrop(Window window)
    {
        if (window is null) return false;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)) return false;

        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return false;

            // The whole client area becomes "glass": DWM composites the frozen
            // material behind the WPF content instead of us painting a bitmap.
            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            if (DwmExtendFrameIntoClientArea(hwnd, ref margins) != 0) return false;

            var backdrop = DWMSBT_TRANSIENTWINDOW;
            if (DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int)) != 0)
                return false;

            var corner = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
            return true;
        }
        catch (Exception ex)
        {
            Services.AppLogger.Warn($"TryEnableSystemBackdrop failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Ask DWM for the native rounded silhouette independently of the backdrop
    /// type. Matching the native corner avoids a square wedge between the custom
    /// window region and the DWM-composited surface.
    /// </summary>
    public static bool TryEnableRoundedCorners(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;

        try
        {
            var corner = DWMWCP_ROUND;
            return DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Remove the 1 px DWM frame stroke. Even a borderless window gets a default
    /// light frame line from DWM on Windows 11; drawn on top of the frosted
    /// surface it reads as a glowing halo around the silhouette.
    /// </summary>
    public static bool SuppressDwmBorder(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;

        try
        {
            var color = DWMWA_COLOR_NONE;
            return DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref color, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Disable DWM's own rounded-corner arc. Tool windows already clip themselves
    /// with a larger custom region; letting DWM round again would draw its stroke
    /// on a different curve than the visible glass edge.
    /// </summary>
    public static bool SuppressDwmRounding(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;

        try
        {
            var corner = DWMWCP_DONOTROUND;
            return DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void ApplyDarkMode(IntPtr hwnd, bool dark)
    {
        try
        {
            var value = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
        }
        catch (Exception ex)
        {
            Services.AppLogger.Warn($"ApplyDarkMode failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Clip the window to a rounded rectangle at (x,y) with the given size so the
    /// acrylic blur and hit-testing follow the island card exactly.
    /// </summary>
    public static void SetRoundedRegion(IntPtr hwnd, int x, int y, int width, int height, int radius)
    {
        try
        {
            var diameter = Math.Max(1, radius * 2);
            // CreateRoundRectRgn takes the ellipse WIDTH/HEIGHT, so twice the
            // corner radius is required for the visible radius to match radius.
            var hrgn = CreateRoundRectRgn(x, y, x + width + 1, y + height + 1, diameter, diameter);
            if (hrgn == IntPtr.Zero) return;
            if (SetWindowRgn(hwnd, hrgn, true) == 0)
                DeleteObject(hrgn); // only delete when the system did not take ownership
        }
        catch (Exception ex)
        {
            Services.AppLogger.Warn($"SetRoundedRegion failed: {ex.Message}");
        }
    }

    /// <summary>Remove a window region (maximized state, or switching to DWM corners).</summary>
    public static void ClearWindowRegion(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try { SetWindowRgn(hwnd, IntPtr.Zero, true); } catch { }
    }
}

/// <summary>Reads the current Windows light/dark app theme.</summary>
public static class ThemeHelper
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Parse a #RRGGBB / #AARRGGBB hex string into a Color.</summary>
    public static Color ParseColor(string hex, Color fallback)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            var h = hex.Trim().TrimStart('#');
            if (h.Length == 6)
                return Color.FromRgb(
                    Convert.ToByte(h[..2], 16),
                    Convert.ToByte(h[2..4], 16),
                    Convert.ToByte(h[4..6], 16));
            if (h.Length == 8)
                return Color.FromArgb(
                    Convert.ToByte(h[..2], 16),
                    Convert.ToByte(h[2..4], 16),
                    Convert.ToByte(h[4..6], 16),
                    Convert.ToByte(h[6..8], 16));
        }
        catch { /* fall through */ }

        return fallback;
    }
}



