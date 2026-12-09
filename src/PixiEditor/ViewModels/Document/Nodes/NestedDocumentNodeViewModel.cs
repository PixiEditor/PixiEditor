using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using Drawie.Backend.Core.Numerics;
using PixiEditor.ChangeableDocument.Actions.Generated;
using PixiEditor.ChangeableDocument.Changeables.Graph.Interfaces;
using PixiEditor.Common;
using PixiEditor.Exceptions;
using PixiEditor.Helpers;
using PixiEditor.Models.Dialogs;
using PixiEditor.Models.DocumentModels.Public;
using PixiEditor.Models.Handlers;
using PixiEditor.UI.Common.Localization;
using PixiEditor.ViewModels.Document.Properties;
using PixiEditor.ViewModels.Nodes;
using PixiEditor.ViewModels.Tools.Tools;
using PixiEditor.Views.Dialogs;

namespace PixiEditor.ViewModels.Document.Nodes;

[NodeViewModel("NESTED_DOCUMENT", "STRUCTURE", PixiPerfectIcons.File)]
internal partial class NestedDocumentNodeViewModel :
    StructureMemberViewModel<ChangeableDocument.Changeables.Graph.Nodes.NestedDocumentNode>, ILayerHandler,
    ITransformableMemberHandler,
    IPropertiesObject
{
    bool lockTransparency;
    Guid? referenceId = null;
    string? _linkedDocumentPath = null;

    public Matrix3X3 TransformationMatrix => (Internals.Tracker.Document.FindMember(Id) as ITransformableObject)
        ?.TransformationMatrix ?? Matrix3X3.Identity;

    public LocalizedString LabelKey => DisplayName;
    public event Action<IReadOnlyCollection<PropertyViewModel>>? PropertiesUpdated;

    private PropertyUpdateController? updateController;

    public NestedDocumentNodeViewModel()
    {
    }

    public override void OnInitialized()
    {
        base.OnInitialized();
        RecreateProperties();
    }

    protected override void RecreateProperties()
    {
        properties.Clear();

        AddMatrixComponentProperty(
            "PositionX", "TRANSFORM_X",
            m => m.TransX,
            (m, value) => m with { TransX = value },
            useMeasurement: true);

        AddMatrixComponentProperty(
            "PositionY", "TRANSFORM_Y",
            m => m.TransY,
            (m, value) => m with { TransY = value },
            useMeasurement: true);

        AddCustomMatrixComponentProperty(
            "SkewX", "SKEW_X",
            m => (float)MathEx.SkewToDegrees(m.SkewX),
            (m, value) => m with { SkewX = MathEx.DegreesToSkew(value) }, unit: "°");

        AddCustomMatrixComponentProperty(
            "SkewY", "SKEW_Y",
            m => (float)MathEx.SkewToDegrees(m.SkewY),
            (m, value) => m with { SkewY = MathEx.DegreesToSkew(value) }, unit: "°");

        properties.Add("Rotation", new CustomSizePropertyViewModel(
            "Rotation", "RELATIVE_ROTATION",
            PropertyCategories.Transform,
            (degrees, state) =>
            {
                var delta = float.DegreesToRadians((float)degrees) -
                            (float)TransformationCorners.RectRotation;

                var matrix = TransformationMatrix.PostConcat(
                    Matrix3X3.CreateRotation(
                        delta,
                        (float)TransformationCorners.RectCenter.X,
                        (float)TransformationCorners.RectCenter.Y));

                ApplyTransformation(matrix, state);
            },
            TransformationCorners.RectRotation)
        {
            Min = double.MinValue,
            Unit = "°",
            ConverterData = Document.MeasurementConversionData,
            MeasurementUnit = Document.MeasurementUnitBindable
        });
    }

    private void AddMatrixComponentProperty(string name, string localizationKey,
        Func<Matrix3X3, float> getter,
        Func<Matrix3X3, float, Matrix3X3> setter,
        bool useMeasurement = false)
    {
        var property = new SizePropertyViewModel(
            name,
            localizationKey,
            PropertyCategories.Transform,
            (value, state) =>
            {
                var matrix = setter(TransformationMatrix, (float)value);
                ApplyTransformation(matrix, state);
            },
            getter(TransformationMatrix)) { Min = double.MinValue };

        if (useMeasurement)
        {
            property.ConverterData = Document.MeasurementConversionData;
            property.MeasurementUnit = Document.MeasurementUnitBindable;
        }

        properties.Add(name, property);
    }

    private void AddCustomMatrixComponentProperty(string name, string localizationKey,
        Func<Matrix3X3, float> getter,
        Func<Matrix3X3, float, Matrix3X3> setter,
        bool useMeasurement = false, string unit = "px")
    {
        var property = new CustomSizePropertyViewModel(
            name,
            localizationKey,
            PropertyCategories.Transform,
            (value, state) =>
            {
                var matrix = setter(TransformationMatrix, (float)value);
                ApplyTransformation(matrix, state);
            },
            getter(TransformationMatrix)) { Min = double.MinValue, Unit = unit };

        if (useMeasurement)
        {
            property.ConverterData = Document.MeasurementConversionData;
            property.MeasurementUnit = Document.MeasurementUnitBindable;
        }

        properties.Add(name, property);
    }

    private void ApplyTransformation(Matrix3X3 matrix, UpdateState state)
    {
        updateController.AddActions(
            this,
            new SetTransformationMatrix_Action(matrix, Id) { UpdateableChangeToken = Id });

        if (state is UpdateState.OneShot or UpdateState.Finish)
        {
            updateController.AddFinishActions(
                this,
                new EndSetTransformationMatrix_Action { UpdateableChangeToken = Id });

            updateController.MarkObjectFinished(this);
        }

        Document.Tools.UseTransformSelectedTool();
    }

    public override void TransformChanged()
    {
        var matrix = TransformationMatrix;

        UpdateSizeProperty("Position_X", matrix.TransX);
        UpdateSizeProperty("Position_Y", matrix.TransY);
        UpdateSizeProperty("Skew_X", MathEx.SkewToDegrees(matrix.SkewX));
        UpdateSizeProperty("Skew_Y", MathEx.SkewToDegrees(matrix.SkewY));
        UpdateSizeProperty("Rotation",
            double.RadiansToDegrees(TransformationCorners.RectRotation));
    }

    public void SetLockTransparency(bool lockTransparency)
    {
        this.lockTransparency = lockTransparency;
        OnPropertyChanged(nameof(LockTransparencyBindable));
    }

    public bool LockTransparencyBindable
    {
        get => lockTransparency;
        set
        {
            if (!Document.BlockingUpdateableChangeActive)
                Internals.ActionAccumulator.AddFinishedActions(new LayerLockTransparency_Action(Id, value));
        }
    }

    private bool shouldDrawOnMask = false;

    public bool ShouldDrawOnMask
    {
        get => shouldDrawOnMask;
        set
        {
            if (value == shouldDrawOnMask)
                return;
            shouldDrawOnMask = value;
            OnPropertyChanged(nameof(ShouldDrawOnMask));
        }
    }

    public bool IsLinkHealthy => IsFileLinked ? LinkedPathExists() : referenceId != null && referenceId != Guid.Empty;
    public bool IsFileLinked => !string.IsNullOrEmpty(_linkedDocumentPath);

    public Type? QuickEditTool => typeof(MoveToolViewModel);
    public string LayerTypeIcon { get; } = PixiPerfectIcons.File;
    public bool CanLockTransparency { get; } = false;

    public bool IsLinked => _linkedDocumentPath != null || (referenceId != null && referenceId != Guid.Empty);
    public string? LinkedDocumentPath => LinkedPathExists() ? _linkedDocumentPath : referenceId?.ToString();
    public Guid ReferenceId => referenceId ?? Guid.Empty;
    public string FilePath => _linkedDocumentPath ?? string.Empty;

    [RelayCommand]
    public async Task UnlinkWithDialog()
    {
        var result = await ConfirmationDialog.Show("UNLINK_DOCUMENT_MESSAGE", "UNLINK_DOCUMENT_TITLE");
        if (result == ConfirmationType.Yes)
        {
            Internals.ActionAccumulator.AddFinishedActions(new UnlinkNestedDocument_Action(Id));
        }
    }

    [RelayCommand]
    public async Task RelinkWithDialog()
    {
        var filter = SupportedFilesHelper.BuildOpenFilter();

        try
        {
            if (Application.Current.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                string fullSelectedPath;
                if (string.IsNullOrEmpty(_linkedDocumentPath))
                {
                    fullSelectedPath = await RelinkFile(desktop);
                }
                else
                {
                    fullSelectedPath = await RelinkFolder(desktop);
                }

                Internals.ActionAccumulator.AddFinishedActions(
                    new ChangeDocumentReferenceFilePath_Action(Id, fullSelectedPath),
                    new InvokeAction_PassthroughAction(() =>
                    {
                        ViewModelMain.Current.DocumentManagerSubViewModel.ReloadDocumentReference(Id, fullSelectedPath);
                    }));
            }
        }
        catch (Exception e)
        {
            NoticeDialog.Show(new LocalizedString("ERROR_RELINKING_DOCUMENT", e.Message), "ERROR");
        }
    }

    private async Task<string> RelinkFolder(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var suggestedPath =
            await desktop.MainWindow.StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Documents);

        string directory = Path.GetDirectoryName(_linkedDocumentPath) ?? string.Empty;

        if (IsFileLinked && !string.IsNullOrEmpty(directory) && Directory.Exists(directory))
            suggestedPath = await desktop.MainWindow.StorageProvider.TryGetFolderFromPathAsync(directory);

        var dialog = await desktop.MainWindow.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                AllowMultiple = false,
                SuggestedStartLocation = suggestedPath,
                Title = new LocalizedString("RELINK_DOCUMENT_TITLE")
            });

        if (dialog.Count == 0)
            return null;

        string selectedPath = dialog[0].Path.LocalPath;
        string fullSelectedPath = Path.Combine(selectedPath, Path.GetFileName(_linkedDocumentPath ?? string.Empty));
        if (!SupportedFilesHelper.IsSupported(fullSelectedPath))
        {
            throw new InvalidFileTypeException(new LocalizedString("FILE_EXTENSION_NOT_SUPPORTED",
                Path.GetExtension(fullSelectedPath)));
        }

        return fullSelectedPath;
    }

    private async Task<string> RelinkFile(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var suggestedPath =
            await desktop.MainWindow.StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Documents);

        var dialog = await desktop.MainWindow.StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                AllowMultiple = false,
                SuggestedStartLocation = suggestedPath,
                Title = new LocalizedString("RELINK_DOCUMENT_TITLE"),
                FileTypeFilter = SupportedFilesHelper.BuildOpenFilter()
            });

        if (dialog.Count == 0)
            return null;

        string fullSelectedPath = dialog[0].Path.LocalPath;
        return fullSelectedPath;
    }

    public void SetOriginalFilePath(string? infoOriginalFilePath)
    {
        _linkedDocumentPath = infoOriginalFilePath;
        OnPropertyChanged(nameof(IsLinked));
        OnPropertyChanged(nameof(LinkedDocumentPath));
        OnPropertyChanged(nameof(IsLinkHealthy));
        OnPropertyChanged(nameof(IsFileLinked));
    }

    public void SetReferenceId(Guid? infoReferenceId)
    {
        referenceId = infoReferenceId;
        OnPropertyChanged(nameof(IsLinked));
        OnPropertyChanged(nameof(LinkedDocumentPath));
        OnPropertyChanged(nameof(IsLinkHealthy));
        OnPropertyChanged(nameof(IsFileLinked));
    }

    private bool LinkedPathExists()
    {
        return IsFileLinked && System.IO.File.Exists(_linkedDocumentPath);
    }

    public void UpdateLinkedStatus()
    {
        OnPropertyChanged(nameof(IsLinked));
        OnPropertyChanged(nameof(LinkedDocumentPath));
        OnPropertyChanged(nameof(IsLinkHealthy));
        OnPropertyChanged(nameof(IsFileLinked));
    }

    public override bool CanQuickColorChange()
    {
        return false;
    }

    void IPropertiesObject.StartUpdates(PropertyUpdateController controller)
    {
        updateController = controller;
    }

    void IPropertiesObject.StopUpdates()
    {
        updateController = null;
    }
}
