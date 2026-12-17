using System.Globalization;
using System.Windows.Automation;

internal static partial class Program
{
    private sealed record ObjectInspector(string Name, Dictionary<string, AutomationElement> Fields);
    private sealed record AxesChange(string? Scene, Dictionary<string, decimal> Previous, Dictionary<string, decimal> Current);

    private static object ReadObjectSize(RenderWindow window)
    {
        var state = ReadScenes(window);
        var (inspector, size) = ReadStable(() => ReadInspectorSize(window));
        return new { window = WindowInfo(window), project_title = state.ProjectTitle,
            active_scene = state.ActiveScene, object_name = inspector.Name, size };
    }

    private static object ReadObjectLocation(RenderWindow window)
    {
        var state = ReadScenes(window);
        var (inspector, location) = ReadStable(() => ReadInspectorAxes(window, "Location"));
        return new { window = WindowInfo(window), project_title = state.ProjectTitle,
            active_scene = state.ActiveScene, object_name = inspector.Name, location };
    }

    private static object MoveObject(RenderWindow window, string title, string project, string scene,
        string objectName, string axis, string value)
    {
        var changed = SetObjectAxis(window, title, project, scene, objectName, "Location", axis, value);
        return new { project_title = project, active_scene = changed.Scene, object_name = objectName,
            axis, previous_location = changed.Previous, location = changed.Current, verified = true };
    }

    private static object ReadObjectRotation(RenderWindow window)
    {
        var state = ReadScenes(window);
        var (inspector, rotation) = ReadStable(() => ReadInspectorAxes(window, "Rotation"));
        return new { window = WindowInfo(window), project_title = state.ProjectTitle,
            active_scene = state.ActiveScene, object_name = inspector.Name, rotation };
    }

    private static object RotateObject(RenderWindow window, string title, string project, string scene,
        string objectName, string axis, string value)
    {
        var changed = SetObjectAxis(window, title, project, scene, objectName, "Rotation", axis, value);
        return new { project_title = project, active_scene = changed.Scene, object_name = objectName,
            axis, previous_rotation = changed.Previous, rotation = changed.Current, verified = true };
    }

    private static AxesChange SetObjectAxis(RenderWindow window, string title, string project, string scene,
        string objectName, string field, string axis, string value)
    {
        if (axis is not ("x" or "y" or "z"))
        {
            throw new InvalidOperationException($"{field} requires an X, Y, or Z axis.");
        }
        var target = ParseEffectValue(value, field);
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        var (before, previous) = ReadStable(() => ReadInspectorAxes(window, field));
        if (before.Name != objectName || CountVisibleModels(window, objectName) != 1)
        {
            throw new InvalidOperationException("The Inspector name and exactly one visible Object row must match before changing a transform.");
        }
        if (previous[axis] != target)
        {
            nint handle = PrepareEffectInput(window, title, project, scene);
            var (current, axes) = ReadStable(() => ReadInspectorAxes(window, field));
            if (current.Name != objectName || axes.Any(item => previous[item.Key] != item.Value))
            {
                throw new InvalidOperationException($"The selected object or its {field} changed before input.");
            }
            var edit = current.Fields[axis];
            var format = ReadEditValue(edit).Contains(',') ? CultureInfo.GetCultureInfo("ru-RU") : CultureInfo.InvariantCulture;
            ForegroundInput.ReplaceEdit(handle, edit, target.ToString(format), preferAccessibleFocus: true);
        }
        var after = ReadScenes(window);
        CheckEffectContext(window, after, title, project, scene);
        var (verified, axesAfter) = ReadStable(() => ReadInspectorAxes(window, field));
        if (verified.Name != objectName || CountVisibleModels(window, objectName) != 1 || axesAfter[axis] != target
            || axesAfter.Any(item => item.Key != axis && previous[item.Key] != item.Value))
        {
            throw new InvalidOperationException($"Could not verify {field}. Inspector reports {verified.Name}: X={axesAfter["x"]}, Y={axesAfter["y"]}, Z={axesAfter["z"]}.");
        }
        return new AxesChange(after.ActiveScene, previous, axesAfter);
    }

