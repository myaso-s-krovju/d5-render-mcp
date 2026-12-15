using System.Globalization;
using System.Windows.Automation;

internal static partial class Program
{
    private sealed record ObjectInspector(string Name, Dictionary<string, AutomationElement> SizeFields);

    private static object ReadObjectSize(RenderWindow window)
    {
        var state = ReadScenes(window);
        var (inspector, size) = ReadStable(() => ReadInspectorSize(window));
        return new { window = WindowInfo(window), project_title = state.ProjectTitle,
            active_scene = state.ActiveScene, object_name = inspector.Name, size };
    }

    private static object SelectObject(RenderWindow window, string expectedTitle, string expectedProject,
        string expectedScene, string objectName)
    {
        var state = ReadScenes(window);
        if (window.Title != expectedTitle || state.ProjectTitle != expectedProject || state.ActiveScene != expectedScene)
        {
            throw new InvalidOperationException("The D5 window, project, or active scene changed. Read the current state again.");
        }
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
        var matches = panel.FindAll(TreeScope.Descendants, VisibleText(objectName));
        if (matches.Count != 1)
        {
            throw new InvalidOperationException("The name must match exactly one visible object. Scroll, expand its group, or select the object manually if names match more than once.");
        }
        ForegroundInput.ClickElement(InputHandle(window), matches[0]);
        Thread.Sleep(250);
        var after = ReadScenes(window);
        var (inspector, size) = ReadStable(() => ReadInspectorSize(window));
        if (after.ProjectTitle != expectedProject || after.ActiveScene != expectedScene || inspector.Name != objectName)
        {
            throw new InvalidOperationException("The D5 Inspector did not confirm the requested model or plant.");
        }
        return new { project_title = after.ProjectTitle, active_scene = after.ActiveScene,
            object_name = inspector.Name, size, verified = true };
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
        if (window.Title != expectedTitle || state.ProjectTitle != expectedProject || state.ActiveScene != expectedScene
            || inspector.Name != expectedObject)
        {
            throw new InvalidOperationException("The D5 window, project, scene, or selected object changed. Read the current Inspector again.");
        }
        var before = ReadSize(inspector);
        if (before[axis] != size)
        {
            var edit = inspector.SizeFields[axis];
            var format = ReadEditValue(edit).Contains(',') ? CultureInfo.GetCultureInfo("ru-RU") : CultureInfo.InvariantCulture;
            ForegroundInput.ReplaceEdit(InputHandle(window), edit, size.ToString(format));
        }
        var after = ReadScenes(window);
        var (afterInspector, current) = ReadStable(() => ReadInspectorSize(window));
        if (after.ProjectTitle != expectedProject || after.ActiveScene != expectedScene || afterInspector.Name != expectedObject
            || current[axis] != size)
        {
            throw new InvalidOperationException($"D5 reports Size {axis.ToUpperInvariant()} {current[axis].ToString(CultureInfo.InvariantCulture)}. Check the Inspector before retrying.");
        }
        return new { project_title = after.ProjectTitle, active_scene = after.ActiveScene,
            object_name = afterInspector.Name, axis, previous_size = before, size = current, verified = true };
    }

    private static (ObjectInspector Inspector, Dictionary<string, decimal> Size) ReadInspectorSize(RenderWindow window)
    {
        var inspector = FindObjectInspector(window);
        return (inspector, ReadSize(inspector));
    }

    private static ObjectInspector FindObjectInspector(RenderWindow window)
    {
        var root = AutomationElement.FromHandle(window.Handle);
        var labels = root.FindAll(TreeScope.Descendants, VisibleText("Size"));
        if (labels.Count != 1)
        {
            throw new InvalidOperationException("Select one model or plant in D5 and open the Inspector until its Size fields are visible.");
        }
        var walker = TreeWalker.RawViewWalker;
        var sizeRow = walker.GetParent(labels[0]);
        var settings = sizeRow is null ? null : walker.GetParent(sizeRow);
        if (sizeRow is null || settings is null)
        {
            throw new InvalidOperationException("D5 did not expose a panel for the selected object's Size fields.");
        }

        var settingsTop = settings.Current.BoundingRectangle.Top;
        var header = settings.FindAll(TreeScope.Children, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)))
            .Cast<AutomationElement>().Select(element => element.Current)
            .Where(info => !string.IsNullOrWhiteSpace(info.Name) && info.BoundingRectangle.Top >= settingsTop
                && info.BoundingRectangle.Top <= settingsTop + 50)
            .Select(info => info.Name.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (header.Count != 1)
        {
            throw new InvalidOperationException("Could not verify the selected object's name in the D5 Inspector.");
        }

        var fields = new Dictionary<string, AutomationElement>(StringComparer.Ordinal);
        var bottom = sizeRow.Current.BoundingRectangle.Bottom;
        for (var entry = walker.GetNextSibling(sizeRow); entry is not null && fields.Count < 3;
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
                throw new InvalidOperationException("The D5 Size fields are ambiguous.");
            }
        }
        if (fields.Count != 3)
        {
            throw new InvalidOperationException("D5 did not expose all three Size fields for the selected object.");
        }
        return new ObjectInspector(header[0], fields);
    }

    private static Condition VisibleText(string name) => new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
        new PropertyCondition(AutomationElement.NameProperty, name),
        new PropertyCondition(AutomationElement.IsOffscreenProperty, false));

    private static Dictionary<string, decimal> ReadSize(ObjectInspector inspector) => inspector.SizeFields.ToDictionary(
        entry => entry.Key,
        entry => decimal.TryParse(ReadEditValue(entry.Value).Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var value)
            ? value : throw new InvalidOperationException("D5 did not display a numeric Size value."));
}
