using System.Threading;
using Kright.Native;

namespace Kright.Services;

/// <summary>Replaces text by simulating keystrokes (SendInput), for fields that
/// reject UIA writes — consoles (cmd, PowerShell, Windows Terminal), etc. Sends
/// N backspaces then types the correction as Unicode input. Injected events are
/// tagged via dwExtraInfo so the keyboard hook can ignore Kright's own input.</summary>
public static class KeystrokeReplacer
{
    /// <param name="target">The foreground window the text was read from. Keystrokes
    /// go to whatever has focus, so nothing is sent once that window is no longer
    /// in front. Pass the HWND captured BEFORE the field was read.</param>
    public static void ReplaceLastWord(int originalLength, string replacement, IntPtr target)
    {
        if (originalLength <= 0 || target == IntPtr.Zero) return;
        if (NativeMethods.GetForegroundWindow() != target) return;

        // The hotkey that triggered us may still be held; Ctrl+Alt+Backspace is not
        // "delete one character". Wait for the modifiers to be released, and give up
        // (rather than send chords) if they never are.
        if (!WaitForModifiersReleased(TimeSpan.FromMilliseconds(1000))) return;
        if (NativeMethods.GetForegroundWindow() != target) return;

        for (int i = 0; i < originalLength; i++)
        {
            // Re-check every few keys: the user may Alt-Tab away mid-replace.
            if (i % 4 == 0 && NativeMethods.GetForegroundWindow() != target) return;
            SendKey(NativeMethods.VK_BACK, '\0', keyUp: false);
            SendKey(NativeMethods.VK_BACK, '\0', keyUp: true);
            Thread.Sleep(6);
        }
        Thread.Sleep(10);
        // The replacement goes out as ONE SendInput call right after the final
        // check, so it can't be split by a focus change half-way through.
        if (NativeMethods.GetForegroundWindow() != target) return;
        var inputs = new NativeMethods.INPUT[replacement.Length * 2];
        for (int i = 0; i < replacement.Length; i++)
        {
            inputs[i * 2] = MakeInput(0, replacement[i], keyUp: false, unicode: true);
            inputs[i * 2 + 1] = MakeInput(0, replacement[i], keyUp: true, unicode: true);
        }
        if (inputs.Length > 0)
            NativeMethods.SendInput((uint)inputs.Length, inputs,
                System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.INPUT>());
    }

    /// <returns>true once every modifier is up; false if one is still held at the timeout.</returns>
    private static bool WaitForModifiersReleased(TimeSpan timeout)
    {
        int[] mods = { NativeMethods.VK_CONTROL, NativeMethods.VK_MENU, NativeMethods.VK_SHIFT,
                       NativeMethods.VK_LWIN, NativeMethods.VK_RWIN };
        bool AnyDown() => mods.Any(m => (NativeMethods.GetAsyncKeyState(m) & 0x8000) != 0);
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until && AnyDown()) Thread.Sleep(10);
        return !AnyDown();
    }

    private static void SendKey(ushort vk, char ch, bool keyUp, bool unicode = false)
    {
        var input = MakeInput(vk, ch, keyUp, unicode);
        NativeMethods.SendInput(1, new[] { input }, System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private static NativeMethods.INPUT MakeInput(ushort vk, char ch, bool keyUp, bool unicode) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        u = new NativeMethods.InputUnion
        {
            ki = new NativeMethods.KEYBDINPUT
            {
                wVk = unicode ? (ushort)0 : vk,
                wScan = unicode ? ch : (ushort)0,
                dwFlags = (unicode ? NativeMethods.KEYEVENTF_UNICODE : 0)
                          | (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0),
                time = 0,
                dwExtraInfo = NativeMethods.KRIGHT_MARKER,
            }
        }
    };
}