    private static object SelectObject(RenderWindow window, string expectedTitle, string expectedProject,
        string expectedScene, string objectName)
    {
        CheckEffectContext(window, ReadScenes(window), expectedTitle, expectedProject, expectedScene);
        nint handle = PrepareEffectInput(window, expectedTitle, expectedProject, expectedScene);
        var matches = FindObjectPanel(window).FindAll(TreeScope.Descendants, VisibleText(objectName));
        if (matches.Count != 1)
        {
            throw new InvalidOperationException("The name must match exactly one visible object. Scroll, expand its group, or select the object manually if names match more than once.");
        }
        ForegroundInput.ClickElement(handle, matches[0]);
        Thread.Sleep(250);
        var after = ReadScenes(window);
        var (inspector, size) = ReadStable(() => ReadInspectorSize(window));
        CheckEffectContext(window, after, expectedTitle, expectedProject, expectedScene);
        if (inspector.Name != objectName)
        {
            throw new InvalidOperationException("The D5 Inspector did not confirm the requested model or plant.");
        }
        return new { project_title = after.ProjectTitle, active_scene = after.ActiveScene,
            object_name = inspector.Name, size, verified = true };
    }

    private static AutomationElement FindObjectPanel(RenderWindow window)
    {
        var root = AutomationElement.FromHandle(window.Handle);
        var headings = root.FindAll(TreeScope.Descendants, VisibleText("Object"));
        if (headings.Count != 1)
        {
            throw new InvalidOperationException("Open the Object list in D5 before selecting a model or plant by name.");
        }
        var walker = TreeWalker.RawViewWalker;
        AutomationElement? panel = null;
        var current = headings[0];
        for (int level = 0; level < 6 && current is not null; level++, current = walker.GetParent(current))
        {
            var info = current.Current;
            if (info.Name.Replace(" ", "").StartsWith("ObjectImported", StringComparison.Ordinal)
                || info.AutomationId.EndsWith(".element", StringComparison.Ordinal))
            {
                panel = current;
                break;
            }
        }
        if (panel is null)
        {
            throw new InvalidOperationException("Could not reliably locate the D5 Object list.");
        }
        return panel;
    }

    private static object SetObjectSize(RenderWindow window, string expectedTitle, string expectedProject,
        string expectedScene, string expectedObject, string axis, string requested)
    {
        if (axis is not ("x" or "y" or "z") ||
            !decimal.TryParse(requested, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal size) || size <= 0)
        {
            throw new InvalidOperationException("Size needs an axis (x, y, or z) and a positive decimal value.");
        }
        var state = ReadScenes(window);
        var inspector = FindObjectInspector(window);
        CheckEffectContext(window, state, expectedTitle, expectedProject, expectedScene);
        if (inspector.Name != expectedObject || CountVisibleModels(window, expectedObject) != 1)
        {
            throw new InvalidOperationException("The D5 window, project, scene, or selected object changed. Read the current Inspector again.");
        }
        var before = ReadSize(inspector);
        if (before[axis] != size)
        {
            var edit = inspector.Fields[axis];
            var format = ReadEditValue(edit).Contains(',') ? CultureInfo.GetCultureInfo("ru-RU") : CultureInfo.InvariantCulture;
            var handle = PrepareEffectInput(window, expectedTitle, expectedProject, expectedScene);
            ForegroundInput.ReplaceEdit(handle, edit, size.ToString(format), preferAccessibleFocus: true);
        }
        var after = ReadScenes(window);
        CheckEffectContext(window, after, expectedTitle, expectedProject, expectedScene);
        var (afterInspector, current) = ReadStable(() => ReadInspectorSize(window));
        if (afterInspector.Name != expectedObject || current[axis] != size)
        {
            throw new InvalidOperationException($"D5 reports Size {axis.ToUpperInvariant()} {current[axis].ToString(CultureInfo.InvariantCulture)}. Check the Inspector before retrying.");
        }
        return new { project_title = after.ProjectTitle, active_scene = after.ActiveScene,
            object_name = afterInspector.Name, axis, previous_size = before, size = current, verified = true };
    }

    private static (ObjectInspector Inspector, Dictionary<string, decimal> Size) ReadInspectorSize(RenderWindow window)
        => ReadInspectorAxes(window, "Size");

