using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PixiDocks.Avalonia.Controls;
using PixiEditor.Helpers;
using PixiEditor.Models.Controllers;
using PixiEditor.Models.IO;
using PixiEditor.UI.Common.Behaviors;
using PixiEditor.ViewModels;

namespace PixiEditor.Views;

public partial class MainView : UserControl
{
    private ViewModelMain Context => (ViewModelMain)DataContext;

    public MainView()
    {
        InitializeComponent();
        TextBoxFocusBehavior.FallbackFocusElement = FocusableGrid;
        DropGrid.AddHandler(DragDrop.DragEnterEvent, MainView_DragEnter);
        DropGrid.AddHandler(DragDrop.DragLeaveEvent, MainView_DragLeave);
        DropGrid.AddHandler(DragDrop.DropEvent, MainView_Drop);
        Loaded += OnLoaded;
    }

    protected override void OnInitialized()
    {
        base.OnInitialized();
        if (DataContext is ViewModelMain vm)
        {
            vm.OnEarlyStartup();

            vm.LayoutSubViewModel.LayoutManager.LayoutReplaced += OnActiveLayoutReplaced;
        }
    }

    private void OnActiveLayoutReplaced(DockableTree newRoot)
    {
        MainDockingRegion.Root = newRoot;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModelMain vm)
        {
            vm.OnStartup();
            vm.LayoutSubViewModel.LayoutManager.RestoreFloatingWindows();
        }
    }

    private void MainView_Drop(object sender, DragEventArgs e)
    {
        Context.ActionDisplays[nameof(MainView_Drop)] = null;

        var fileDropList = e.DataTransfer.TryGetFiles();
        var storageItems = fileDropList as IStorageItem[] ?? fileDropList?.ToArray();
        if (storageItems == null || storageItems.Length == 0)
        {
            if (!ColorHelper.ParseAnyFormat(e.DataTransfer, out var color))
            {
                return;
            }

            e.DragEffects = DragDropEffects.Copy;
            Context.ColorsSubViewModel.PrimaryColor = color.Value;
            return;
        }

        if (storageItems is { Length: > 0 })
        {
            foreach (var item in storageItems)
            {
                Importer.IsSupportedFile(item.Path.LocalPath);
                Context.FileSubViewModel.OpenFromPath(item.Path.LocalPath);
            }
        }
    }

    private void MainView_DragEnter(object sender, DragEventArgs e)
    {
        if (!ClipboardController.IsImage(e.DataTransfer))
        {
            if (ColorHelper.ParseAnyFormat(e.DataTransfer, out _))
            {
                Context.ActionDisplays[nameof(MainView_Drop)] = "PASTE_AS_PRIMARY_COLOR";
                e.DragEffects = DragDropEffects.Copy;
                return;
            }

            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        Context.ActionDisplays[nameof(MainView_Drop)] = "IMPORT_AS_NEW_FILE";
    }

    private void MainView_DragLeave(object sender, DragEventArgs e)
    {
        Context.ActionDisplays[nameof(MainView_Drop)] = null;
    }
}
