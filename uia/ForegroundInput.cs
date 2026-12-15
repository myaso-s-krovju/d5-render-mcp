using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

internal static class ForegroundInput
{
    private const uint RootWindow = 2;
    private const uint Mouse = 0;
    private const uint Keyboard = 1;
    private const uint LeftDown = 0x0002;
    private const uint LeftUp = 0x0004;
    private const uint KeyUp = 0x0002;
    private const uint Unicode = 0x0004;

    public static void UsePhysicalCoordinates() => SetProcessDpiAwarenessContext(new nint(-4));

    public static bool IsForeground(nint handle) => GetAncestor(GetForegroundWindow(), RootWindow) == handle;

    public static void ClickScene(nint handle, AutomationElement label)
    {
        RequireForeground(handle);
        var walker = TreeWalker.RawViewWalker;
        var row = walker.GetParent(label);
        var labelBounds = label.Current.BoundingRectangle;
        if (row is null || label.Current.IsOffscreen || labelBounds.IsEmpty)
        {
            throw new InvalidOperationException("D5 did not expose a visible scene row.");
        }

        var rowBounds = row.Current.BoundingRectangle;
        Rect preview = Rect.Empty;
        for (var child = walker.GetFirstChild(row); child is not null; child = walker.GetNextSibling(child))
        {
            var candidate = child.Current.BoundingRectangle;
            if (!candidate.IsEmpty && candidate.Width >= 16 && candidate.Height >= 16 && candidate.Right <= labelBounds.Left
                && rowBounds.Contains(candidate) && (preview.IsEmpty || candidate.Width > preview.Width))
            {
                preview = candidate;
            }
        }
        if (preview.IsEmpty)
        {
            throw new InvalidOperationException("D5 did not expose the thumbnail beside the scene name.");
        }

        ClickBounds(handle, row, preview);
    }

    public static void ClickElement(nint handle, AutomationElement element)
    {
        var info = element.Current;
        if (info.IsOffscreen || !info.IsEnabled || info.BoundingRectangle.IsEmpty)
        {
            throw new InvalidOperationException("The target D5 control is disabled or offscreen.");
        }
        ClickBounds(handle, element, info.BoundingRectangle);
    }

    public static void ReplaceEdit(nint handle, AutomationElement edit, string value)
    {
        if (edit.Current.ControlType != ControlType.Edit)
        {
            throw new InvalidOperationException("D5 did not expose a text input for this value.");
        }
        ClickElement(handle, edit);
        if (!SpinWait.SpinUntil(() => edit.Equals(AutomationElement.FocusedElement), 900))
        {
            throw new InvalidOperationException("The D5 field did not receive focus. No text was entered.");
        }
        RequireForeground(handle);
        if (!edit.Equals(AutomationElement.FocusedElement))
        {
            throw new InvalidOperationException("D5 focus moved before the value could be entered.");
        }
        var keys = new List<Input> { Key(0x11), Key(0x41), Key(0x41, KeyUp), Key(0x11, KeyUp) };
        foreach (char character in value)
        {
            keys.Add(Key(0, Unicode, character));
            keys.Add(Key(0, Unicode | KeyUp, character));
        }
        keys.Add(Key(0x0D));
        keys.Add(Key(0x0D, KeyUp));
        Send(keys.ToArray());
    }

    private static Input Key(ushort virtualKey, uint flags = 0, ushort scan = 0) => new(Keyboard,
        new InputData { Keyboard = new KeyboardInput { VirtualKey = virtualKey, Scan = scan, Flags = flags } });

    private static void ClickBounds(nint handle, AutomationElement row, Rect bounds)
    {
        RequireForeground(handle);
        var y = (int)(bounds.Top + bounds.Height / 2);
        var nearEdge = (int)Math.Min(6, bounds.Width / 4);
        foreach (var x in new[] { (int)(bounds.Left + bounds.Width / 2), (int)bounds.Right - nearEdge, (int)bounds.Left + nearEdge })
        {
            var point = new ScreenPoint(x, y);
            if (!IsPointWithinRow(handle, point, row))
            {
                continue;
            }
            if (!SetCursorPos(point.X, point.Y))
            {
                throw new InvalidOperationException("Windows could not move the cursor to the D5 control.");
            }
            RequireForeground(handle);
            if (!IsPointWithinRow(handle, point, row))
            {
                break;
            }
            Send(new Input(Mouse, new InputData { Mouse = new MouseInput { Flags = LeftDown } }),
                 new Input(Mouse, new InputData { Mouse = new MouseInput { Flags = LeftUp } }));
            return;
        }
        throw new InvalidOperationException("The D5 control is clipped or covered. Bring it fully into view.");
    }

    private static void RequireForeground(nint handle)
    {
        if (!IsForeground(handle))
        {
            throw new InvalidOperationException("Bring this D5 Render window to the foreground before using controls.");
        }
        if (new[] { 0x01, 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(key => GetAsyncKeyState(key) < 0))
        {
            throw new InvalidOperationException("Release the mouse button and modifier keys before using D5 controls.");
        }
    }

    private static bool IsPointWithinRow(nint handle, ScreenPoint point, AutomationElement row)
    {
        if (GetAncestor(WindowFromPoint(point), RootWindow) != handle)
        {
            return false;
        }
        var hit = AutomationElement.FromPoint(new Point(point.X, point.Y));
        for (int level = 0; level < 6 && hit is not null; level++)
        {
            if (row.Equals(hit))
            {
                return true;
            }
            hit = TreeWalker.RawViewWalker.GetParent(hit);
        }
        return false;
    }

    private static void Send(params Input[] inputs)
    {
        uint count = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (count != inputs.Length)
        {
            throw new InvalidOperationException("Windows did not send all input events. Check D5 before retrying.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct ScreenPoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Input(uint Type, InputData Data);

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey, Scan;
        public uint Flags, Time;
        public nuint ExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint handle, uint flags);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(ScreenPoint point);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(nint dpiContext);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int inputSize);
}