    private static (ObjectInspector Inspector, Dictionary<string, decimal> Axes) ReadInspectorAxes(RenderWindow window, string field)
    {
        var inspector = FindObjectInspector(window, field);
        return (inspector, ReadAxes(inspector, field));
    }

    private static ObjectInspector FindObjectInspector(RenderWindow window, string field = "Size")
    {
        var root = AutomationElement.FromHandle(window.Handle);
        var labels = root.FindAll(TreeScope.Descendants, VisibleText(field));
        if (labels.Count != 1)
        {
            throw new InvalidOperationException($"Select one model or plant in D5 and show its {field} fields in Inspector.");
        }
        var walker = TreeWalker.RawViewWalker;
        var label = labels[0];
        var parent = walker.GetParent(label);
        foreach (var row in new[] { label, parent })
        {
            if (row is null)
            {
                continue;
            }
            var settings = walker.GetParent(row);
            var fields = FindAdjacentAxes(row, field);
            if (settings is not null && fields.Count == 3)
            {
                return new ObjectInspector(ReadInspectorName(settings), fields);
            }
        }
        throw new InvalidOperationException($"D5 did not expose all three {field} fields for the selected object.");
    }

    private static string ReadInspectorName(AutomationElement settings)
    {
        var top = settings.Current.BoundingRectangle.Top;
        var labels = settings.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)))
            .Cast<AutomationElement>().Select(element => element.Current)
            .Where(info => !string.IsNullOrWhiteSpace(info.Name) && !info.BoundingRectangle.IsEmpty
                && info.BoundingRectangle.Top >= top && info.BoundingRectangle.Top <= top + 50)
            .OrderBy(info => info.BoundingRectangle.Top).ToList();
        var names = labels.TakeWhile(info => info.BoundingRectangle.Top <= labels[0].BoundingRectangle.Top + 2)
            .Select(info => info.Name.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (names.Count != 1)
        {
            throw new InvalidOperationException("Could not verify the selected object's name in the D5 Inspector.");
        }
        return names[0];
    }

    private static Dictionary<string, AutomationElement> FindAdjacentAxes(AutomationElement fieldRow, string field)
    {
        var walker = TreeWalker.RawViewWalker;
        var fields = new Dictionary<string, AutomationElement>(StringComparer.Ordinal);
        var bottom = fieldRow.Current.BoundingRectangle.Bottom;
        for (var entry = walker.GetNextSibling(fieldRow); entry is not null && fields.Count < 3;
             entry = walker.GetNextSibling(entry))
        {
            var bounds = entry.Current.BoundingRectangle;
            if (!bounds.IsEmpty && bounds.Top > bottom + 45)
            {
                break;
            }
            if (bounds.IsEmpty || bounds.Top < bottom - 4)
            {
                continue;
            }
            var axis = entry.FindFirst(TreeScope.Children, new OrCondition(VisibleText("X"), VisibleText("Y"), VisibleText("Z")));
            var edit = entry.FindFirst(TreeScope.Children, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
                new PropertyCondition(AutomationElement.IsEnabledProperty, true)));
            if (axis is not null && edit is not null && !fields.TryAdd(axis.Current.Name.ToLowerInvariant(), edit))
            {
                throw new InvalidOperationException($"The D5 {field} fields are ambiguous.");
            }
        }
        return fields;
    }

    private static Condition VisibleText(string name) => new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
        new PropertyCondition(AutomationElement.NameProperty, name),
        new PropertyCondition(AutomationElement.IsOffscreenProperty, false));

    private static Dictionary<string, decimal> ReadSize(ObjectInspector inspector) => ReadAxes(inspector, "Size");

    private static Dictionary<string, decimal> ReadAxes(ObjectInspector inspector, string field) => inspector.Fields.ToDictionary(
        entry => entry.Key,
        entry => decimal.TryParse(ReadEditValue(entry.Value).TrimEnd('°').Replace(',', '.'), EffectNumber,
            CultureInfo.InvariantCulture, out var value)
            ? value : throw new InvalidOperationException($"D5 did not display a numeric {field} value."));
}
