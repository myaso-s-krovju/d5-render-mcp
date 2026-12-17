using System.Globalization;
using System.Windows;
using System.Windows.Automation;

internal static partial class Program
{
    private sealed record PlacementViewport(nint Handle, Rect Bounds, string[] Hints)
    {
        public string Id => FormattableString.Invariant($"{Handle}:{Bounds.Left}:{Bounds.Top}:{Bounds.Width}:{Bounds.Height}");
        public bool Armed => Hints.Length > 0;
    }

    private static object ReadPlacementStatus(RenderWindow window, string name)
    {
        var state = ReadScenes(window);
        var viewport = ReadStable(() => FindPlacementViewport(window));
        return new { window = WindowInfo(window), project_title = state.ProjectTitle, active_scene = state.ActiveScene,
            viewport_id = viewport.Id, placement_armed = viewport.Armed, hints = viewport.Hints,
            visible_matching_objects = CountVisibleModels(window, name) };
    }

    private static object ArmAsset(RenderWindow window, string title, string project, string scene,
        string name, string viewportId, string x, string y)
    {
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        var viewport = ReadStable(() => FindPlacementViewport(window));
        var point = PlacementPoint(viewport, viewportId, x, y);
        var library = FindAssetLibrary(window) ?? throw new InvalidOperationException("Open Assets and search for the required model.");
        var handle = new nint(library.Current.NativeWindowHandle);
        ForegroundInput.Activate(handle);
        CloseSearchOverlay(library, handle);
        var cards = ReadStable(() => FindAssetCards(library, name).Where(card => card.Name == name).ToList());
        if (cards.Count != 1)
        {
            throw new InvalidOperationException("Expected exactly one visible asset card with the requested name.");
        }
        if (CardAccess(cards[0].Element) == "restricted")
        {
            throw new InvalidOperationException("The asset card displays a restriction. Confirm the licensed asset in D5 before placing.");
        }
        ForegroundInput.ClickElement(handle, cards[0].Element);
        var after = ReadStable(() => FindPlacementViewport(window));
        if (after.Id != viewport.Id)
        {
            throw new InvalidOperationException("The viewport changed after picking the asset. Read the updated view.");
        }
        string evidence = ConfirmPlacementPreview(window, after, point);
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        return new { asset_name = name, project_title = project, active_scene = EmptyScene(scene),
            viewport_id = after.Id, placement_armed = true, evidence, visible_matching_objects = CountVisibleModels(window, name) };
    }

    private static object PlaceArmedModel(RenderWindow window, string title, string project, string scene,
        string name, string viewportId, string x, string y, int expectedCount)
    {
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        var viewport = ReadStable(() => FindPlacementViewport(window));
        var point = PlacementPoint(viewport, viewportId, x, y);
        if (CountVisibleModels(window, name) != expectedCount)
        {
            throw new InvalidOperationException("Placement mode or the visible object count changed. Read the scene before trying again.");
        }
        var handle = InputHandle(window);
        ConfirmPlacementPreview(window, viewport, point);
        var current = ReadStable(() => FindPlacementViewport(window));
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        if (current.Id != viewportId || CountVisibleModels(window, name) != expectedCount)
        {
            throw new InvalidOperationException("The view or object count changed before the click.");
        }
        ForegroundInput.TargetViewport(handle, current.Handle, current.Bounds, point, click: true);

        int after = expectedCount;
        for (int attempt = 0; attempt < 8 && after == expectedCount; attempt++)
        {
            Thread.Sleep(210);
            after = CountVisibleModels(window, name);
        }
        var state = ReadScenes(window);
        CheckEffectContext(window, state, title, project, scene);
        ForegroundInput.EndViewportPlacement(handle, current.Handle);
        if (after != expectedCount + 1)
        {
            throw new InvalidOperationException($"A placement click was sent. D5 exposes {after} visible matching rows, expected {expectedCount + 1}. Inspect the scene before any repeat.");
        }
        bool? hintVisible = null;
        Dictionary<string, decimal>? location = null;
        string? inspection = null;
        try
        {
            hintVisible = ReadStable(() => FindPlacementViewport(window)).Armed;
            var (selected, coordinates) = ReadStable(() => ReadInspectorAxes(window, "Location"));
            if (selected.Name == name && expectedCount == 0)
            {
                location = coordinates;
            }
            else
            {
                inspection = "Select the newly placed row to confirm its Location. The Inspector selection or instance identity is ambiguous.";
            }
        }
        catch (Exception failure) when (failure is InvalidOperationException or ElementNotAvailableException)
        {
            inspection = failure.Message;
        }
        return new { project_title = project, active_scene = state.ActiveScene, object_name = name,
            visible_count_before = expectedCount, visible_count_after = after, verified = true,
            location, inspection, placement_hint_visible = hintVisible };
    }

