using System.Runtime.Versioning;
using static Remotely.Desktop.Native.Windows.User32;

namespace Remotely.Desktop.Native.Windows;

/// <summary>
/// Works out the values that a physical keyboard would send.  Most apps only look at the
/// virtual key, but remote desktop clients forward the scan code and extended flag to the
/// other computer, so those need to be right too.
/// </summary>
[SupportedOSPlatform("windows")]
public static class KeyMapper
{
    // Prevents ToUnicodeEx from changing the keyboard's state (e.g. pending dead keys).
    private const uint DoNotChangeKeyboardState = 1 << 2;

    /// <summary>
    /// Gets the keyboard layout of the window that will receive the input.
    /// </summary>
    public static nint GetForegroundLayout()
    {
        var threadId = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var layout = GetKeyboardLayout(threadId);
        // Some windows, such as consoles, don't report a layout.
        return layout != 0 ? layout : GetKeyboardLayout(0);
    }

    public static ushort GetScanCode(VirtualKey key, nint layout)
    {
        return key switch
        {
            // Windows returns the codes for Alt+PrintScreen and Ctrl+NumLock for these.
            VirtualKey.SNAPSHOT => 0x37,
            VirtualKey.PAUSE => 0x45,
            // The high byte is the extended prefix, which gets sent as a flag instead.
            _ => (ushort)(MapVirtualKeyEx((uint)key, VkMapType.MAPVK_VK_TO_VSC_EX, layout) & 0xFF)
        };
    }

    /// <summary>
    /// Whether the key has the extended prefix on a physical keyboard.  This isn't the case
    /// for the left Shift, Ctrl, and Alt keys, or for the main Enter key.
    /// </summary>
    public static bool IsExtendedKey(VirtualKey key)
    {
        return key is
            VirtualKey.RCONTROL or
            VirtualKey.RMENU or
            VirtualKey.LWIN or
            VirtualKey.RWIN or
            VirtualKey.APPS or
            VirtualKey.INSERT or
            VirtualKey.DELETE or
            VirtualKey.HOME or
            VirtualKey.END or
            VirtualKey.PRIOR or
            VirtualKey.NEXT or
            VirtualKey.LEFT or
            VirtualKey.RIGHT or
            VirtualKey.UP or
            VirtualKey.DOWN or
            VirtualKey.NUMLOCK or
            VirtualKey.CANCEL or
            VirtualKey.DIVIDE or
            VirtualKey.SNAPSHOT;
    }

    /// <summary>
    /// Gets the key that has the character on it, whether or not Shift is needed to type it.
    /// </summary>
    public static bool TryGetKey(char character, nint layout, out VirtualKey key)
    {
        var result = VkKeyScanEx(character, layout);
        // The high byte says which modifiers are needed.  It isn't part of the key.
        key = (VirtualKey)(result & 0xFF);
        return result != -1;
    }

    /// <summary>
    /// Gets the key press that types the character.  Fails if it can't be
    /// typed by pressing one key, with or without Shift.
    /// </summary>
    public static bool TryGetKeystroke(
        char character,
        nint layout,
        bool isCapsLockOn,
        out VirtualKey key,
        out bool needsShift)
    {
        needsShift = false;

        if (!TryGetKey(character, layout, out key))
        {
            return false;
        }

        if (Types(key, false, isCapsLockOn, layout, character))
        {
            return true;
        }

        needsShift = Types(key, true, isCapsLockOn, layout, character);
        return needsShift;
    }

    private static bool Types(VirtualKey key, bool shift, bool capsLock, nint layout, char character)
    {
        var keyState = new byte[256];
        keyState[(int)VirtualKey.SHIFT] = (byte)(shift ? 0x80 : 0);
        keyState[(int)VirtualKey.CAPITAL] = (byte)(capsLock ? 1 : 0);

        var buffer = new char[8];
        var count = ToUnicodeEx(
            (uint)key,
            GetScanCode(key, layout),
            keyState,
            buffer,
            buffer.Length,
            DoNotChangeKeyboardState,
            layout);

        // Dead keys, such as accents that wait for another letter, return -1.
        return count == 1 && buffer[0] == character;
    }
}
