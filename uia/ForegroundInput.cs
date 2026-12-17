using System.Runtime.InteropServices;
using System.Text;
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
    private static readonly int[] InputKeys = [0x01, 0x10, 0x11, 0x12, 0x5B, 0x5C];

    public static void UsePhysicalCoordinates() => SetProcessDpiAwarenessContext(new nint(-4));

    public static bool IsForeground(nint handle) => GetAncestor(GetForegroundWindow(), RootWindow) == handle;

    public static nint FindMainWindow(int processId)
    {
        var matches = new List<nint>();
        var caption = new StringBuilder(128);
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out uint pid);
            if (pid == processId && GetWindowText(handle, caption, caption.Capacity) > 0
                && caption.ToString().Trim() == "D5 Render")
            {
                matches.Add(handle);
            }
            return true;
        }, 0);
        if (matches.Count == 1)
        {
            return matches[0];
        }
        var main = matches.Where(handle => AutomationElement.FromHandle(handle).Current.ClassName == "MainWindow").ToArray();
        return main.Length == 1 ? main[0] : 0;
    }

    public static void Activate(nint handle)
    {
        if (IsForeground(handle))
        {
            return;
        }
        SetForegroundWindow(handle);
        if (SpinWait.SpinUntil(() => IsForeground(handle), 250))
        {
            return;
        }
        var target = AutomationElement.FromHandle(handle);
        try { target.SetFocus(); }
        catch (InvalidOperationException) { }
        if (!SpinWait.SpinUntil(() => IsForeground(handle), 650))
        {
            throw new InvalidOperationException($"Windows did not activate D5's {target.Current.ClassName} window. Bring D5 to the foreground and re-read the view.");
        }
    }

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
        WaitForReleasedInput(handle);
        var info = element.Current;
        if (info.IsOffscreen || !info.IsEnabled || info.BoundingRectangle.IsEmpty)
        {
            throw new InvalidOperationException("The target D5 control is disabled or offscreen.");
        }
        ClickBounds(handle, element, info.BoundingRectangle);
    }

    public static void ClickLibrarySearch(nint handle, Rect bounds)
    {
        WaitForReleasedInput(handle);
        var window = AutomationElement.FromHandle(handle).Current;
        var point = new ScreenPoint((int)(bounds.Left + bounds.Width * 0.35), (int)(bounds.Top + bounds.Height / 2));
        bool SearchHit() => GetAncestor(WindowFromPoint(point), RootWindow) == handle;
        if (window.ClassName != "LibraryWidget" || !window.BoundingRectangle.Contains(bounds) || !SearchHit()
            || !SetCursorPos(point.X, point.Y))
        {
            throw new InvalidOperationException("The verified D5 Assets search bar is covered or outside its library window.");
        }
        RequireForeground(handle);
        if (!CursorAt(point) || !SearchHit())
        {
            throw new InvalidOperationException("The D5 Assets search bar moved before the click.");
        }
        Send(new Input(Mouse, new InputData { Mouse = new MouseInput { Flags = LeftDown } }),
             new Input(Mouse, new InputData { Mouse = new MouseInput { Flags = LeftUp } }));
    }

    public static void TargetViewport(nint editor, nint viewport, Rect bounds, Point point, bool click)
    {
        var viewportRoot = GetAncestor(viewport, RootWindow);
        if (viewportRoot == 0)
        {
            throw new InvalidOperationException("D5 no longer exposes the viewport window.");
        }
        var active = GetAncestor(GetForegroundWindow(), RootWindow);
        if (active != editor && active != viewportRoot && !IsD5Library(active, editor))
        {
            Activate(editor);
            active = editor;
        }
        WaitForReleasedInput(active);
        var screen = new ScreenPoint((int)point.X, (int)point.Y);
        if (!IsViewportSurface(editor, viewportRoot, bounds, screen) || !SetCursorPos(screen.X, screen.Y))
        {
            throw new InvalidOperationException("The selected point is covered by a panel or window. Clear it and read the view again.");
        }
        RequireForeground(active);
        if (!CursorAt(screen) || !IsViewportSurface(editor, viewportRoot, bounds, screen))
        {
            throw new InvalidOperationException("The viewport hit target changed before input.");
        }
        if (click)
        {
            Send(new Input(Mouse, new InputData { Mouse = new MouseInput { Flags = LeftDown } }),
                 new Input(Mouse, new InputData { Mouse = new MouseInput { Flags = LeftUp } }));
        }
    }

    private static bool IsD5Library(nint active, nint editor)
    {
        if (active == 0)
        {
            return false;
        }
        GetWindowThreadProcessId(editor, out var owner);
        GetWindowThreadProcessId(active, out var foregroundOwner);
        return owner != 0 && owner == foregroundOwner && AutomationElement.FromHandle(active).Current.ClassName == "LibraryWidget";
    }

    private static bool IsViewportSurface(nint editor, nint viewportRoot, Rect bounds, ScreenPoint point)
    {
        var root = GetAncestor(WindowFromPoint(point), RootWindow);
        if (root == viewportRoot && root != editor)
        {
            return true;
        }
        if (root != editor)
        {
            return false;
        }
        var hit = AutomationElement.FromPoint(new Point(point.X, point.Y))?.Current;
        return hit is { ControlType: var type, BoundingRectangle: var hitBounds }
            && type == ControlType.Custom && !hitBounds.IsEmpty && Math.Abs(hitBounds.Left - bounds.Left) <= 2
            && Math.Abs(hitBounds.Top - bounds.Top) <= 2 && Math.Abs(hitBounds.Width - bounds.Width) <= 2
            && Math.Abs(hitBounds.Height - bounds.Height) <= 2;
    }

    public static bool ShowEditor(nint editor, nint viewport)
    {
        var foreground = GetAncestor(GetForegroundWindow(), RootWindow);
        return foreground == editor || foreground == GetAncestor(viewport, RootWindow) || IsD5Library(foreground, editor);
    }

    public static void Escape(nint handle)
    {
        RequireForeground(handle);
        Send(Key(0x1B), Key(0x1B, KeyUp));
    }

    public static void CloseLibrary(nint handle, int pid)
    {
        var window = AutomationElement.FromHandle(handle).Current;
        if (window.ProcessId != pid || window.ClassName != "LibraryWidget" || window.Name != "Assets"
            || !PostMessage(handle, 0x0010, 0, 0))
        {
            throw new InvalidOperationException("Could not close the verified D5 Assets window.");
        }
    }

    public static void MaterialPicker(nint handle)
    {
        WaitForReleasedInput(handle);
        Send(Key(0x49), Key(0x49, KeyUp));
    }

    public static void EndViewportPlacement(nint editor, nint viewport)
    {
        var active = GetAncestor(GetForegroundWindow(), RootWindow);
        if (active != editor && active != GetAncestor(viewport, RootWindow))
        {
            throw new InvalidOperationException("The placement click was sent. D5 lost focus before placement mode could be exited. Inspect the Object list before trying again.");
        }
        Escape(active);
    }

    public static bool HasViewAt(nint editor, nint viewport, int pid, Point point)
    {
        var handle = WindowFromPoint(new ScreenPoint((int)point.X, (int)point.Y));
        var root = GetAncestor(handle, RootWindow);
        GetWindowThreadProcessId(handle, out uint owner);
        return (root == editor || root == GetAncestor(viewport, RootWindow)) && (owner == pid || handle == viewport);
    }

    public static void ClickViewportToolbar(nint editor, nint viewport, int pid, Rect bounds)
    {
        WaitForReleasedInput(editor);
        var target = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        var screen = new ScreenPoint((int)target.X, (int)target.Y);
        if (!HasViewAt(editor, viewport, pid, target) || !SetCursorPos(screen.X, screen.Y))
        {
            throw new InvalidOperationException("The verified D5 viewport toolbar is covered.");
        }
        RequireForeground(editor);
        if (!CursorAt(screen) || !HasViewAt(editor, viewport, pid, target))
        {
            throw new InvalidOperationException("The verified viewport toolbar moved before input.");
        }
        Send(new Input(Mouse, new InputData { Mouse = new MouseInput { Flags = LeftDown } }),
             new Input(Mouse, new InputData { Mouse = new MouseInput { Flags = LeftUp } }));
    }

    public static void ReplaceEdit(nint handle, AutomationElement edit, string value, bool preferAccessibleFocus = false)
    {
        if (edit.Current.ControlType != ControlType.Edit)
        {
            throw new InvalidOperationException("D5 did not expose a text input for this value.");
        }
        RequireForeground(handle);
        if (preferAccessibleFocus && !edit.Equals(AutomationElement.FocusedElement))
        {
            try { edit.SetFocus(); }
            catch (InvalidOperationException) { }
        }
        if (!edit.Equals(AutomationElement.FocusedElement))
        {
            ClickElement(handle, edit);
        }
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
            if (!CursorAt(point) || !IsPointWithinRow(handle, point, row))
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
        if (!InputReleased())
        {
            var pressed = InputKeys.Where(key => GetAsyncKeyState(key) < 0).Select(key => key switch
            {
                0x01 => "left mouse button", 0x10 => "Shift", 0x11 => "Ctrl", 0x12 => "Alt", _ => "Windows key",
            });
            throw new InvalidOperationException($"Windows reports input held ({string.Join(", ", pressed)}). Release it before using D5 controls.");
        }
    }

    private static bool InputReleased() => InputKeys.All(key => GetAsyncKeyState(key) >= 0);

    private static void WaitForReleasedInput(nint handle)
    {
        SpinWait.SpinUntil(InputReleased, 900);
        RequireForeground(handle);
    }

    private static bool CursorAt(ScreenPoint point) => GetCursorPos(out var actual) && actual == point;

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

    private delegate bool EnumWindowCallback(nint handle, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowCallback callback, nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint handle, StringBuilder caption, int capacity);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint handle);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint handle, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint handle, uint flags);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(ScreenPoint point);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint handle, out uint pid);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out ScreenPoint point);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(nint dpiContext);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int inputSize);
}
