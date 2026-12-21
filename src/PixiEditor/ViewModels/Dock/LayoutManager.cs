using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PixiDocks.Avalonia;
using PixiDocks.Avalonia.Controls;
using PixiDocks.Core.Docking;
using PixiDocks.Core.Serialization;
using PixiEditor.Extensions.CommonApi.UserPreferences;
using PixiEditor.Extensions.CommonApi.UserPreferences.Settings.PixiEditor;
using PixiEditor.Helpers;
using PixiEditor.UI.Common.Behaviors;
using PixiEditor.ViewModels.SubViewModels;
using PixiEditor.Views.Main;

namespace PixiEditor.ViewModels.Dock;

internal class LayoutManager
{
    public LayoutTree DefaultLayout { get; set; }

    public LayoutTree ActiveLayout { get; set; }

    public DockContext DockContext { get; set; }

    public IReadOnlyCollection<IDockableContent> RegisteredDockables => registeredDockables;
    public event Action<HostWindow> WindowFloated;

    public event Action<DockableTree> LayoutReplaced;

    private double Scaling => scaling;

    private double scaling = 1;

    private readonly List<IDockableContent> registeredDockables = new();

    private List<HostWindow> floatedWindows = new();

    private static readonly JsonSerializerOptions LayoutJsonOptions = new() { WriteIndented = false };
    private LayersDockViewModel layersDockViewModel;
    private ColorPickerDockViewModel colorPickerDockViewModel;
    private ColorSlidersDockViewModel colorSldersDockViewModel;
    private DocumentPreviewDockViewModel documentPreviewDockViewModel;
    private SwatchesDockViewModel swatchesDockViewModel;
    private PaletteViewerDockViewModel paletteViewerDockViewModel;

    private HashSet<string> panelIds = new();

    private bool floatingWindowsRestored;

    private readonly Dictionary<HostWindow, List<FloatingWindowState>> lastFloatingStates = new();

    private bool floatingWindowsSaved;

    public LayoutManager()
    {
        PixiEditorSettings.Accessibility.UiScaleFactor.ValueChanged += (setting, value) =>
        {
            scaling = value;
            foreach (var window in floatedWindows)
            {
                UpdateHostWindowScaling(window);
            }
        };

        scaling = PixiEditorSettings.Accessibility.UiScaleFactor.Value;

        DockContext = new DockContext()
        {
            HostWindowFactory = () =>
            {
                var hostWindow = new HostWindow();
                UpdateHostWindowScaling(hostWindow);
                return hostWindow;
            }
        };
    }

    private void UpdateHostWindowScaling(HostWindow hostWindow)
    {
        Dispatcher.UIThread.Post(() =>
        {
            LayoutTransformControl transformControl = hostWindow.FindDescendantOfType<LayoutTransformControl>();
            transformControl.LayoutTransform = new ScaleTransform(Scaling, Scaling);
        });
    }

    public void InitLayout(ViewModelMain mainViewModel)
    {
        layersDockViewModel = new(mainViewModel.DocumentManagerSubViewModel);
        colorPickerDockViewModel = new(mainViewModel.ColorsSubViewModel);
        colorSldersDockViewModel = new(mainViewModel.ColorsSubViewModel);
        documentPreviewDockViewModel =
            new(mainViewModel.ColorsSubViewModel, mainViewModel.DocumentManagerSubViewModel);
        swatchesDockViewModel = new(mainViewModel.DocumentManagerSubViewModel);
        paletteViewerDockViewModel =
            new(mainViewModel.ColorsSubViewModel, mainViewModel.DocumentManagerSubViewModel);
        TimelineDockViewModel timelineDockViewModel = new(mainViewModel.DocumentManagerSubViewModel);

        NodeGraphDockViewModel nodeGraphDockViewModel = new(mainViewModel.DocumentManagerSubViewModel);
        /*
        ChannelsDockViewModel channelsDockDockViewModel = new(mainViewModel.WindowSubViewModel);
        */

        HostWindow.ForceUseSystemDecorations = PixiEditorSettings.Appearance.UseSystemDecorations.Value;

        PixiEditorSettings.Appearance.UseSystemDecorations.ValueChanged += (_, val) =>
        {
            HostWindow.ForceUseSystemDecorations = val;
        };

        RegisterDockable(layersDockViewModel);
        RegisterDockable(colorPickerDockViewModel);
        RegisterDockable(colorSldersDockViewModel);
        RegisterDockable(documentPreviewDockViewModel);
        RegisterDockable(swatchesDockViewModel);
        RegisterDockable(paletteViewerDockViewModel);
        RegisterDockable(timelineDockViewModel);
        RegisterDockable(nodeGraphDockViewModel);
        /*
        RegisterDockable(channelsDockDockViewModel);
        */

        panelIds = registeredDockables.Select(content => content.Id).ToHashSet();

        DefaultLayout = BuildDefaultLayoutTree();

        string savedLayoutJson = IPreferences.Current?.GetLocalPreference<string>(PreferencesConstants.DockLayoutData, null);

        if (!string.IsNullOrWhiteSpace(savedLayoutJson) && TryBuildLayoutFromJson(savedLayoutJson, out LayoutTree restoredLayout))
        {
            ActiveLayout = restoredLayout;
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(savedLayoutJson))
            {
                IPreferences.Current?.UpdateLocalPreference<string>(PreferencesConstants.DockLayoutData, null);
            }

            ActiveLayout = DefaultLayout;
            ActiveLayout.SetContext(DockContext);
        }

