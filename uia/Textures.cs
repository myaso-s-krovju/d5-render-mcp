using System.Globalization;
using System.Windows.Automation;

internal static partial class Program
{
    private sealed record TextureInspector(string Material, Dictionary<string, AutomationElement> Fields);

    private static object PickMaterial(RenderWindow window, string title, string project, string scene,
        string viewportId, string x, string y)
    {
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        var viewport = ReadStable(() => FindPlacementViewport(window));
        var point = PlacementPoint(viewport, viewportId, x, y);
        var editor = InputHandle(window);
        ForegroundInput.Activate(editor);
        ForegroundInput.Escape(editor);
        ForegroundInput.TargetViewport(editor, viewport.Handle, viewport.Bounds, point, click: false);
        var picker = FindMaterialPickerButton(window, viewport);
        if (picker is null)
        {
            ForegroundInput.MaterialPicker(editor);
        }
        else
        {
            ForegroundInput.ClickViewportToolbar(editor, viewport.Handle, window.Pid, picker.Current.BoundingRectangle);
        }
        Thread.Sleep(210);
        var current = ReadStable(() => FindPlacementViewport(window));
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        if (current.Id != viewport.Id)
        {
            throw new InvalidOperationException("D5 changed the viewport after opening Material Picker. Read a fresh view.");
        }
        ForegroundInput.TargetViewport(editor, viewport.Handle, viewport.Bounds, point, click: true);
        Thread.Sleep(290);
        var after = ReadScenes(window);
        CheckEffectContext(window, after, title, project, scene);
        var material = ReadStable(() => ReadInspectorName(FindMaterialPanel(window)));
        return new { project_title = project, active_scene = after.ActiveScene, material_name = material, verified = true };
    }

    private static object ReadMaterialUv(RenderWindow window)
    {
        var state = ReadScenes(window);
        var (inspector, uv) = ReadStable(() => ReadTextureSettings(window));
        return new { window = WindowInfo(window), project_title = state.ProjectTitle, active_scene = state.ActiveScene,
            material_name = inspector.Material, uv };
    }

    private static object SetMaterialUv(RenderWindow window, string title, string project, string scene,
        string expectedMaterial, string field, string value)
    {
        var target = ParseEffectValue(value, field);
        if (field == "rotate" && target is < 0 or > 360 || field.StartsWith("stretch_", StringComparison.Ordinal) && target <= 0)
        {
            throw new InvalidOperationException("UV rotation needs 0–360 degrees and UV stretch needs a positive value.");
        }
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        var (before, previous) = ReadStable(() => ReadTextureSettings(window));
        if (before.Material != expectedMaterial || !previous.TryGetValue(field, out var old))
        {
            throw new InvalidOperationException("The selected material or UV field did not match. Read d5_get_material_uv first.");
        }
        if (old != target)
        {
            var handle = PrepareEffectInput(window, title, project, scene);
            var (current, currentUv) = ReadStable(() => ReadTextureSettings(window));
            if (current.Material != expectedMaterial || currentUv.Any(entry => previous[entry.Key] != entry.Value))
            {
                throw new InvalidOperationException("The material or its UV values changed before input. Read the Inspector again.");
            }
            var edit = current.Fields[field];
            var format = ReadEditValue(edit).Contains(',') ? CultureInfo.GetCultureInfo("ru-RU") : CultureInfo.InvariantCulture;
            ForegroundInput.ReplaceEdit(handle, edit, target.ToString(format), preferAccessibleFocus: true);
        }
        var after = ReadScenes(window);
        CheckEffectContext(window, after, title, project, scene);
        var (verified, uv) = ReadStable(() => ReadTextureSettings(window));
        if (verified.Material != expectedMaterial || uv[field] != target)
        {
            throw new InvalidOperationException($"D5 shows {verified.Material} and {field}={uv[field]}. Check the actual UV values before retrying.");
        }
        return new { project_title = project, active_scene = after.ActiveScene, material_name = verified.Material,
            field, previous_uv = previous, uv, verified = true };
    }

