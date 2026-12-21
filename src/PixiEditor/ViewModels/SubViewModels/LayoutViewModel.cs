using Avalonia.Platform.Storage;
using PixiDocks.Core.Docking;
using PixiEditor.Models.Commands.Attributes.Commands;
using PixiEditor.Models.Dialogs;
using PixiEditor.ViewModels.Dock;
using PixiEditor.Views;

namespace PixiEditor.ViewModels.SubViewModels;

internal class LayoutViewModel : SubViewModel<ViewModelMain>
{
    private LayoutManager layoutManagerManager;
    public LayoutManager LayoutManager
    {
        get => layoutManagerManager;
        private init => SetProperty(ref layoutManagerManager, value);
    }

    public LayoutViewModel(ViewModelMain owner, LayoutManager layoutManager) : base(owner)
    {
        LayoutManager = layoutManager;
        owner.WindowSubViewModel.ViewportAdded += WindowSubViewModel_ViewportAdded;
        owner.WindowSubViewModel.LazyViewportAdded += WindowSubViewModel_LazyViewportAdded;
        owner.WindowSubViewModel.ViewportClosed += WindowSubViewModel_ViewportRemoved;
        owner.WindowSubViewModel.LazyViewportRemoved += WindowSubViewModel_LazyViewportRemoved;
        owner.OnClose += () => LayoutManager.SaveLayout();
    }

    [Command.Basic("PixiEditor.Layout.ResetLayout", "RESET_LAYOUT", "RESET_LAYOUT_DESCRIPTIVE",
        Icon = PixiPerfectIcons.Reset, MenuItemPath = "VIEW/RESET_LAYOUT", MenuItemOrder = 11,
        AnalyticsTrack = true)]
    public void ResetLayout()
    {
        LayoutManager.ResetLayoutToDefault();
    }

    [Command.Basic("PixiEditor.Layout.SaveLayoutToFile", "SAVE_LAYOUT", "SAVE_LAYOUT_DESCRIPTIVE",
        MenuItemPath = "VIEW/SAVE_LAYOUT", MenuItemOrder = 12, AnalyticsTrack = true)]
    public async Task SaveLayoutToFile()
    {
        IStorageFile? file = await MainWindow.Current!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = "layout",
            DefaultExtension = "json",
            FileTypeChoices = new List<FilePickerFileType>
            {
                new FilePickerFileType("Layout (*.json)") { Patterns = new List<string> { "*.json" } },
            },
        });

        if (file == null)
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(file.Path.LocalPath, LayoutManager.GetLayoutFileJson());
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not save the layout file: {ex}");
            NoticeDialog.Show(message: "SAVE_LAYOUT_FAILED_MESSAGE", title: "SAVE_LAYOUT_FAILED_TITLE");
        }
    }

    [Command.Basic("PixiEditor.Layout.LoadLayout", "LOAD_LAYOUT", "LOAD_LAYOUT_DESCRIPTIVE",
        MenuItemPath = "VIEW/LOAD_LAYOUT", MenuItemOrder = 13, AnalyticsTrack = true)]
    public async Task LoadLayout()
    {
        List<FilePickerFileType> fileTypes = new()
        {
            new FilePickerFileType("Layout (*.json)") { Patterns = new List<string> { "*.json" } },
        };

        IReadOnlyList<IStorageFile> files = await MainWindow.Current!.StorageProvider.OpenFilePickerAsync(new()
        {
            AllowMultiple = false, FileTypeFilter = fileTypes,
        });

        if (files.Count == 0)
        {
            return;
        }

        string text;
        try
        {
            text = await File.ReadAllTextAsync(files[0].Path.LocalPath);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not read the layout file: {ex}");
            NoticeDialog.Show(message: "LOAD_LAYOUT_FAILED_MESSAGE", title: "LOAD_LAYOUT_FAILED_TITLE");
            return;
        }

        if (!LayoutManager.TryLoadLayoutFromJson(text))
        {
            NoticeDialog.Show(message: "LOAD_LAYOUT_FAILED_MESSAGE", title: "LOAD_LAYOUT_FAILED_TITLE");
        }
    }

    [Command.Internal("PixiEditor.Layout.SplitActiveDockable")]
    [Command.Internal("PixiEditor.Layout.SplitActiveDockableLeft", Parameter = DockingDirection.Left)]
    [Command.Internal("PixiEditor.Layout.SplitActiveDockableRight", Parameter = DockingDirection.Right)]
    [Command.Internal("PixiEditor.Layout.SplitActiveDockableUp", Parameter = DockingDirection.Top)]
    [Command.Internal("PixiEditor.Layout.SplitActiveDockableDown", Parameter = DockingDirection.Bottom)]
    public void SplitActiveDockable(DockingDirection direction)
    {
        if (LayoutManager.DockContext.FocusedTarget is IDockableHost host)
        {
            if (direction == DockingDirection.Bottom)
            {
                host.SplitDown(host.ActiveDockable);
            }
            else if (direction == DockingDirection.Top)
            {
                host.SplitUp(host.ActiveDockable);
            }
            else if (direction == DockingDirection.Left)
            {
                host.SplitLeft(host.ActiveDockable);
            }
            else if (direction == DockingDirection.Right)
            {
                host.SplitRight(host.ActiveDockable);
            }
        }
    }

    private void WindowSubViewModel_ViewportAdded(ViewportWindowViewModel obj)
    {
        LayoutManager.AddViewport(obj);
    }

    private void WindowSubViewModel_ViewportRemoved(ViewportWindowViewModel obj)
    {
        LayoutManager.RemoveViewport(obj);
    }

    private void WindowSubViewModel_LazyViewportAdded(LazyViewportWindowViewModel obj)
    {
        LayoutManager.AddViewport(obj);
    }

    private void WindowSubViewModel_LazyViewportRemoved(LazyViewportWindowViewModel obj)
    {
        LayoutManager.RemoveViewport(obj);
    }
}
