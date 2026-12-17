using System.Windows.Automation;

internal static partial class Program
{
    private static AutomationElement? FindAssetLibrary(RenderWindow window)
    {
        var host = AutomationElement.FromHandle(InputHandle(window));
        var libraries = host.FindAll(TreeScope.Children, new AndCondition(
            new PropertyCondition(AutomationElement.ClassNameProperty, "LibraryWidget"),
            new PropertyCondition(AutomationElement.ProcessIdProperty, window.Pid),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
        if (libraries.Count > 1)
        {
            throw new InvalidOperationException("D5 exposed multiple Assets windows. Close the extra library and retry.");
        }
        return libraries.Count == 0 ? null : libraries[0];
    }

    private static object SearchAssets(RenderWindow window, string title, string project, string scene, string query)
    {
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        var library = FindAssetLibrary(window);
        if (library is null)
        {
            var editor = InputHandle(window);
            var options = AutomationElement.FromHandle(window.Handle).FindAll(TreeScope.Descendants, VisibleText("Assets"));
            if (options.Count != 1)
            {
                throw new InvalidOperationException("Open the Assets library in D5 before searching.");
            }
            ForegroundInput.Activate(editor);
            ForegroundInput.ClickElement(editor, options[0]);
            library = WaitFor(() => FindAssetLibrary(window), "D5 did not open the Assets library.");
        }
        var handle = new nint(library.Current.NativeWindowHandle);
        ForegroundInput.Activate(handle);
        var edit = FindAssetSearch(library);
        if (edit is null)
        {
            if (library.FindAll(TreeScope.Descendants, VisibleText("All Model")).Count != 1)
            {
                var modelTabs = library.FindAll(TreeScope.Descendants, VisibleText("Model")).Cast<AutomationElement>()
                    .Where(element => element.Current.BoundingRectangle.Top - library.Current.BoundingRectangle.Top is >= 55 and <= 110)
                    .ToArray();
                if (modelTabs.Length != 1)
                {
                    throw new InvalidOperationException("The D5 Assets Model tab is unavailable.");
                }
                ForegroundInput.ClickElement(handle, modelTabs[0]);
            }
            var target = WaitFor(() => FindAssetSearchButton(library), "Could not identify the Assets search button in the Model tab.");
            if (string.Equals(target.Current.Name.Trim(), query, StringComparison.OrdinalIgnoreCase))
            {
                return new { query, submitted = true, project_title = project,
                    next = "Read d5_get_asset_results for the current Model results." };
            }
            var searchBar = FindAssetSearchBar(library, target);
            ForegroundInput.ClickLibrarySearch(handle, searchBar.Current.BoundingRectangle);
            edit = WaitFor(() => FindAssetSearch(library), "The D5 Assets search field did not open.");
        }
        ForegroundInput.ReplaceEdit(handle, edit, query, preferAccessibleFocus: true);
        return new { query, submitted = true, project_title = project,
            next = "Read d5_get_asset_results after D5 loads the results." };
    }

    private static AutomationElement FindAssetSearchBar(AutomationElement library, AutomationElement label)
    {
        var walker = TreeWalker.RawViewWalker;
        var origin = library.Current.BoundingRectangle;
        var labelBounds = label.Current.BoundingRectangle;
        var bar = walker.GetParent(label);
        for (int step = 0; step < 5 && bar is not null; step++, bar = walker.GetParent(bar))
        {
            var bounds = bar.Current.BoundingRectangle;
            if (!bounds.IsEmpty && bounds.Left - origin.Left is >= 0 and <= 40
                && bounds.Top - origin.Top is >= 130 and <= 175 && bounds.Width is >= 105 and <= 200
                && bounds.Height is >= 24 and <= 48 && bounds.Contains(labelBounds))
            {
                return bar;
            }
        }
        throw new InvalidOperationException("Could not verify the search bar around the visible query in D5 Assets.");
    }

    private static void CloseSearchOverlay(AutomationElement library, nint handle)
    {
        if (FindAssetSearch(library) is not null)
        {
            ForegroundInput.Escape(handle);
            Thread.Sleep(180);
        }
    }

    private static object CloseAssets(RenderWindow window, string title, string project, string scene)
    {
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        var library = FindAssetLibrary(window);
        if (library is not null)
        {
            if (library.TryGetCurrentPattern(WindowPattern.Pattern, out object pattern))
            {
                ((WindowPattern)pattern).Close();
            }
            else
            {
                ForegroundInput.CloseLibrary(new nint(library.Current.NativeWindowHandle), window.Pid);
            }
            if (!SpinWait.SpinUntil(() => ReadStable(() => FindAssetLibrary(window)) is null, 1300))
            {
                throw new InvalidOperationException("D5 kept the Assets window open. The editor remains open.");
            }
        }
        CheckEffectContext(window, ReadScenes(window), title, project, scene);
        return new { library_closed = true, project_title = project, active_scene = EmptyScene(scene) };
    }

    private static AutomationElement? FindAssetSearchButton(AutomationElement library)
    {
        var placeholder = library.FindAll(TreeScope.Descendants, VisibleText("Search Assets"));
        if (placeholder.Count == 1)
        {
            return placeholder[0];
        }
        // After a search the same button shows the previous term in the upper-left sidebar.
        var origin = library.Current.BoundingRectangle;
        var labels = library.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)))
            .Cast<AutomationElement>().Where(element =>
            {
                var info = element.Current;
                var bounds = info.BoundingRectangle;
                return !string.IsNullOrWhiteSpace(info.Name) && !bounds.IsEmpty
                    && bounds.Left - origin.Left is >= 20 and <= 90 && bounds.Top - origin.Top is >= 145 and <= 183;
            }).ToArray();
        return labels.Length == 1 ? labels[0] : null;
    }

    private static AutomationElement? FindAssetSearch(AutomationElement library)
    {
        var edits = library.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
        var matches = edits.Cast<AutomationElement>().Where(edit => edit.Current.Name.Contains(
            "categories for searching", StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static object ReadAssetResults(RenderWindow window, string query)
    {
        var library = FindAssetLibrary(window) ?? throw new InvalidOperationException("Open the D5 Assets library first.");
        var bounds = library.Current.BoundingRectangle;
        var results = ReadStable(() => FindAssetCards(library, query).Take(30).Select(card => new
        {
            name = card.Name,
            access = CardAccess(card.Element),
        }).ToArray());
        return new { window = WindowInfo(window), query, results, library_width = bounds.Width,
            coverage = "Visible model cards exposed by D5. Scroll the library to see further results." };
    }

    private sealed record AssetCard(string Name, AutomationElement Element);

    private static IEnumerable<AssetCard> FindAssetCards(AutomationElement library, string query)
    {
        var elements = library.FindAll(TreeScope.Descendants, new AndCondition(
            new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
        var walker = TreeWalker.RawViewWalker;
        var unique = new HashSet<AutomationElement>();
        foreach (AutomationElement element in elements)
        {
            var info = element.Current;
            string name = info.ControlType == ControlType.Text ? info.Name.Trim() :
                element.TryGetCurrentPattern(ValuePattern.Pattern, out object pattern) ?
                    ((ValuePattern)pattern).Current.Value.Trim() : "";
            if (!name.Contains(query, StringComparison.OrdinalIgnoreCase) || info.BoundingRectangle.IsEmpty)
            {
                continue;
            }
            var labelBounds = info.BoundingRectangle;
            var parent = walker.GetParent(element);
            for (int step = 0; step < 5 && parent is not null; step++, parent = walker.GetParent(parent))
            {
                var bounds = parent.Current.BoundingRectangle;
                if (!bounds.IsEmpty && bounds.Width is >= 75 and <= 360 && bounds.Height is >= 75 and <= 400
                    && bounds.Top <= labelBounds.Top - 45 && bounds.Contains(labelBounds))
                {
                    if (unique.Add(parent))
                    {
                        yield return new AssetCard(name, parent);
                    }
                    break;
                }
            }
        }
    }

    private static string CardAccess(AutomationElement card)
    {
        var children = Walk(card, TreeWalker.RawViewWalker, 6, 80).Nodes;
        var names = children.Select(node => node.Element.Current.Name.Trim());
        return names.Any(name => name is "PRO" or "D5 Pro" or "Subscribe" or "Buy") ? "restricted" : "unconfirmed";
    }

    private static T WaitFor<T>(Func<T?> read, string message) where T : class
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (ReadStable(read) is T result)
            {
                return result;
            }
            Thread.Sleep(150);
        }
        throw new InvalidOperationException(message);
    }
}
