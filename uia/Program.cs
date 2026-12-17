using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Automation;

internal static partial class Program
{
    private static readonly HashSet<string> RenderProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "D5Render", "D5_Render", "D5_Launcher", "D5_Immerse", "D5RenderEditor", "D5Render-Win64-Shipping",
    };

    private static readonly HashSet<string> ScenePanelLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "Scene List", "Scenes", "Список сцен", "Сцены", "场景列表",
    };

    private sealed record RenderWindow(int Pid, string Title, string ProcessName, nint Handle, string? Version);
    private sealed record TreeNode(AutomationElement Element, int Depth, int? Parent);
    private sealed record ElementTree(List<TreeNode> Nodes, bool Truncated);
    private sealed record SceneRow(AutomationElement Element, string Name, bool Offscreen);
    private sealed record SceneState(string ProjectTitle, List<SceneRow> Rows, string? ActiveScene);

    [MTAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        ForegroundInput.UsePhysicalCoordinates();
        try
        {
            object result = args[0] switch
            {
                "status" => new { windows = FindWindows().Select(WindowInfo).ToArray() },
                "inspect" => Inspect(ResolveWindow(ParsePid(args[1])), int.Parse(args[2]), int.Parse(args[3])),
                "scenes" => ListScenes(ResolveWindow(ParsePid(args[1]))),
                "select" => SelectScene(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4]),
                "sunlight" => ReadSunlight(ResolveWindow(ParsePid(args[1]))),
                "set-sunlight" => SetSunlight(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5]),
                "effect-value" => ReadEffectValue(ResolveWindow(ParsePid(args[1])), args[2]),
                "set-effect-value" => SetEffectValue(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5], args[6]),
                "set-auto-exposure" => SetAutoExposure(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], bool.Parse(args[5])),
                "search-assets" => SearchAssets(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5]),
                "asset-results" => ReadAssetResults(ResolveWindow(ParsePid(args[1])), args[2]),
                "close-assets" => CloseAssets(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4]),
                "pick-material" => PickMaterial(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5], args[6], args[7]),
                "material-uv" => ReadMaterialUv(ResolveWindow(ParsePid(args[1]))),
                "set-material-uv" => SetMaterialUv(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5], args[6], args[7]),
                "library-preview" => ReadAssetLibraryImage(ResolveWindow(ParsePid(args[1]))),
                "placement-status" => ReadPlacementStatus(ResolveWindow(ParsePid(args[1])), args[2]),
                "arm-asset" => ArmAsset(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5], args[6], args[7], args[8]),
                "place-model" => PlaceArmedModel(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5], args[6], args[7], args[8], int.Parse(args[9])),
                "viewport-preview" => ReadViewportImage(ResolveWindow(ParsePid(args[1]))),
                "object-location" => ReadObjectLocation(ResolveWindow(ParsePid(args[1]))),
                "move-object" => MoveObject(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5], args[6], args[7]),
                "object-rotation" => ReadObjectRotation(ResolveWindow(ParsePid(args[1]))),
                "rotate-object" => RotateObject(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5], args[6], args[7]),
                "object-size" => ReadObjectSize(ResolveWindow(ParsePid(args[1]))),
                "select-object" => SelectObject(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5]),
                "set-object-size" => SetObjectSize(ResolveWindow(ParsePid(args[1])), args[2], args[3], args[4], args[5], args[6], args[7]),
                _ => throw new InvalidOperationException("Unknown D5 UI Automation operation."),
            };
            Console.WriteLine(JsonSerializer.Serialize(result));
            return 0;
        }
        catch (Exception exception)
        {
            var message = string.IsNullOrWhiteSpace(exception.Message)
                ? $"D5 UI Automation returned {exception.GetType().Name}. Read the current state before retrying."
                : exception.Message;
            Console.WriteLine(JsonSerializer.Serialize(new { error = message }));
            return 1;
        }
    }

    private static int? ParsePid(string value) => string.IsNullOrEmpty(value) ? null : int.Parse(value);

    private static List<RenderWindow> FindWindows()
    {
        var windows = new List<RenderWindow>();
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (!RenderProcessNames.Contains(process.ProcessName))
                    {
                        continue;
                    }
                    var handle = process.MainWindowHandle;
                    if (handle == 0)
                    {
                        continue;
                    }
                    var selected = AutomationElement.FromHandle(handle).Current;
                    if (selected.ClassName is "CustMousePointer" or "LibraryWidget" or "D5CustomMask")
                    {
                        handle = ForegroundInput.FindMainWindow(process.Id);
                        if (handle == 0)
                        {
                            continue;
                        }
                        selected = AutomationElement.FromHandle(handle).Current;
                    }
                    windows.Add(new RenderWindow(process.Id, selected.Name,
                        process.ProcessName, handle, ReadD5Version(process)));
                }
                catch (Exception exception) when (exception is InvalidOperationException or ElementNotAvailableException
                    or System.ComponentModel.Win32Exception)
                {
                    // A process can exit during enumeration.
                }
            }
        }
        return windows;
    }

    private static string? ReadD5Version(Process process)
    {
        try
        {
            var executable = process.MainModule?.FileName;
            var directory = executable is null ? null : new FileInfo(executable).Directory;
            for (int level = 0; level < 4 && directory is not null; level++, directory = directory.Parent)
            {
                var versionFile = new FileInfo(Path.Combine(directory.FullName, "version.dat"));
                if (!versionFile.Exists || versionFile.Length > 256)
                {
                    continue;
                }
                var version = Regex.Match(File.ReadAllText(versionFile.FullName), @"\b[0-9]{1,6}(?:\.[0-9]{1,6}){3}\b");
                return version.Success ? version.Value : null;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Version is optional when the process exits or Windows denies access.
        }
        return null;
    }

    private static object WindowInfo(RenderWindow window) => new
    {
        pid = window.Pid,
        title = window.Title,
        process = window.ProcessName,
        d5_version = window.Version,
        foreground = ForegroundInput.IsForeground(InputHandle(window)),
    };

    private static nint InputHandle(RenderWindow window)
    {
        var root = AutomationElement.FromHandle(window.Handle);
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ClassNameProperty, "CExternalWindow"),
            new PropertyCondition(AutomationElement.ProcessIdProperty, window.Pid));
        var hosts = root.FindAll(TreeScope.Children, condition);
        if (hosts.Count == 1 && hosts[0].Current.NativeWindowHandle != 0)
        {
            return new nint(hosts[0].Current.NativeWindowHandle);
        }
        return window.Handle;
    }

    private static RenderWindow ResolveWindow(int? pid)
    {
        var windows = FindWindows().Where(window => pid is null || window.Pid == pid).ToList();
        return windows.Count switch
        {
            1 => windows[0],
            0 => throw new InvalidOperationException("Open D5 Render in the same Windows session, then call d5_status."),
            _ => throw new InvalidOperationException("Multiple D5 Render windows are open. Supply the PID from d5_status."),
        };
    }

    private static ElementTree Walk(AutomationElement root, TreeWalker walker, int maxDepth, int maxNodes,
        bool editorOnly = false)
    {
        var nodes = new List<TreeNode> { new(root, 0, null) };
        for (int index = 0; index < nodes.Count; index++)
        {
            TreeNode node = nodes[index];
            if (node.Depth >= maxDepth)
            {
                continue;
            }
            for (var child = walker.GetFirstChild(node.Element); child is not null;
                 child = walker.GetNextSibling(child))
            {
                if (editorOnly && node.Depth <= 2 && child.Current.ClassName == "LibraryWidget")
                {
                    continue;
                }
                if (nodes.Count >= maxNodes)
                {
                    return new ElementTree(nodes, true);
                }
                nodes.Add(new TreeNode(child, node.Depth + 1, index));
            }
        }
        return new ElementTree(nodes, false);
    }

    private static object Inspect(RenderWindow window, int depth, int maxNodes)
    {
        var root = AutomationElement.FromHandle(window.Handle);
        var tree = Walk(root, TreeWalker.RawViewWalker, depth, maxNodes);
        return new
        {
            window = WindowInfo(window),
            truncated = tree.Truncated,
            max_depth = depth,
            elements = tree.Nodes.Select((node, index) =>
            {
                var info = node.Element.Current;
                var bounds = info.BoundingRectangle;
                return new
                {
                    index,
                    parent = node.Parent,
                    depth = node.Depth,
                    name = info.Name,
                    type = info.ControlType.ProgrammaticName,
                    automation_id = info.AutomationId,
                    native_handle = info.NativeWindowHandle,
                    class_name = info.ClassName,
                    framework = info.FrameworkId,
                    offscreen = info.IsOffscreen,
                    enabled = info.IsEnabled,
                    bounds = bounds.IsEmpty ? null : new { x = bounds.X, y = bounds.Y, width = bounds.Width, height = bounds.Height },
                    invoke = node.Element.TryGetCurrentPattern(InvokePattern.Pattern, out _),
                    selection_item = node.Element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _),
                    scene_value = info.ControlType == ControlType.Edit && info.AutomationId.Contains(".scene.", StringComparison.Ordinal)
                        && node.Element.TryGetCurrentPattern(ValuePattern.Pattern, out object pattern)
                        ? ((ValuePattern)pattern).Current.Value : null,
                };
            }).ToArray(),
        };
    }

    private static T ReadStable<T>(Func<T> operation)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return operation();
            }
            catch (ElementNotAvailableException) when (attempt < 2)
            {
                Thread.Sleep(180);
            }
        }
    }

    private static SceneState ReadScenes(RenderWindow window) => ReadStable(() => ReadSceneTree(window));

    private static SceneState ReadSceneTree(RenderWindow window)
    {
        var root = AutomationElement.FromHandle(window.Handle);
        var tree = Walk(root, TreeWalker.RawViewWalker, 16, 2000, editorOnly: true);
        if (tree.Truncated)
        {
            throw new InvalidOperationException("The D5 control tree exceeded the scene search limit.");
        }
        string project = ReadProjectTitle(window, tree);
        var panels = tree.Nodes.Select(entry => entry.Element).Where(element =>
        {
            var info = element.Current;
            if (info.IsOffscreen)
            {
                return false;
            }
            if (UsesLegacyQt(window))
            {
                return info.ControlType == ControlType.Custom && ScenePanelLabels.Any(heading =>
                    info.Name.Equals(heading, StringComparison.OrdinalIgnoreCase)
                    || info.Name.StartsWith(heading + " ", StringComparison.OrdinalIgnoreCase));
            }
            return info.AutomationId.EndsWith(".scene", StringComparison.Ordinal)
                && info.AutomationId.Contains(".main-container.", StringComparison.Ordinal);
        }).ToList();
        if (panels.Count != 1)
        {
            throw new InvalidOperationException("Could not identify one D5 Scene List. Open the panel and inspect the window.");
        }

        var panel = panels[0];
        var panelTree = Walk(panel, TreeWalker.RawViewWalker, 13, 1500);
        if (panelTree.Truncated || !panelTree.Nodes.Any(entry => ScenePanelLabels.Contains(entry.Element.Current.Name.Trim())))
        {
            throw new InvalidOperationException("D5 did not expose a recognizable Scene List through Windows UI Automation.");
        }
        var rows = new List<SceneRow>();
        foreach (var node in panelTree.Nodes)
        {
            if (node.Element.Current.ControlType == ControlType.Edit &&
                node.Element.TryGetCurrentPattern(ValuePattern.Pattern, out object pattern))
            {
                var name = ((ValuePattern)pattern).Current.Value.Trim();
                if (name.Length > 0)
                {
                    rows.Add(new SceneRow(node.Element, name, node.Element.Current.IsOffscreen));
                }
            }
        }
        return new SceneState(project, rows, FindActiveScene(window, tree, panel, rows));
    }

    private static bool UsesLegacyQt(RenderWindow window) =>
        window.Version?.StartsWith("2.11.", StringComparison.Ordinal) == true;

    private static string ReadProjectTitle(RenderWindow window, ElementTree tree)
    {
        if (UsesLegacyQt(window))
        {
            var title = ReadLegacyTitle(tree);
            if (!string.IsNullOrWhiteSpace(title))
            {
                return title;
            }
        }
        else
        {
            var document = tree.Nodes.Select(entry => entry.Element).FirstOrDefault(element =>
            {
                var info = element.Current;
                return info.ControlType == ControlType.Document && !info.IsOffscreen
                    && info.AutomationId.EndsWith(".D5WebView.QObject", StringComparison.Ordinal);
            });
            var title = document?.Current.Name;
            if (!string.IsNullOrWhiteSpace(title))
            {
                return title;
            }
        }
        if (tree.Nodes.Any(entry => entry.Element.Current.ClassName == "D5FusionWrapper"))
        {
            throw new InvalidOperationException("D5 exposed its editor shell but did not expose a project document with a title through Windows UI Automation. Verify the opened view and D5 version.");
        }
        throw new InvalidOperationException("Open a D5 Render project before using scene commands.");
    }

    private static string? ReadLegacyTitle(ElementTree tree)
    {
        var main = Enumerable.Range(0, tree.Nodes.Count).Where(index =>
        {
            var info = tree.Nodes[index].Element.Current;
            return info.ControlType == ControlType.Custom && info.Name == "Main" && !info.IsOffscreen;
        }).ToList();
        if (main.Count != 1)
        {
            return null;
        }
        var mainBounds = tree.Nodes[main[0]].Element.Current.BoundingRectangle;
        var header = Enumerable.Range(0, tree.Nodes.Count).Where(index => tree.Nodes[index].Parent == main[0])
            .Where(index =>
            {
                var bounds = tree.Nodes[index].Element.Current.BoundingRectangle;
                return !bounds.IsEmpty && Math.Abs(bounds.Top - mainBounds.Top) <= 2
                    && bounds.Width >= mainBounds.Width * 0.9 && bounds.Height is >= 25 and <= 80;
            }).ToList();
        if (header.Count != 1)
        {
            return null;
        }
        var leftControls = Enumerable.Range(0, tree.Nodes.Count).Where(index => tree.Nodes[index].Parent == header[0])
            .Where(index =>
            {
                var bounds = tree.Nodes[index].Element.Current.BoundingRectangle;
                return !bounds.IsEmpty && bounds.Left >= mainBounds.Left && bounds.Left <= mainBounds.Left + 120;
            }).ToHashSet();
        var names = tree.Nodes.Where(node => node.Parent is int parent && leftControls.Contains(parent))
            .Select(node => node.Element.Current)
            .Where(info => info.ControlType == ControlType.Text && !info.IsOffscreen && !string.IsNullOrWhiteSpace(info.Name))
            .Select(info => info.Name.Trim()).Distinct(StringComparer.Ordinal).ToList();
        return names.Count == 1 ? names[0] : null;
    }

    private static string? FindActiveScene(RenderWindow window, ElementTree tree, AutomationElement panel, List<SceneRow> rows)
    {
        if (rows.Count == 0)
        {
            return null;
        }
        var panelRight = panel.Current.BoundingRectangle.Right;
        var display = tree.Nodes.Where(node =>
        {
            var info = node.Element.Current;
            return node.Parent is not null && info.ProcessId == window.Pid && !info.IsOffscreen
                && info.ControlType == ControlType.Text && info.Name is "Display" or "显示" or "Отображение"
                && info.BoundingRectangle.Left >= panelRight;
        }).ToList();
        if (display.Count != 1)
        {
            return null;
        }

        var displayControl = tree.Nodes[display[0].Parent!.Value];
        var displayBounds = displayControl.Element.Current.BoundingRectangle;
        var previousControl = Enumerable.Range(0, tree.Nodes.Count)
            .Where(index => tree.Nodes[index].Parent == displayControl.Parent)
            .Select(index => (Index: index, Bounds: tree.Nodes[index].Element.Current.BoundingRectangle))
            .Where(candidate => !candidate.Bounds.IsEmpty && candidate.Bounds.Right <= displayBounds.Left
                && Math.Abs(candidate.Bounds.Top - displayBounds.Top) <= 2)
            .OrderByDescending(candidate => candidate.Bounds.Right)
            .Select(candidate => (int?)candidate.Index)
            .FirstOrDefault();
        if (previousControl is null)
        {
            return null;
        }

        var sceneNames = rows.Select(row => row.Name).ToHashSet(StringComparer.Ordinal);
        var matches = tree.Nodes.Where(node => node.Parent == previousControl)
            .Select(node => node.Element.Current)
            .Where(info => !info.IsOffscreen && info.ControlType == ControlType.Text && sceneNames.Contains(info.Name.Trim()))
            .Select(info => info.Name.Trim()).Distinct(StringComparer.Ordinal).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static object ListScenes(RenderWindow window)
    {
        var state = ReadScenes(window);
        return new
        {
            window = WindowInfo(window),
            project_title = state.ProjectTitle,
            active_scene = state.ActiveScene,
            coverage = "Rows exposed by the D5 Scene List. Scroll or expand groups in D5 for additional rows.",
            scenes = state.Rows.Select(row => new
            {
                name = row.Name,
                active = state.ActiveScene is null ? (bool?)null : row.Name == state.ActiveScene,
                offscreen = row.Offscreen,
            }).ToArray(),
        };
    }

    private static object SelectScene(RenderWindow window, string expectedTitle, string expectedProject, string sceneName)
    {
        var before = ReadScenes(window);
        if (window.Title != expectedTitle || before.ProjectTitle != expectedProject)
        {
            throw new InvalidOperationException("The D5 window or project title changed. Refresh d5_list_scenes.");
        }
        var matches = before.Rows.Where(row => row.Name == sceneName).ToList();
        if (matches.Count != 1)
        {
            throw new InvalidOperationException("The scene name did not match exactly one accessible row.");
        }
        if (before.ActiveScene == sceneName)
        {
            return new { project_title = before.ProjectTitle, active_scene = sceneName, already_active = true, verified = true };
        }
        if (ResolveWindow(window.Pid).Handle != window.Handle)
        {
            throw new InvalidOperationException("The D5 window changed during inspection. Read its status again.");
        }

        ForegroundInput.ClickScene(InputHandle(window), matches[0].Element);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            Thread.Sleep(300);
            var after = ReadScenes(window);
            if (after.ProjectTitle != before.ProjectTitle)
            {
                throw new InvalidOperationException("The project title changed during the operation. Check D5 before retrying.");
            }
            if (after.ActiveScene == sceneName)
            {
                return new { project_title = after.ProjectTitle, previous_scene = before.ActiveScene,
                    active_scene = sceneName, already_active = false, verified = true };
            }
        }
        throw new InvalidOperationException("The viewport toolbar did not confirm the requested scene. Check D5 before retrying.");
    }
}
