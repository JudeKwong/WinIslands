using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using WinIslands.Services;

namespace WinIslands.Mac.Services;

/// <summary>
/// System-wide hotkeys via Carbon's RegisterEventHotKey (available on every macOS
/// including Big Sur; no accessibility permission needed). Registration is
/// best-effort: a conflicting combo is logged and skipped, never fatal.
/// </summary>
public sealed class MacGlobalHotkeys : IDisposable
{
    private const int NoErr = 0;
    private const uint CmdKey = 0x0100;
    private const uint ShiftKey = 0x0200;
    private const uint OptionKey = 0x0800;
    private const uint ControlKey = 0x1000;
    private const uint EventClassKeyboard = 0x6B657962; // 'keyb'
    private const int EventHotKeyPressed = 5;
    private const uint ParamDirectObject = 0x2D2D2D2D; // '----'
    private const uint TypeEventHotKeyID = 0x686B6964;  // 'hkid'
    private const uint Signature = 0x5749736C;          // 'WIsl'

    [StructLayout(LayoutKind.Sequential)]
    private struct EventHotKeyID
    {
        public uint Signature;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTypeSpec
    {
        public int EventClass;
        public int EventKind;
    }

    private delegate int EventHandlerProc(IntPtr callRef, IntPtr eventRef, IntPtr userData);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    private static extern IntPtr GetApplicationEventTarget();

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    private static extern int InstallEventHandler(IntPtr target, EventHandlerProc handler, uint numTypes,
        EventTypeSpec[] types, IntPtr userData, out IntPtr handlerRef);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    private static extern int RegisterEventHotKey(uint keyCode, uint modifiers, EventHotKeyID hotKeyId,
        IntPtr target, uint options, out IntPtr hotKeyRef);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    private static extern int UnregisterEventHotKey(IntPtr hotKeyRef);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    private static extern int GetEventParameter(IntPtr inEvent, uint inName, uint inType, IntPtr outActualType,
        uint inBufferSize, out uint outActualSize, ref EventHotKeyID outData);

    private readonly Action _toggleVisible, _playPause, _next, _previous, _expand, _launcher;
    private readonly Dictionary<uint, Action> _actions = new();
    private readonly List<IntPtr> _refs = new();
    private EventHandlerProc? _handler; // keep the delegate rooted for the native callback
    private IntPtr _handlerRef;
    private bool _installed;
    private bool _disposed;

    public MacGlobalHotkeys(Action toggleVisible, Action playPause, Action next, Action previous, Action expand, Action launcher)
    {
        _toggleVisible = toggleVisible;
        _playPause = playPause;
        _next = next;
        _previous = previous;
        _expand = expand;
        _launcher = launcher;
    }

    /// <summary>Re-register every hotkey from settings (safe to call repeatedly).</summary>
    public void Apply(AppSettings settings)
    {
        if (_disposed || !OperatingSystem.IsMacOS()) return;
        UnregisterAll();
        if (!settings.GlobalHotkeysEnabled) return;
        if (!EnsureHandler()) return;

        Register(settings.HotkeyToggleVisible, _toggleVisible);
        Register(settings.HotkeyPlayPause, _playPause);
        Register(settings.HotkeyNext, _next);
        Register(settings.HotkeyPrev, _previous);
        Register(settings.HotkeyExpand, _expand);
        if (settings.QuickLauncherEnabled) Register(settings.HotkeyLauncher, _launcher);
    }

    private bool EnsureHandler()
    {
        if (_installed) return true;
        try
        {
            _handler = OnCarbonEvent;
            var types = new[] { new EventTypeSpec { EventClass = (int)EventClassKeyboard, EventKind = EventHotKeyPressed } };
            var status = InstallEventHandler(GetApplicationEventTarget(), _handler, 1, types, IntPtr.Zero, out _handlerRef);
            if (status != NoErr)
            {
                AppLogger.Warn($"Global hotkeys unavailable: InstallEventHandler returned {status}");
                return false;
            }
            _installed = true;
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Global hotkeys unavailable: {ex.Message}");
            return false;
        }
    }

    private void Register(string? text, Action action)
    {
        var parsed = HotkeyDefinition.Parse(text);
        if (parsed is null) return;

        var id = (uint)_actions.Count + 1;
        var mods = ToCarbonModifiers(parsed.Modifiers);
        var hotKeyId = new EventHotKeyID { Signature = Signature, Id = id };
        try
        {
            var status = RegisterEventHotKey(parsed.KeyCode, mods, hotKeyId,
                GetApplicationEventTarget(), 0, out var hotKeyRef);
            if (status != NoErr)
            {
                AppLogger.Warn($"Hotkey '{text}' rejected (status {status}); pick another combination.");
                return;
            }
            _refs.Add(hotKeyRef);
            _actions[id] = action;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Hotkey '{text}' failed: {ex.Message}");
        }
    }

    private static uint ToCarbonModifiers(HotkeyModifiers modifiers)
    {
        uint mask = 0;
        if (modifiers.HasFlag(HotkeyModifiers.Command)) mask |= CmdKey;
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) mask |= ShiftKey;
        if (modifiers.HasFlag(HotkeyModifiers.Option)) mask |= OptionKey;
        if (modifiers.HasFlag(HotkeyModifiers.Control)) mask |= ControlKey;
        return mask;
    }

    private int OnCarbonEvent(IntPtr callRef, IntPtr eventRef, IntPtr userData)
    {
        try
        {
            var id = new EventHotKeyID();
            var status = GetEventParameter(eventRef, ParamDirectObject, TypeEventHotKeyID, IntPtr.Zero,
                (uint)Marshal.SizeOf<EventHotKeyID>(), out _, ref id);
            if (status == NoErr && _actions.TryGetValue(id.Id, out var action))
            {
                Dispatcher.UIThread.Post(action);
                return NoErr;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Hotkey dispatch failed: {ex.Message}");
        }
        return NoErr;
    }

    private void UnregisterAll()
    {
        foreach (var reference in _refs)
        {
            try { UnregisterEventHotKey(reference); } catch { /* ignore */ }
        }
        _refs.Clear();
        _actions.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (OperatingSystem.IsMacOS()) UnregisterAll();
        _handler = null;
    }
}