    private static PlacementViewport FindPlacementViewport(RenderWindow window)
    {
        var root = AutomationElement.FromHandle(window.Handle);
        var tree = Walk(root, TreeWalker.RawViewWalker, 19, 2700, editorOnly: true);
        if (tree.Truncated)
        {
            throw new InvalidOperationException("D5 exposed too many UI elements to verify the viewport.");
        }
        var items = tree.Nodes.Select(node => node.Element.Current).ToArray();
        var candidates = items.Where(info => info.ClassName == "UnrealWindow" && !info.IsOffscreen && info.NativeWindowHandle != 0).ToArray();
        if (candidates.Length != 1 || candidates[0].BoundingRectangle.IsEmpty)
        {
            throw new InvalidOperationException("Could not identify one visible D5 viewport.");
        }
        var viewport = candidates[0];
        var hints = items.Where(info => !info.IsOffscreen && viewport.BoundingRectangle.IntersectsWith(info.BoundingRectangle)
            && (info.Name.Contains("Rotate before placement", StringComparison.OrdinalIgnoreCase)
                || info.Name.Contains("Zoom before placement", StringComparison.OrdinalIgnoreCase)
                || info.Name.Contains("Scale before placement", StringComparison.OrdinalIgnoreCase)))
            .Select(info => info.Name).Distinct().ToArray();
        return new PlacementViewport(new nint(viewport.NativeWindowHandle), viewport.BoundingRectangle, hints);
    }

    private static int CountVisibleModels(RenderWindow window, string name) =>
        ReadStable(() => FindObjectPanel(window).FindAll(TreeScope.Descendants, VisibleText(name)).Count);

    private static string? EmptyScene(string scene) => scene.Length == 0 ? null : scene;

    private static string ConfirmPlacementPreview(RenderWindow window, PlacementViewport viewport, Point point)
    {
        var editor = InputHandle(window);
        ForegroundInput.TargetViewport(editor, viewport.Handle, viewport.Bounds, point, click: false);
        Thread.Sleep(420);
        if (ReadStable(() => FindPlacementViewport(window)).Armed)
        {
            return "D5 placement controls";
        }

        // Some D5 builds draw the model preview without exposing placement help to UI Automation.
        double step = Math.Max(126, 0.11 * viewport.Bounds.Width);
        double offset = point.X + step <= viewport.Bounds.Right - 64 ? step : -step;
        var alternate = new Point(point.X + offset, point.Y);
        var mainPatch = HoverPatch(window, viewport, point);
        var alternateBefore = HoverPatch(window, viewport, alternate);
        ForegroundInput.TargetViewport(editor, viewport.Handle, viewport.Bounds, alternate, click: false);
        Thread.Sleep(240);
        var mainWithoutModel = HoverPatch(window, viewport, point);
        var alternateWithModel = HoverPatch(window, viewport, alternate);
        ForegroundInput.TargetViewport(editor, viewport.Handle, viewport.Bounds, point, click: false);
        Thread.Sleep(240);
        var mainRestored = HoverPatch(window, viewport, point);
        var alternateRestored = HoverPatch(window, viewport, alternate);
        int mainChange = ChangedPixels(mainPatch, mainWithoutModel);
        int alternateChange = ChangedPixels(alternateBefore, alternateWithModel);
        if (mainChange < 75 || alternateChange < 75 || ChangedPixels(mainPatch, mainRestored) > mainChange / 2
            || ChangedPixels(alternateBefore, alternateRestored) > alternateChange / 2)
        {
            throw new InvalidOperationException("D5 did not confirm a moving model preview. Confirm the downloaded model and single placement mode before retrying.");
        }
        return "model preview followed the pointer in both directions";
    }

    private static byte[] HoverPatch(RenderWindow window, PlacementViewport viewport, Point point)
    {
        int left = (int)point.X - 52, top = (int)point.Y - 62;
        const int width = 105, height = 87;
        var editor = InputHandle(window);
        if (!viewport.Bounds.Contains(new Rect(left, top, width, height)) || !ForegroundInput.ShowEditor(editor, viewport.Handle)
            || new[] { new Point(left, top), new Point(left + width - 1, top),
                new Point(left, top + height - 1), new Point(left + width - 1, top + height - 1) }
                .Any(sample => !ForegroundInput.HasViewAt(editor, viewport.Handle, window.Pid, sample)))
        {
            throw new InvalidOperationException("The placement preview touches a panel or window. Choose a clear point on the visible surface.");
        }
        var image = CapturePreview(left, top, width, height);
        var pixels = new byte[width * height * 4];
        image.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    private static int ChangedPixels(byte[] first, byte[] second)
    {
        int result = 0;
        for (int pixel = 0; pixel < first.Length; pixel += 4)
        {
            int change = Math.Abs(first[pixel] - second[pixel]) + Math.Abs(first[pixel + 1] - second[pixel + 1])
                + Math.Abs(first[pixel + 2] - second[pixel + 2]);
            if (change >= 60)
            {
                result++;
            }
        }
        return result;
    }

    private static Point PlacementPoint(PlacementViewport viewport, string viewportId, string x, string y)
    {
        if (viewport.Id != viewportId)
        {
            throw new InvalidOperationException("The viewport moved or resized. Read a fresh preview and choose the point again.");
        }
        if (!double.TryParse(x, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var u) || u is < 0.06 or > 0.94
            || !double.TryParse(y, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v is < 0.12 or > 0.94)
        {
            throw new InvalidOperationException("Choose a point inside the visible view. Valid fractions are X 0.06–0.94 and Y 0.12–0.94.");
        }
        return new Point(viewport.Bounds.Left + u * viewport.Bounds.Width, viewport.Bounds.Top + v * viewport.Bounds.Height);
    }
}
