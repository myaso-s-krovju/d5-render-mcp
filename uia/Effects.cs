using System.Globalization;
using System.Windows.Automation;

internal static partial class Program
{
    private const NumberStyles EffectNumber = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    private static string EffectLabel(string field) => field switch
    {
        "exposure" => "Exposure",
        "exposure_compensation" => "Exposure Compensation",
        "highlight" => "Highlight",
        _ => throw new InvalidOperationException("Unknown D5 Effect field."),
    };

    private static object ReadEffectValue(RenderWindow window, string field)
    {
        string label = EffectLabel(field);
        var state = ReadScenes(window);
        decimal value = ReadStable(() => ParseEffectValue(ReadEditValue(FindEffectEdit(window, label)), label));
        return new { window = WindowInfo(window), project_title = state.ProjectTitle,
            active_scene = state.ActiveScene, field, label, value };
    }

    private static object SetEffectValue(RenderWindow window, string expectedTitle, string expectedProject,
        string expectedScene, string field, string requested)
    {
        string label = EffectLabel(field);
        decimal target = ParseEffectValue(requested, label);
        var before = ReadScenes(window);
        CheckEffectContext(window, before, expectedTitle, expectedProject, expectedScene);

        var edit = ReadStable(() => FindEffectEdit(window, label));
        string displayed = ReadEditValue(edit);
        decimal previous = ParseEffectValue(displayed, label);
        if (previous != target)
        {
            nint handle = PrepareEffectInput(window, expectedTitle, expectedProject, expectedScene);
            edit = ReadStable(() => FindEffectEdit(window, label));
            if (ParseEffectValue(ReadEditValue(edit), label) != previous)
            {
                throw new InvalidOperationException($"{label} changed before input. Read its current value again.");
            }
            var inputFormat = displayed.Contains(',') ? CultureInfo.GetCultureInfo("ru-RU") : CultureInfo.InvariantCulture;
            ForegroundInput.ReplaceEdit(handle, edit, target.ToString(inputFormat));
        }

        var after = ReadScenes(window);
        CheckEffectContext(window, after, expectedTitle, expectedProject, expectedScene);
        decimal value = ReadStable(() => ParseEffectValue(ReadEditValue(FindEffectEdit(window, label)), label));
        if (value != target)
        {
            throw new InvalidOperationException($"D5 displays {label} {value.ToString(CultureInfo.InvariantCulture)}. Check the actual value before retrying.");
        }
        return new { project_title = after.ProjectTitle, active_scene = after.ActiveScene,
            field, label, previous_value = previous, value, verified = true };
    }

    private static object SetAutoExposure(RenderWindow window, string expectedTitle, string expectedProject,
        string expectedScene, bool enabled)
    {
        var before = ReadScenes(window);
        CheckEffectContext(window, before, expectedTitle, expectedProject, expectedScene);
        bool previous = ReadStable(() => ReadAutoExposure(FindEffectPanel(window)));
        if (previous != enabled)
        {
            nint handle = PrepareEffectInput(window, expectedTitle, expectedProject, expectedScene);
            var panel = FindEffectPanel(window);
            if (ReadAutoExposure(panel) != previous)
            {
                throw new InvalidOperationException("Auto Exposure changed before input. Read the Effect panel again.");
            }
            var row = FindEffectRow(panel, previous ? "Exposure Compensation" : "Exposure");
            var toggle = TreeWalker.RawViewWalker.GetNextSibling(row);
            var bounds = row.Current.BoundingRectangle;
            var toggleBounds = toggle?.Current.BoundingRectangle ?? System.Windows.Rect.Empty;
            if (toggle is null || bounds.IsEmpty || toggleBounds.IsEmpty || toggleBounds.Width is < 15 or > 60
                || Math.Abs(toggleBounds.Top - bounds.Top) > 3 || Math.Abs(toggleBounds.Height - bounds.Height) > 3
                || toggleBounds.Left - bounds.Right is < 0 or > 20)
            {
                throw new InvalidOperationException("D5 did not expose a distinct Auto Exposure button beside the exposure field.");
            }
            ForegroundInput.ClickElement(handle, toggle);
        }

        var after = ReadScenes(window);
        CheckEffectContext(window, after, expectedTitle, expectedProject, expectedScene);
        bool current = ReadStable(() => ReadAutoExposure(FindEffectPanel(window)));
        if (current != enabled)
        {
            throw new InvalidOperationException("D5 did not confirm the requested Auto Exposure mode. Inspect the Effect panel before retrying.");
        }
        return new { project_title = after.ProjectTitle, active_scene = after.ActiveScene,
            previous_auto_exposure = previous, auto_exposure = current, verified = true };
    }

