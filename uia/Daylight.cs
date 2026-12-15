using System.Globalization;
using System.Windows.Automation;

internal static partial class Program
{
    private static object ReadSunlight(RenderWindow window)
    {
        var state = ReadScenes(window);
        return new { window = WindowInfo(window), project_title = state.ProjectTitle,
            active_scene = state.ActiveScene, intensity = ReadStable(() => ReadIntensity(FindIntensityField(window))) };
    }

    private static object SetSunlight(RenderWindow window, string expectedTitle, string expectedProject,
        string expectedScene, string requested)
    {
        if (!decimal.TryParse(requested, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal intensity)
            || intensity < 0)
        {
            throw new InvalidOperationException("Sunlight Intensity requires a nonnegative decimal value.");
        }
        var state = ReadScenes(window);
        if (window.Title != expectedTitle || state.ProjectTitle != expectedProject || state.ActiveScene != expectedScene)
        {
            throw new InvalidOperationException("The D5 window, project, or active scene changed. Read the current state again.");
        }
        var field = FindIntensityField(window);
        decimal previous = ReadIntensity(field);
        if (previous != intensity)
        {
            var inputFormat = ReadEditValue(field).Contains(',') ? CultureInfo.GetCultureInfo("ru-RU") : CultureInfo.InvariantCulture;
            ForegroundInput.ReplaceEdit(InputHandle(window), field, intensity.ToString(inputFormat));
        }
        var after = ReadScenes(window);
        decimal current = ReadStable(() => ReadIntensity(FindIntensityField(window)));
        if (after.ProjectTitle != expectedProject || after.ActiveScene != expectedScene || current != intensity)
        {
            throw new InvalidOperationException($"D5 reports Sunlight Intensity {current.ToString(CultureInfo.InvariantCulture)}. Check the field and the active scene before retrying.");
        }
        return new { project_title = after.ProjectTitle, active_scene = after.ActiveScene,
            previous_intensity = previous, intensity = current, verified = true };
    }

    private static AutomationElement FindIntensityField(RenderWindow window)
    {
        var root = AutomationElement.FromHandle(window.Handle);
        var labels = root.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.NameProperty, "Sunlight Intensity", PropertyConditionFlags.IgnoreCase),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
        if (labels.Count != 1)
        {
            throw new InvalidOperationException("Open Environment → Sky Light and expand the Geo Sky settings until Sunlight Intensity is visible.");
        }
        var walker = TreeWalker.RawViewWalker;
        var label = labels[0];
        var labelRow = walker.GetParent(label);
        if (labelRow is null)
        {
            throw new InvalidOperationException("D5 did not expose a row for Sunlight Intensity.");
        }
        var labelBounds = labelRow.Current.BoundingRectangle;
        var next = walker.GetNextSibling(labelRow);
        if (next is null)
        {
            throw new InvalidOperationException("D5 did not expose a field below Sunlight Intensity.");
        }
        var bounds = next.Current.BoundingRectangle;
        var between = bounds.Top - labelBounds.Bottom;
        if (bounds.IsEmpty || Math.Abs(bounds.Left - labelBounds.Left) > 30 || between is < -3 or > 45)
        {
            throw new InvalidOperationException("Could not reliably match the edit field to Sunlight Intensity.");
        }
        var edit = next.FindAll(TreeScope.Element | TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
        if (edit.Count != 1 || !edit[0].Current.IsEnabled)
        {
            throw new InvalidOperationException("Sunlight Intensity did not expose one enabled edit field.");
        }
        return edit[0];
    }

    private static string ReadEditValue(AutomationElement edit)
    {
        if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out object pattern))
        {
            throw new InvalidOperationException("D5 did not expose the current edit value.");
        }
        return ((ValuePattern)pattern).Current.Value.Trim();
    }

    private static decimal ReadIntensity(AutomationElement edit)
    {
        var value = ReadEditValue(edit).Replace(',', '.');
        return decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var intensity)
            ? intensity : throw new InvalidOperationException("D5 did not display a numeric sunlight intensity.");
    }
}
