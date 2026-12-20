using System.Runtime.InteropServices;
using System.Text;

namespace AirDictate.Core;

internal sealed class TextInjector : ITextInjector
{
    private const int ClipboardMaxRetries = 5;
    private const int ClipboardRetryDelayMs = 25;
    private const int PostPasteDelayMs = 150;

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_V = 0x56;

    public string CaptureForegroundWindowTitle()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return string.Empty;
        }

        int length = GetWindowTextLength(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(length + 1);
        _ = GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    public async Task InjectTextAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        string? previousClipboardText = null;
        bool hadPreviousText = false;

        await RunOnStaThreadAsync(() =>
        {
            (hadPreviousText, previousClipboardText) = TryGetClipboardText();
            TrySetClipboardText(text);
        }, ct).ConfigureAwait(false);

        ct.ThrowIfCancellationRequested();

        SendCtrlV();

        await Task.Delay(PostPasteDelayMs, ct).ConfigureAwait(false);

        await RunOnStaThreadAsync(() =>
        {
            if (hadPreviousText && previousClipboardText is not null)
            {
                TrySetClipboardText(previousClipboardText);
            }
            else if (!hadPreviousText)
            {
                TryClearClipboard();
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static (bool HasText, string? Text) TryGetClipboardText()
    {
        for (int attempt = 0; attempt < ClipboardMaxRetries; attempt++)
        {
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                {
                    return (true, System.Windows.Clipboard.GetText());
                }
                return (false, null);
            }
            catch (COMException)
            {
                Thread.Sleep(ClipboardRetryDelayMs * (attempt + 1));
            }
        }
        return (false, null);
    }

    private static void TrySetClipboardText(string text)
    {
        for (int attempt = 0; attempt < ClipboardMaxRetries; attempt++)
        {
            try
            {
                System.Windows.Clipboard.SetText(text);
                return;
            }
            catch (COMException)
            {
                Thread.Sleep(ClipboardRetryDelayMs * (attempt + 1));
            }
        }
    }

    private static void TryClearClipboard()
    {
        for (int attempt = 0; attempt < ClipboardMaxRetries; attempt++)
        {
            try
            {
                System.Windows.Clipboard.Clear();
                return;
            }
            catch (COMException)
            {
                Thread.Sleep(ClipboardRetryDelayMs * (attempt + 1));
            }
        }
    }

    private static Task RunOnStaThreadAsync(Action action, CancellationToken ct)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.HasShutdownStarted)
        {
            return dispatcher.InvokeAsync(action, System.Windows.Threading.DispatcherPriority.Send, ct).Task;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                if (ct.IsCancellationRequested)
                {
                    tcs.TrySetCanceled(ct);
                    return;
                }
                action();
                tcs.TrySetResult();
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return tcs.Task;
    }

    private static void SendCtrlV()
    {
        var inputs = new INPUT[]
        {
            CreateKeyInput(VK_CONTROL, 0),
            CreateKeyInput(VK_V, 0),
            CreateKeyInput(VK_V, KEYEVENTF_KEYUP),
            CreateKeyInput(VK_CONTROL, KEYEVENTF_KEYUP)
        };

        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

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
                dwExtraInfo = IntPtr.Zero
            }
        }
    };

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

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
