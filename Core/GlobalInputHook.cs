using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AirDictate.Core;

internal sealed class GlobalInputHook : IInputHook
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;

    private const int XBUTTON1 = 0x0001;
    private const int XBUTTON2 = 0x0002;

    private const int VK_ESCAPE = 0x1B;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12; // Alt
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int VK_LSHIFT = 0xA0;
    private const int VK_RSHIFT = 0xA1;
    private const int VK_LCONTROL = 0xA2;
    private const int VK_RCONTROL = 0xA3;
    private const int VK_LMENU = 0xA4;
    private const int VK_RMENU = 0xA5;

    private const int VK_F13 = 0x7C;
    private const int VK_F24 = 0x87;

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_XDOWN = 0x0080;
    private const uint MOUSEEVENTF_XUP = 0x0100;

    private static readonly IntPtr ReplayedEventTag = new(0x41444943); // "ADIC"

    private readonly LowLevelHookProc _keyboardProc;
    private readonly LowLevelHookProc _mouseProc;
    private readonly object _replaySync = new();

    private IntPtr _keyboardHookId = IntPtr.Zero;
    private IntPtr _mouseHookId = IntPtr.Zero;

    private bool _isTriggerDown;
    private TriggerBinding? _lastSuppressedTrigger;
    private Action<TriggerBinding>? _captureCallback;

    public TriggerBinding Trigger { get; set; } = new();
    public bool SuppressTriggerKey { get; set; } = true;
    public bool IsRecordingActive { get; set; }
    public bool IsPaused { get; set; }

    public event Action? TriggerPressed;
    public event Action? TriggerReleased;
    public event Action? CancelPressed;

    public GlobalInputHook()
    {
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
    }

    public void Install()
    {
        if (_keyboardHookId != IntPtr.Zero && _mouseHookId != IntPtr.Zero)
        {
            return;
        }

        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr moduleHandle = curModule is not null
            ? GetModuleHandle(curModule.ModuleName)
            : IntPtr.Zero;

        if (_keyboardHookId == IntPtr.Zero)
        {
            _keyboardHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
        }

        if (_mouseHookId == IntPtr.Zero)
        {
            _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
        }
    }

    public void BeginCapture(Action<TriggerBinding> onCaptured)
    {
        ArgumentNullException.ThrowIfNull(onCaptured);
        _captureCallback = onCaptured;
    }

    public void CancelCapture()
    {
        _captureCallback = null;
    }

    public void ReplayLastSuppressedTrigger()
    {
        TriggerBinding? binding;
        lock (_replaySync)
        {
            binding = _lastSuppressedTrigger;
            _lastSuppressedTrigger = null;
        }

        if (binding is null)
        {
            return;
        }

        // Never call SendInput synchronously inside a low-level hook callback.
        Task.Run(() => SendReplayedTrigger(binding));
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            // NOTE: Intentionally do NOT filter LLKHF_INJECTED so Logitech G HUB / macro keys work.
            // Only bypass our own tagged replayed events to prevent feedback loops.
            var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if (hookStruct.dwExtraInfo == ReplayedEventTag)
            {
                return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
            }

            int vk = (int)hookStruct.vkCode;
            int msg = wParam.ToInt32();
            bool isKeyDown = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool isKeyUp = msg is WM_KEYUP or WM_SYSKEYUP;

            // Capture mode takes priority.
            var captureCallback = _captureCallback;
            if (captureCallback is not null && isKeyDown)
            {
                if (vk == VK_ESCAPE)
                {
                    _captureCallback = null;
                    return (IntPtr)1;
                }

                if (!IsModifierKey(vk))
                {
                    var binding = BuildKeyboardBinding(vk);
                    _captureCallback = null;
                    captureCallback.Invoke(binding);
                    return (IntPtr)1;
                }

                return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
            }

            if (IsPaused)
            {
                return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
            }

            // Escape cancels active recording.
            if (isKeyDown && vk == VK_ESCAPE && IsRecordingActive)
            {
                CancelPressed?.Invoke();
                return (IntPtr)1;
            }

            var trigger = Trigger;
            if (!trigger.IsMouseButton && vk == trigger.VirtualKeyCode)
            {
                if (isKeyDown)
                {
                    if (AreModifiersSatisfied(trigger))
                    {
                        bool suppress = ShouldSuppressKeyboard(trigger);

                        // Guard against OS key-repeat while holding the trigger key.
                        if (!_isTriggerDown)
                        {
                            _isTriggerDown = true;
                            lock (_replaySync)
                            {
                                _lastSuppressedTrigger = suppress ? trigger.Clone() : null;
                            }
                            TriggerPressed?.Invoke();
                        }

                        if (suppress)
                        {
                            return (IntPtr)1;
                        }
                    }
                }
                else if (isKeyUp)
                {
                    if (_isTriggerDown)
                    {
                        _isTriggerDown = false;
                        bool suppress = ShouldSuppressKeyboard(trigger);
                        TriggerReleased?.Invoke();

                        if (suppress)
                        {
                            return (IntPtr)1;
                        }
                    }
                }
            }
        }

        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            // NOTE: Intentionally do NOT filter LLMHF_INJECTED so remapped mouse buttons work.
            // Only bypass our own tagged replayed events to prevent feedback loops.
            int msg = wParam.ToInt32();
            var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            if (hookStruct.dwExtraInfo == ReplayedEventTag)
            {
                return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
            }

            int mouseButton = 0;
            bool isDown = false;
            bool isUp = false;

            if (msg is WM_XBUTTONDOWN or WM_XBUTTONUP)
            {
                int xBtn = (int)((hookStruct.mouseData >> 16) & 0xFFFF);
                mouseButton = xBtn == XBUTTON1 ? 1 : xBtn == XBUTTON2 ? 2 : 0;
                isDown = msg == WM_XBUTTONDOWN;
                isUp = msg == WM_XBUTTONUP;
            }
            else if (msg is WM_MBUTTONDOWN or WM_MBUTTONUP)
            {
                mouseButton = 3;
                isDown = msg == WM_MBUTTONDOWN;
                isUp = msg == WM_MBUTTONUP;
            }

            if (mouseButton != 0)
            {
                var captureCallback = _captureCallback;
                if (captureCallback is not null && isDown)
                {
                    var binding = BuildMouseBinding(mouseButton);
                    _captureCallback = null;
                    captureCallback.Invoke(binding);
                    return (IntPtr)1;
                }

                if (IsPaused)
                {
                    return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                }

                var trigger = Trigger;
                if (trigger.IsMouseButton && trigger.MouseButton == mouseButton)
                {
                    if (isDown && AreModifiersSatisfied(trigger))
                    {
                        bool suppress = ShouldSuppressMouse(trigger);

                        if (!_isTriggerDown)
                        {
                            _isTriggerDown = true;
                            lock (_replaySync)
                            {
                                _lastSuppressedTrigger = suppress ? trigger.Clone() : null;
                            }
                            TriggerPressed?.Invoke();
                        }

                        if (suppress)
                        {
                            return (IntPtr)1;
                        }
                    }
                    else if (isUp && _isTriggerDown)
                    {
                        _isTriggerDown = false;
                        bool suppress = ShouldSuppressMouse(trigger);
                        TriggerReleased?.Invoke();

                        if (suppress)
                        {
                            return (IntPtr)1;
                        }
                    }
                }
            }
        }

        return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
    }

    private static void SendReplayedTrigger(TriggerBinding binding)
    {
        INPUT[] inputs;

        if (binding.IsMouseButton)
        {
            uint downFlag;
            uint upFlag;
            uint mouseData;

            switch (binding.MouseButton)
            {
                case 1:
                    downFlag = MOUSEEVENTF_XDOWN;
                    upFlag = MOUSEEVENTF_XUP;
                    mouseData = XBUTTON1;
                    break;
                case 2:
                    downFlag = MOUSEEVENTF_XDOWN;
                    upFlag = MOUSEEVENTF_XUP;
                    mouseData = XBUTTON2;
                    break;
                case 3:
                    downFlag = MOUSEEVENTF_MIDDLEDOWN;
                    upFlag = MOUSEEVENTF_MIDDLEUP;
                    mouseData = 0;
                    break;
                default:
                    return;
            }

            inputs = new[]
            {
                CreateMouseInput(downFlag, mouseData),
                CreateMouseInput(upFlag, mouseData)
            };
        }
        else
        {
            ushort vk = (ushort)binding.VirtualKeyCode;
            inputs = new[]
            {
                CreateKeyInput(vk, 0),
                CreateKeyInput(vk, KEYEVENTF_KEYUP)
            };
        }

        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT CreateMouseInput(uint flags, uint mouseData) => new()
    {
        type = INPUT_MOUSE,
        U = new InputUnion
        {
            mi = new MOUSEINPUT
            {
                dx = 0,
                dy = 0,
                mouseData = mouseData,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = ReplayedEventTag
            }
        }
    };

    private static INPUT CreateKeyInput(ushort vk, uint flags) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                wScan = 0,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = ReplayedEventTag
            }
        }
    };

    private bool ShouldSuppressKeyboard(TriggerBinding trigger)
    {
        if (!SuppressTriggerKey)
        {
            return false;
        }

        bool isF13ToF24 = trigger.VirtualKeyCode is >= VK_F13 and <= VK_F24;
        bool hasModifiers = trigger.RequireCtrl || trigger.RequireAlt || trigger.RequireShift || trigger.RequireWin;
        return isF13ToF24 || hasModifiers;
    }

    private bool ShouldSuppressMouse(TriggerBinding trigger)
    {
        if (!SuppressTriggerKey)
        {
            return false;
        }

        bool isSideButton = trigger.MouseButton is 1 or 2;
        bool hasModifiers = trigger.RequireCtrl || trigger.RequireAlt || trigger.RequireShift || trigger.RequireWin;
        return isSideButton || hasModifiers;
    }

    private static bool AreModifiersSatisfied(TriggerBinding trigger)
    {
        if (trigger.RequireCtrl && !IsKeyPressed(VK_CONTROL) && !IsKeyPressed(VK_LCONTROL) && !IsKeyPressed(VK_RCONTROL))
            return false;
        if (trigger.RequireAlt && !IsKeyPressed(VK_MENU) && !IsKeyPressed(VK_LMENU) && !IsKeyPressed(VK_RMENU))
            return false;
        if (trigger.RequireShift && !IsKeyPressed(VK_SHIFT) && !IsKeyPressed(VK_LSHIFT) && !IsKeyPressed(VK_RSHIFT))
            return false;
        if (trigger.RequireWin && !IsKeyPressed(VK_LWIN) && !IsKeyPressed(VK_RWIN))
            return false;

        return true;
    }

    private static bool IsKeyPressed(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static bool IsModifierKey(int vk) => vk is
        VK_SHIFT or VK_LSHIFT or VK_RSHIFT or
        VK_CONTROL or VK_LCONTROL or VK_RCONTROL or
        VK_MENU or VK_LMENU or VK_RMENU or
        VK_LWIN or VK_RWIN;

    private static TriggerBinding BuildKeyboardBinding(int vk)
    {
        bool ctrl = IsKeyPressed(VK_CONTROL) || IsKeyPressed(VK_LCONTROL) || IsKeyPressed(VK_RCONTROL);
        bool alt = IsKeyPressed(VK_MENU) || IsKeyPressed(VK_LMENU) || IsKeyPressed(VK_RMENU);
        bool shift = IsKeyPressed(VK_SHIFT) || IsKeyPressed(VK_LSHIFT) || IsKeyPressed(VK_RSHIFT);
        bool win = IsKeyPressed(VK_LWIN) || IsKeyPressed(VK_RWIN);

        string keyName = FormatVirtualKeyName(vk);
        return new TriggerBinding
        {
            IsMouseButton = false,
            VirtualKeyCode = vk,
            MouseButton = 0,
            RequireCtrl = ctrl,
            RequireAlt = alt,
            RequireShift = shift,
            RequireWin = win,
            DisplayName = FormatDisplayName(ctrl, alt, shift, win, keyName)
        };
    }

    private static TriggerBinding BuildMouseBinding(int mouseButton)
    {
        bool ctrl = IsKeyPressed(VK_CONTROL) || IsKeyPressed(VK_LCONTROL) || IsKeyPressed(VK_RCONTROL);
        bool alt = IsKeyPressed(VK_MENU) || IsKeyPressed(VK_LMENU) || IsKeyPressed(VK_RMENU);
        bool shift = IsKeyPressed(VK_SHIFT) || IsKeyPressed(VK_LSHIFT) || IsKeyPressed(VK_RSHIFT);
        bool win = IsKeyPressed(VK_LWIN) || IsKeyPressed(VK_RWIN);

        string buttonName = mouseButton switch
        {
            1 => "Mouse 4",
            2 => "Mouse 5",
            3 => "Middle Click",
            _ => $"Mouse {mouseButton}"
        };

        return new TriggerBinding
        {
            IsMouseButton = true,
            VirtualKeyCode = 0,
            MouseButton = mouseButton,
            RequireCtrl = ctrl,
            RequireAlt = alt,
            RequireShift = shift,
            RequireWin = win,
            DisplayName = FormatDisplayName(ctrl, alt, shift, win, buttonName)
        };
    }

    private static string FormatDisplayName(bool ctrl, bool alt, bool shift, bool win, string keyOrButton)
    {
        var parts = new List<string>(5);
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        parts.Add(keyOrButton);
        return string.Join(" + ", parts);
    }

    public static string FormatVirtualKeyName(int vk)
    {
        if (vk is >= 0x70 and <= 0x87)
        {
            return $"F{vk - 0x6F}";
        }

        if (vk is >= 0x30 and <= 0x39)
        {
            return ((char)vk).ToString();
        }

        if (vk is >= 0x41 and <= 0x5A)
        {
            return ((char)vk).ToString();
        }

        return vk switch
        {
            0x20 => "Space",
            0x09 => "Tab",
            0x0D => "Enter",
            0x08 => "Backspace",
            0x2D => "Insert",
            0x2E => "Delete",
            0x24 => "Home",
            0x23 => "End",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x14 => "CapsLock",
            0x91 => "ScrollLock",
            0x13 => "Pause",
            0xC0 => "`",
            0xBD => "-",
            0xBB => "=",
            0xDB => "[",
            0xDD => "]",
            0xDC => "\\",
            0xBA => ";",
            0xDE => "'",
            0xBC => ",",
            0xBE => ".",
            0xBF => "/",
            _ => $"Key 0x{vk:X2}"
        };
    }

    public void Dispose()
    {
        if (_keyboardHookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHookId);
            _keyboardHookId = IntPtr.Zero;
        }

        if (_mouseHookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHookId);
            _mouseHookId = IntPtr.Zero;
        }
    }

    private delegate IntPtr LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelHookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT mi;
        [FieldOffset(0)]
        public KEYBDINPUT ki;
        [FieldOffset(0)]
        public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }
}