        DockContext.WindowFloated += (window) =>
        {
            if (!floatedWindows.Contains(window))
            {
                floatedWindows.Add(window);
            }

            window.Closed += WindowOnClosed;
            window.Closing += WindowOnClosing;

            window.PositionChanged += (_, _) => RememberFloatingWindow(window);
            window.Deactivated += (_, _) => RememberFloatingWindow(window);
            Dispatcher.UIThread.Post(() => RememberFloatingWindow(window), DispatcherPriority.Background);

            FloatLog($"Window floated: {(window.Content as IDockable)?.Id}");

            WindowFloated?.Invoke(window);
        };


        PixiEditorSettings.Accessibility.UiScaleFactor.ValueChanged += (s, value) =>
        {
            LayoutTransformScalerBehavior.SetGlobalScaling(value);
            ColorPicker.Behaviors.LayoutTransformScalerBehavior.SetGlobalScaling(value);
        };

        LayoutTransformScalerBehavior.SetGlobalScaling(PixiEditorSettings.Accessibility.UiScaleFactor.Value);
        ColorPicker.Behaviors.LayoutTransformScalerBehavior.SetGlobalScaling(PixiEditorSettings.Accessibility
            .UiScaleFactor.Value);
    }
    public void SaveLayout()
    {
        FloatLog("SaveLayout called");

        try
        {
            string json = JsonSerializer.Serialize(ActiveLayout, LayoutJsonOptions);
            IPreferences.Current?.UpdateLocalPreference<string>(PreferencesConstants.DockLayoutData, json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not save the dock layout: {ex}");
            CrashHelper.SendExceptionInfo(ex);
        }

        SaveFloatingWindows();
    }

    public string GetLayoutFileJson()
    {
        Dictionary<string, string> file = new()
        {
            [PreferencesConstants.DockLayoutData] = JsonSerializer.Serialize(ActiveLayout, LayoutJsonOptions),
            [PreferencesConstants.DockFloatingWindows] = JsonSerializer.Serialize(GetFloatingWindowStates())
        };

        return JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true });
    }

    private void SaveFloatingWindows()
    {
        if (!floatingWindowsRestored || floatingWindowsSaved)
        {
            FloatLog($"SaveFloatingWindows skipped (restored: {floatingWindowsRestored}, saved before: {floatingWindowsSaved})");
            return;
        }

        try
        {
            List<FloatingWindowState> states = GetFloatingWindowStates();

            string json = JsonSerializer.Serialize(states);
            IPreferences.Current?.UpdateLocalPreference<string>(PreferencesConstants.DockFloatingWindows, json);
            floatingWindowsSaved = true;

            FloatLog($"SaveFloatingWindows wrote {states.Count} panel(s), {floatedWindows.Count} window(s) open: {json}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not save the floating windows: {ex}");
            CrashHelper.SendExceptionInfo(ex);
        }
    }

    private List<FloatingWindowState> GetFloatingWindowStates()
    {
        foreach (HostWindow window in floatedWindows.ToArray())
        {
            RememberFloatingWindow(window);
        }

        return lastFloatingStates.Values.SelectMany(windowStates => windowStates).ToList();
    }

    private void RememberFloatingWindow(HostWindow window)
    {
        if (floatingWindowsSaved)
        {
            return;
        }

        try
        {
            List<FloatingWindowState> states = CaptureFloatingWindow(window);

            if (states.Count > 0)
            {
                lastFloatingStates[window] = states;
            }
            else
            {
                FloatLog("A floating window had no panel to read right now");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not read a floating window: {ex}");
            CrashHelper.SendExceptionInfo(ex);
        }
    }

    private List<FloatingWindowState> CaptureFloatingWindow(HostWindow window)
    {
        List<FloatingWindowState> states = new();

        if (window.Region == null || window.Position.X < -10000 || window.Position.Y < -10000)
        {
            return states;
        }

        foreach (IDockableHost host in window.Region.AllTargets.OfType<IDockableHost>())
        {
            foreach (IDockable? dockable in host.Dockables)
            {
                if (dockable == null || !panelIds.Contains(dockable.Id))
                {
                    continue;
                }

                states.Add(new FloatingWindowState
                {
                    DockableId = dockable.Id,
                    X = window.Position.X,
                    Y = window.Position.Y,
                    Width = window.Bounds.Width,
                    Height = window.Bounds.Height
                });
            }
        }

        return states;
    }

    public void RestoreFloatingWindows()
    {
        if (floatingWindowsRestored)
        {
            return;
        }

        floatingWindowsRestored = true;

        Dispatcher.UIThread.Post(() => RestoreSavedFloatingWindows(), DispatcherPriority.Background);
    }

    private void RestoreSavedFloatingWindows()
    {
        string? json = null;

        try
        {
            json = IPreferences.Current?.GetLocalPreference<string>(PreferencesConstants.DockFloatingWindows, null);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not read the saved floating windows: {ex}");
            CrashHelper.SendExceptionInfo(ex);
        }

        FloatLog($"Restoring floating windows from: {json ?? "nothing saved"}");
        OpenFloatingWindows(json);
    }

    private void OpenFloatingWindows(string? json)
    {
        List<FloatingWindowState>? states = null;

        try
        {
            if (!string.IsNullOrWhiteSpace(json))
            {
                states = JsonSerializer.Deserialize<List<FloatingWindowState>>(json);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not read the floating windows: {ex}");
            CrashHelper.SendExceptionInfo(ex);
        }

        if (states == null)
        {
            return;
        }

        HashSet<(int, int)> usedPositions = new();
        HashSet<string> restoredIds = new();

        foreach (FloatingWindowState state in states)
        {
            if (state != null)
            {
                RestoreFloatingWindow(state, usedPositions, restoredIds);
            }
        }
    }

    private void RestoreFloatingWindow(FloatingWindowState state, HashSet<(int, int)> usedPositions,
        HashSet<string> restoredIds)
    {
        try
        {
            if (string.IsNullOrEmpty(state.DockableId) || !restoredIds.Add(state.DockableId) ||
                IsDocked(state.DockableId))
            {
                FloatLog($"Skipped '{state.DockableId}' (empty, repeated or already docked)");
                return;
            }

            IDockable? dockable = TryCreateDockable(state.DockableId);
            if (dockable == null)
            {
                FloatLog($"Skipped '{state.DockableId}' (no panel with that id)");
                return;
            }

            int x = state.X;
            int y = state.Y;
            while (!usedPositions.Add((x, y)))
            {
                x += 30;
                y += 30;
            }

            if (DockContext.Float(dockable, x, y) is HostWindow window && state.Width > 50 && state.Height > 50)
            {
                window.Width = state.Width;
                window.Height = state.Height;
            }

            FloatLog($"Opened '{state.DockableId}' at {x}, {y}");
        }
        catch (Exception ex)
        {
            FloatLog($"Could not open '{state.DockableId}': {ex}");
            Console.WriteLine($"Could not reopen the floating window of {state.DockableId}: {ex}");
            CrashHelper.SendExceptionInfo(ex);
        }
    }

    private static void FloatLog(string message)
    {
        try
        {
            string path = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PixiEditor",
                "floating_debug.log");
            System.IO.File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not write the floating window log: {ex}");
        }
    }

    private bool IsDocked(string dockableId)
    {
        foreach (var element in ActiveLayout.Root)
        {
            if (element is IDockableHost host &&
                host.Dockables.Any(dockable => dockable != null && dockable.Id == dockableId))
            {
                return true;
            }
        }

        return false;
    }

    private class FloatingWindowState
    {
        public string DockableId { get; set; } = "";
        public int X { get; set; }
        public int Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }

    public void ResetLayoutToDefault()
    {
        LayoutTree fresh = BuildDefaultLayoutTree();
        fresh.SetContext(DockContext);

        ReplaceActiveLayout(fresh);

        IPreferences.Current?.UpdateLocalPreference<string>(PreferencesConstants.DockLayoutData, null);
        IPreferences.Current?.UpdateLocalPreference<string>(PreferencesConstants.DockFloatingWindows, null);
    }

    public bool TryLoadLayoutFromJson(string text)
    {
        string layoutJson;
        string? floatingJson;

        try
        {
            layoutJson = ExtractLayoutJson(text, out floatingJson);
        }
        catch (JsonException ex)
        {
            Console.WriteLine($"The layout file is not valid JSON: {ex}");
            return false;
        }

        if (!TryBuildLayoutFromJson(layoutJson, out LayoutTree loaded))
        {
            return false;
        }

        ReplaceActiveLayout(loaded);
        OpenFloatingWindows(floatingJson);
        return true;
    }

    private static string ExtractLayoutJson(string text, out string? floatingJson)
    {
        floatingJson = null;
        string trimmed = text.Trim();

        string toParse = trimmed.StartsWith('"') ? "{" + trimmed.TrimEnd(',') + "}" : trimmed;

        using JsonDocument document = JsonDocument.Parse(toParse);

        if (document.RootElement.ValueKind == JsonValueKind.Object &&
            document.RootElement.TryGetProperty(PreferencesConstants.DockLayoutData, out JsonElement layoutElement) &&
            layoutElement.ValueKind == JsonValueKind.String)
        {
            if (document.RootElement.TryGetProperty(PreferencesConstants.DockFloatingWindows,
                    out JsonElement floatingElement) && floatingElement.ValueKind == JsonValueKind.String)
            {
                floatingJson = floatingElement.GetString();
            }

            return layoutElement.GetString() ?? "";
        }

        return trimmed;
    }

    private void ReplaceActiveLayout(LayoutTree newLayout)
    {
        CloseFloatingPanelWindows();

        DockableArea? oldDocumentArea = null;
        IDockable? activeDocument = null;
        List<IDockable> openDocuments = new();
        foreach (var element in ActiveLayout.Root)
        {
            if (element is DockableArea area && area.Id == "DocumentArea")
            {
                oldDocumentArea = area;
                activeDocument = area.ActiveDockable;

                foreach (var dockable in area.Dockables)
                {
                    if (dockable != null)
                    {
                        openDocuments.Add(dockable);
                    }
                }

                break;
            }
        }

        if (activeDocument != null && openDocuments.Remove(activeDocument))
        {
            openDocuments.Add(activeDocument);
        }

        if (newLayout.Root is DockableTree newTree)
        {
            foreach (var element in newTree)
            {
                if (element is DockableArea area && area.Id == "DocumentArea")
                {
                    foreach (var document in openDocuments)
                    {
                        oldDocumentArea?.RemoveDockable(document);

                        DockContext.Dock(document, area);
                    }

                    if (openDocuments.Count > 0)
                    {
                        area.ActiveDockable = openDocuments[^1];
                    }

                    break;
                }
            }
        }

        ActiveLayout = newLayout;

        if (ActiveLayout.Root is DockableTree newRoot)
        {
            LayoutReplaced?.Invoke(newRoot);
        }
    }

    private void CloseFloatingPanelWindows()
    {
        foreach (HostWindow window in floatedWindows.ToArray())
        {
            if (ContainsOnlyPanels(window))
            {
                window.Close();
            }
        }
    }

    private bool ContainsOnlyPanels(HostWindow window)
    {
        if (window.Region == null)
        {
            return false;
        }

        int panelCount = 0;

        foreach (IDockableHost host in window.Region.AllTargets.OfType<IDockableHost>())
        {
            foreach (IDockable? dockable in host.Dockables)
            {
                if (dockable == null)
                {
                    continue;
                }

                if (!panelIds.Contains(dockable.Id))
                {
                    return false;
                }

                panelCount++;
            }
        }

        return panelCount > 0;
    }

    private bool TryBuildLayoutFromJson(string json, out LayoutTree result)
    {
        result = default;

        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            LayoutTree parsed = JsonSerializer.Deserialize<LayoutTree>(json, LayoutJsonOptions);

            if (parsed.Root is not DockableTree treeRoot)
            {
                return false;
            }

            if (BuildDefaultLayoutTree().Root is DockableTree defaultRoot)
            {
                ReconcileAreaMetadata(treeRoot, defaultRoot);
            }

            RestoreTimelineSplit(treeRoot);

            parsed.SetContext(DockContext);

            List<IDockable?> liveDockables = registeredDockables
                .Select(content => DockContext.CreateDockable(content))
                .ToList();

            parsed.ApplyDockables(liveDockables);

            HashSet<string> validContentIds = registeredDockables.Select(c => c.Id).ToHashSet();
            PruneOrphanDockables(treeRoot, validContentIds);

            if (!ContainsArea(treeRoot, "DocumentArea"))
            {
                return false;
            }

            result = parsed;
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not restore the saved dock layout, using the default one: {ex}");
            CrashHelper.SendExceptionInfo(ex);
            return false;
        }
    }

    private static void RestoreTimelineSplit(IDockableTree loadedRoot)
    {
        foreach (var element in loadedRoot)
        {
            if (element is not DockableTree tree)
            {
                continue;
            }

            if (tree.Second is DockableArea { Id: "TimelineArea" })
            {
                tree.AutoExpand = true;
                tree.SecondSize = 300;
            }
            else if (tree.First is DockableArea { Id: "TimelineArea" })
            {
                tree.AutoExpand = true;
                tree.FirstSize = 300;
            }
        }
    }

    private static bool ContainsArea(IDockableTree root, string areaId)
    {
        foreach (var element in root)
        {
            if (element is DockableArea area && area.Id == areaId)
            {
                return true;
            }
        }

        return false;
    }

    private static void ReconcileAreaMetadata(IDockableTree loadedRoot, IDockableTree defaultRoot)
    {
        Dictionary<string, DockableArea> defaultAreas = new();
        Dictionary<string, DockableTree> defaultTrees = new();

        foreach (var element in defaultRoot)
        {
            if (string.IsNullOrEmpty(element.Id))
            {
                continue;
            }

            switch (element)
            {
                case DockableArea area:
                    defaultAreas[area.Id] = area;
                    break;
                case DockableTree tree:
                    defaultTrees[tree.Id] = tree;
                    break;
            }
        }

        foreach (var element in loadedRoot)
        {
            if (string.IsNullOrEmpty(element.Id))
            {
                continue;
            }

            switch (element)
            {
                case DockableArea area when defaultAreas.TryGetValue(area.Id, out var defaultArea):
                    area.FallbackContent = defaultArea.FallbackContent;
                    area.CloseRegionOnEmpty = defaultArea.CloseRegionOnEmpty;
                    break;
                case DockableTree tree when defaultTrees.TryGetValue(tree.Id, out var defaultTree):
                    tree.AutoExpand = defaultTree.AutoExpand;
                    break;
            }
        }
    }

    private static void PruneOrphanDockables(IDockableTree root, HashSet<string> validContentIds)
    {
        List<(IDockableHost Host, IDockable Dockable)> orphans = new();

        foreach (var element in root)
        {
            if (element is not IDockableHost host)
            {
                continue;
            }

            foreach (var dockable in host.Dockables.ToArray())
            {
                if (dockable != null && !validContentIds.Contains(dockable.Id))
                {
                    orphans.Add((host, dockable));
                }
            }
        }

        foreach (var (host, dockable) in orphans)
        {
            host.RemoveDockable(dockable);
        }
    }

    private LayoutTree BuildDefaultLayoutTree()
    {
        return new LayoutTree
        {
            Root = new DockableTree
            {
                First = new DockableTree()
                {
                    First = new DockableArea()
                    {
                        Id = "DocumentArea", FallbackContent = new CreateDocumentFallbackView(),
                    },
                    SplitDirection = DockingDirection.Bottom,
                    SecondSize = 300,
                    AutoExpand = true,
                    Second = new DockableArea() { Id = "TimelineArea", CloseRegionOnEmpty = false }
                },
                SecondSize = 360,
                SplitDirection = DockingDirection.Right,
                Second = new DockableTree
                {
                    Id = "PropertiesArea",
                    First = new DockableTree
                    {
                        First = new DockableArea
                        {
                            Id = "ColorsArea",
                            Dockables =
                            [
                                DockContext.CreateDockable(colorPickerDockViewModel),
                                DockContext.CreateDockable(colorSldersDockViewModel),
                                DockContext.CreateDockable(swatchesDockViewModel),
                                DockContext.CreateDockable(paletteViewerDockViewModel)
                            ]
                        },
                        FirstSize = 0.6,
                        SplitDirection = DockingDirection.Bottom,
                        Second = new DockableArea
                        {
                            Id = "LayersArea", Dockables = [DockContext.CreateDockable(layersDockViewModel)]
                        },
                    },
                    FirstSize = 0.66,
                    SplitDirection = DockingDirection.Bottom,
                    Second = new DockableArea
                    {
                        Id = "DocumentPreviewArea",
                        ActiveDockable = DockContext.CreateDockable(documentPreviewDockViewModel)
                    }
                }
            }
        };
    }

    private void WindowOnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (sender is not HostWindow hostWindow)
        {
            return;
        }

        string panels = lastFloatingStates.TryGetValue(hostWindow, out List<FloatingWindowState>? known)
            ? string.Join(", ", known.Select(state => state.DockableId))
            : "nothing remembered";
        FloatLog($"Window closing (reason: {e.CloseReason}), it holds: {panels}");

        if (e.CloseReason == WindowCloseReason.WindowClosing)
        {
            lastFloatingStates.Remove(hostWindow);
        }
        else
        {
            RememberFloatingWindow(hostWindow);
        }
    }

    private void WindowOnClosed(object? sender, EventArgs e)
    {
        if (sender is HostWindow hostWindow)
        {
            floatedWindows.Remove(hostWindow);
            FloatLog($"Window closed, {floatedWindows.Count} floating window(s) left");
        }
    }

    private IDockable? TryCreateDockable(string name)
    {
        var foundDockable = RegisteredDockables.FirstOrDefault(x => x.Id == name);
        if (foundDockable != null)
        {
            return DockContext.CreateDockable(foundDockable);
        }

        return null;
    }

    public void RegisterDockable(IDockableContent dockable)
    {
        if (registeredDockables.Contains(dockable))
        {
            return;
        }

        registeredDockables.Add(dockable);
    }

    public void UnregisterDockable(IDockableContent dockable)
    {
        registeredDockables.Remove(dockable);
    }

    public void AddViewport(IDockableContent viewport)
    {
        RegisterDockable(viewport);
        DockableArea? documentsArea = TryFindArea("DocumentArea");
        IDockable dockable = DockContext.CreateDockable(viewport);
        if (documentsArea != null)
        {
            documentsArea.AddDockable(dockable);
            documentsArea.ActiveDockable = dockable;
        }
        else
        {
            DockContext.Float(dockable, 0, 0);
        }
    }

    public void ShowViewport(ViewportWindowViewModel viewport)
    {
        foreach (var element in ActiveLayout.Root)
        {
            if (element is IDockableHost dockableHost)
            {
                var dockable = dockableHost.Dockables.FirstOrDefault(x => x.Id == viewport.Id);
                if (dockable != null)
                {
                    dockableHost.ActiveDockable = dockable;
                    dockableHost.Context.FocusedTarget = dockableHost;
                    return;
                }
            }
        }
    }

    private DockableArea? TryFindArea(string name)
    {
        DockableArea? result = null;
        foreach (var element in ActiveLayout.Root)
        {
            if (element is DockableArea area && area.Id == name)
            {
                result = area;
            }
        }

        return result;
    }

    public void RemoveViewport(IDockableContent content)
    {
        foreach (var element in ActiveLayout.Root)
        {
            if (element is IDockableHost dockableHost)
            {
                var dockable = dockableHost.Dockables.FirstOrDefault(x => x.Id == content.Id);
                if (dockable != null)
                {
                    dockableHost?.RemoveDockable(dockable);
                    UnregisterDockable(content);
                    return;
                }
            }
        }
    }

    public void ShowDockable(string id)
    {
        foreach (var element in ActiveLayout.Root)
        {
            if (element is IDockableHost dockableHost)
            {
                var dockable = dockableHost.Dockables.FirstOrDefault(x => x.Id == id);
                if (dockable != null)
                {
                    dockableHost.ActiveDockable = dockable;
                    return;
                }
            }
        }

        IDockable? created = TryCreateDockable(id);
        if (created != null)
        {
            bool attached = false;
            ActiveLayout.Root.Traverse(((element, tree) =>
            {
                if (element is IDockableHost host)
                {
                    if (element.Id == $"{id}Area" && !attached)
                    {
                        host.AddDockable(created);
                        host.ActiveDockable = created;
                        attached = true;
                    }
                    else if (id == NodeGraphDockViewModel.TabId && element.Id == "DocumentArea")
                    {
                        host.AddDockable(created);
                        host.ActiveDockable = created;
                        attached = true;
                    }
                }
            }));

            if (!attached)
            {
                DockContext.Float(created, 0, 0);
            }
        }
    }
}