    private static (TextureInspector Inspector, Dictionary<string, decimal> UV) ReadTextureSettings(RenderWindow window)
    {
        var panel = FindMaterialPanel(window);
        string material = ReadInspectorName(panel);
        var fields = new Dictionary<string, AutomationElement>(StringComparer.Ordinal);
        AddUvAxes(panel, fields, "Stretch", "stretch_u", "stretch_v");
        AddUvAxes(panel, fields, "Offset", "offset_u", "offset_v");
        var rotate = FindUvRow(panel, "Rotate");
        if (rotate.Length != 1)
        {
            throw new InvalidOperationException("Expected one numeric Rotate field in the material UV section.");
        }
        fields.Add("rotate", rotate[0]);
        return (new TextureInspector(material, fields), fields.ToDictionary(entry => entry.Key,
            entry => ParseEffectValue(ReadEditValue(entry.Value).TrimEnd('°').TrimEnd(), entry.Key)));
    }

    private static AutomationElement FindMaterialPanel(RenderWindow window)
    {
        var root = AutomationElement.FromHandle(window.Handle);
        var headers = root.FindAll(TreeScope.Descendants, VisibleText("UV"));
        var walker = TreeWalker.RawViewWalker;
        for (int index = 0; index < headers.Count; index++)
        {
            var panel = walker.GetParent(headers[index]);
            for (int level = 0; level < 5 && panel is not null; level++, panel = walker.GetParent(panel))
            {
                if (panel.FindAll(TreeScope.Descendants, VisibleText("Material Template")).Count == 1
                    && panel.FindAll(TreeScope.Descendants, VisibleText("UV")).Count == 1)
                {
                    return panel;
                }
            }
        }
        throw new InvalidOperationException("Select a surface material and show the material name and its global UV section. Collapse Map if needed.");
    }

    private static void AddUvAxes(AutomationElement panel, Dictionary<string, AutomationElement> fields,
        string label, string u, string v)
    {
        var edits = FindUvRow(panel, label);
        if (edits.Length != 2 || !HasUvAxis(edits[0], "X", "U") || !HasUvAxis(edits[1], "Y", "V"))
        {
            throw new InvalidOperationException($"Could not verify both editable axes of material UV {label}.");
        }
        fields.Add(u, edits[0]);
        fields.Add(v, edits[1]);
    }

    private static bool HasUvAxis(AutomationElement edit, string name, string alternative)
    {
        var group = TreeWalker.RawViewWalker.GetParent(edit);
        return group is not null && group.FindAll(TreeScope.Descendants, new OrCondition(VisibleText(name), VisibleText(alternative))).Count == 1;
    }

    private static AutomationElement[] FindUvRow(AutomationElement panel, string name)
    {
        var labels = panel.FindAll(TreeScope.Descendants, VisibleText(name));
        if (labels.Count != 1)
        {
            throw new InvalidOperationException($"Show the global UV {name} field in the Material Inspector.");
        }
        var bounds = labels[0].Current.BoundingRectangle;
        return panel.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
            new PropertyCondition(AutomationElement.IsEnabledProperty, true))).Cast<AutomationElement>()
            .Where(edit =>
            {
                var input = edit.Current.BoundingRectangle;
                return !input.IsEmpty && input.Left > bounds.Right && Math.Abs((input.Top + input.Bottom - bounds.Top - bounds.Bottom) / 2) <= 8;
            }).OrderBy(edit => edit.Current.BoundingRectangle.Left).ToArray();
    }

    private static AutomationElement? FindMaterialPickerButton(RenderWindow window, PlacementViewport viewport)
    {
        if (window.Version?.StartsWith("3.2.", StringComparison.Ordinal) != true)
        {
            return null;
        }
        var root = AutomationElement.FromHandle(window.Handle);
        var candidates = Walk(root, TreeWalker.RawViewWalker, 12, 2000, editorOnly: true).Nodes
            .Select(node => node.Element).Where(element =>
            {
                var info = element.Current;
                var bounds = info.BoundingRectangle;
                return !info.IsOffscreen && info.ControlType == ControlType.Custom && !bounds.IsEmpty
                    && Math.Abs(bounds.Width - bounds.Height) <= 1 && bounds.Width is >= 19 and <= 36
                    && (bounds.Left - viewport.Bounds.Left) / bounds.Width is >= 3.73 and <= 3.80
                    && (bounds.Top - viewport.Bounds.Top) / bounds.Height is >= 0.37 and <= 0.45;
            }).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }
}