    private static bool ReadAutoExposure(AutomationElement panel)
    {
        int manual = panel.FindAll(TreeScope.Descendants, VisibleText("Exposure")).Count;
        int automatic = panel.FindAll(TreeScope.Descendants, VisibleText("Exposure Compensation")).Count;
        return (manual, automatic) switch
        {
            (1, 0) => false,
            (0, 1) => true,
            _ => throw new InvalidOperationException("Could not identify the exposure mode under Effect → Post-processing."),
        };
    }

    private static nint PrepareEffectInput(RenderWindow window, string expectedTitle, string expectedProject,
        string expectedScene)
    {
        nint handle = InputHandle(window);
        ForegroundInput.Activate(handle);
        CheckEffectContext(window, ReadScenes(window), expectedTitle, expectedProject, expectedScene);
        return handle;
    }

    private static void CheckEffectContext(RenderWindow window, SceneState state, string expectedTitle,
        string expectedProject, string expectedScene)
    {
        bool sceneMatches = string.IsNullOrEmpty(expectedScene) ? state.Rows.Count == 0 : state.ActiveScene == expectedScene;
        if (window.Title != expectedTitle || state.ProjectTitle != expectedProject || !sceneMatches)
        {
            throw new InvalidOperationException("The D5 window, project, or active scene did not match. Read d5_list_scenes before editing.");
        }
    }

    private static AutomationElement FindEffectPanel(RenderWindow window)
    {
        var root = AutomationElement.FromHandle(window.Handle);
        var headings = root.FindAll(TreeScope.Descendants, VisibleText("Post-processing"));
        var walker = TreeWalker.RawViewWalker;
        var headerRow = headings.Count == 1 ? walker.GetParent(headings[0]) : null;
        var panel = headerRow is null ? null : walker.GetParent(headerRow);
        if (panel is null)
        {
            throw new InvalidOperationException("Open Effect → Post-processing and bring its heading and the target field into view.");
        }
        return panel;
    }

    private static AutomationElement FindEffectRow(AutomationElement panel, string label)
    {
        var walker = TreeWalker.RawViewWalker;
        var labels = panel.FindAll(TreeScope.Descendants, VisibleText(label));
        if (labels.Count != 1)
        {
            if (label == "Exposure" && panel.FindAll(TreeScope.Descendants, VisibleText("Exposure Compensation")).Count == 1)
            {
                throw new InvalidOperationException("Auto Exposure is on. Use exposure_compensation or turn Auto Exposure off for manual Exposure.");
            }
            throw new InvalidOperationException($"Show exactly one visible {label} field under Effect → Post-processing.");
        }

        // Qt can expose the label either directly in the section or inside a row.
        var parent = walker.GetParent(labels[0]);
        var labelRow = parent?.Equals(panel) == true ? labels[0] : parent;
        var fieldRow = labelRow is null ? null : walker.GetNextSibling(labelRow);
        if (labelRow is null || fieldRow is null)
        {
            throw new InvalidOperationException($"D5 did not expose a field below {label}.");
        }
        var labelBounds = labelRow.Current.BoundingRectangle;
        var fieldBounds = fieldRow.Current.BoundingRectangle;
        if (labelBounds.IsEmpty || fieldBounds.IsEmpty || Math.Abs(fieldBounds.Left - labelBounds.Left) > 30
            || fieldBounds.Top - labelBounds.Bottom is < -3 or > 45)
        {
            throw new InvalidOperationException($"Could not reliably match an edit control to {label}.");
        }
        return fieldRow;
    }

    private static AutomationElement FindEffectEdit(RenderWindow window, string label)
    {
        var fieldRow = FindEffectRow(FindEffectPanel(window), label);
        var edits = fieldRow.FindAll(TreeScope.Element | TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
            new PropertyCondition(AutomationElement.IsEnabledProperty, true)));
        if (edits.Count != 1)
        {
            throw new InvalidOperationException($"{label} did not expose one enabled, visible edit control.");
        }
        return edits[0];
    }

    private static decimal ParseEffectValue(string value, string label) =>
        decimal.TryParse(value.Replace(',', '.'), EffectNumber, CultureInfo.InvariantCulture, out var number)
            ? number : throw new InvalidOperationException($"Expected a decimal value for {label}. D5 displayed or received '{value}'.");
}
