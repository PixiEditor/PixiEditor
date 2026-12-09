using System.ComponentModel;
using Drawie.Backend.Core.Numerics;
using Drawie.Backend.Core.Vector;
using Drawie.Numerics;
using PixiEditor.ChangeableDocument.Actions.Generated;
using PixiEditor.ChangeableDocument.Changeables.Animations;
using PixiEditor.ChangeableDocument.Changeables.Graph.Interfaces;
using PixiEditor.ChangeableDocument.Changeables.Graph.Interfaces.Shapes;
using PixiEditor.ChangeableDocument.Changeables.Graph.Nodes;
using PixiEditor.ChangeableDocument.Changeables.Graph.Nodes.Shapes.Data;
using PixiEditor.ChangeableDocument.Changes.Vectors;
using PixiEditor.Common;
using PixiEditor.Models.DocumentModels.UpdateableChangeExecutors;
using PixiEditor.Models.DocumentModels.UpdateableChangeExecutors.Features;
using PixiEditor.Models.Handlers;
using PixiEditor.UI.Common.Localization;
using PixiEditor.ViewModels.Document.Properties;
using PixiEditor.ViewModels.Nodes;
using PixiEditor.ViewModels.Tools.Tools;

namespace PixiEditor.ViewModels.Document.Nodes;

[NodeViewModel("VECTOR_LAYER", "STRUCTURE", PixiPerfectIcons.VectorPen)]
internal class VectorLayerNodeViewModel : StructureMemberViewModel<VectorLayerNode>, IVectorLayerHandler,
    IPropertiesObject, ITransformableMemberHandler
{
    public LocalizedString LabelKey => DisplayName;
    public IReadOnlyCollection<PropertyViewModel> Properties { get; set; } = new List<PropertyViewModel>();
    public event Action<IReadOnlyCollection<PropertyViewModel>>? PropertiesUpdated;

    private Type? lastVectorType;
    private IReadOnlyVectorNode? cachedNode;
    private bool isUpdatingProperties;


    private readonly Dictionary<Type, Type> quickToolsMap = new()
    {
        { typeof(IReadOnlyEllipseData), typeof(VectorEllipseToolViewModel) },
        { typeof(IReadOnlyRectangleData), typeof(VectorRectangleToolViewModel) },
        { typeof(IReadOnlyLineData), typeof(VectorLineToolViewModel) },
        { typeof(IReadOnlyTextData), typeof(TextToolViewModel) },
        { typeof(IReadOnlyPathData), typeof(VectorPathToolViewModel) }
    };

    private bool lockTransparency;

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

    private bool shouldDrawOnMask;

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

    public Type? QuickEditTool
    {
        get
        {
            var shapeData = GetShapeData(Document.AnimationDataViewModel.ActiveFrameTime);
            if (shapeData is null)
                return null;

            foreach (var tool in quickToolsMap)
            {
                if (shapeData.GetType().IsAssignableTo(tool.Key))
                    return tool.Value;
            }

            return null;
        }
    }

    public string LayerTypeIcon
    {
        get
        {
            var shapeData = GetShapeData(0);

            return shapeData switch
            {
                LineVectorData => PixiPerfectIcons.Line,
                TextVectorData => PixiPerfectIcons.TextAntialiased,
                RectangleVectorData => PixiPerfectIcons.Square,
                EllipseVectorData => PixiPerfectIcons.Circle,
                _ => PixiPerfectIcons.Tangent
            };
        }
    }

    public bool CanLockTransparency { get; } = false;

    private PropertyUpdateController? activePropertyController;

    public VectorLayerNodeViewModel()
    {
    }

    private void DocumentOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DocumentViewModel.MeasurementConversionData)
            or nameof(DocumentViewModel.MeasurementUnitBindable))
        {
            UpdateProperties();
        }
    }

    protected override void RecreateProperties()
    {
        if (Document == null)
            return;

        isUpdatingProperties = true;

        properties = new Dictionary<string, PropertyViewModel>();

        var shapeData = GetShapeData(Document.AnimationDataViewModel.ActiveFrameBindable);

        switch (shapeData)
        {
            case RectangleVectorData rectangle:
                AddVectorProperties(
                    "Center",
                    "X",
                    "Y",
                    PropertyCategories.ShapeData,
                    rectangle.Center,
                    (data, state) => ((RectangleVectorData)data).Center,
                    (data, value, state) =>
                    {
                        ((RectangleVectorData)data).Center = value;
                    },
                    new VecD(double.NegativeInfinity));

                AddSizeProperty(
                    "Width",
                    "WIDTH",
                    PropertyCategories.ShapeData,
                    rectangle.Size.X,
                    (data, value, state) =>
                    {
                        var rectangleData = (RectangleVectorData)data;
                        rectangleData.Size = new VecD(value, rectangleData.Size.Y);
                    });

                AddSizeProperty(
                    "Height",
                    "HEIGHT",
                    PropertyCategories.ShapeData,
                    rectangle.Size.Y,
                    (data, value, state) =>
                    {
                        var rectangleData = (RectangleVectorData)data;
                        rectangleData.Size = new VecD(rectangleData.Size.X, value);
                    });
                break;

            case LineVectorData line:
                AddVectorProperties(
                    "Start",
                    "X",
                    "Y",
                    PropertyCategories.ShapeData,
                    line.Start,
                    (data, state) => ((LineVectorData)data).Start,
                    (data, value, state) => ((LineVectorData)data).Start = value,
                    new VecD(double.NegativeInfinity));

                AddVectorProperties(
                    "End",
                    "X",
                    "Y",
                    PropertyCategories.ShapeData,
                    line.End,
                    (data, state) => ((LineVectorData)data).End,
                    (data, value, state) => ((LineVectorData)data).End = value,
                    new VecD(double.NegativeInfinity));
                break;

            case EllipseVectorData ellipse:
                AddVectorProperties(
                    "Center",
                    "X",
                    "Y",
                    PropertyCategories.ShapeData,
                    ellipse.Center,
                    (data, state) => ((EllipseVectorData)data).Center,
                    (data, value, state) => ((EllipseVectorData)data).Center = value,
                    new VecD(double.NegativeInfinity));
                AddVectorProperties("Radius", "RADIUS_X", "RADIUS_Y", PropertyCategories.ShapeData,
                    ellipse.Radius,
                    (data, state) => ((EllipseVectorData)data).Radius,
                    (data, value, state) => ((EllipseVectorData)data).Radius = value);
                break;

            case TextVectorData text:
                AddVectorProperties("Position", "POSITION_X", "POSITION_Y",
                    PropertyCategories.ShapeData,
                    text.Position,
                    (data, state) => ((TextVectorData)data).Position,
                    (data, value, state) => ((TextVectorData)data).Position = value);
                break;


            case ShapeVectorData shape:
                if (Document.PathOverlayViewModel.ActivePoints.Count > 0)
                {
                    if (Document.PathOverlayViewModel.ActivePoints.Count == 1)
                    {
                        CreatePointProperty();
                    }
                    else
                    {
                        CreatePointsProperty();
                    }
                }

                break;
        }

        if (shapeData != null)
        {
            AddVectorProperties("Position", "TRANSFORM_X", "TRANSFORM_Y",
                PropertyCategories.Transform,
                new VecD(shapeData.TransformationMatrix.TransX, shapeData.TransformationMatrix.TransY),
                (data, state) => new VecD(data.TransformationMatrix.TransX, data.TransformationMatrix.TransY),
                (data, value, state) => data.TransformationMatrix = data.TransformationMatrix with
                {
                    TransX = (float)value.X, TransY = (float)value.Y
                }, min: new VecD(double.MinValue));
            AddCustomSizeProperty("Rotation", "RELATIVE_ROTATION", PropertyCategories.Transform, shapeData.TransformationCorners.RectRotation,
                double.MinValue, "°", 2,
                (data, value) =>
                {
                    var vector = data;
                    var matrix = vector.TransformationMatrix;

                    var delta = float.DegreesToRadians((float)value) - (float)vector.TransformationCorners.RectRotation;

                    vector.TransformationMatrix = matrix.PostConcat(
                        Matrix3X3.CreateRotation(
                            delta,
                            (float)vector.TransformationCorners.RectCenter.X,
                            (float)vector.TransformationCorners.RectCenter.Y));
                });

            AddCustomSizeProperty("SkewX", "SKEW_X", PropertyCategories.Transform, MathEx.SkewToDegrees(shapeData.TransformationMatrix.SkewX),
                double.MinValue, "°", 2,
                (data, value) =>
                {
                    var matrix = data.TransformationMatrix;
                    data.TransformationMatrix = matrix with { SkewX = MathEx.DegreesToSkew(value) };
                });

            AddCustomSizeProperty("SkewY", "SKEW_Y", PropertyCategories.Transform, MathEx.SkewToDegrees(shapeData.TransformationMatrix.SkewY),
                double.MinValue, "°", 2,
                (data, value) =>
                {
                    var matrix = data.TransformationMatrix;
                    data.TransformationMatrix = matrix with { SkewY = MathEx.DegreesToSkew(value) };
                });
        }

        Properties = properties.Values;
        PropertiesUpdated?.Invoke(Properties);

        isUpdatingProperties = false;
    }

    private void CreatePointProperty()
    {
        int pointIndex = Document.PathOverlayViewModel.ActivePoints[0];
        var point = GetPoint(pointIndex);

        if (point != null)
        {
            AddVectorProperties(
                "Point",
                "POINT_X",
                "POINT_Y",
                PropertyCategories.ShapeData,
                (VecD)point.Position,
                (data, state) => (VecD?)GetPoint(pointIndex, data)?.Position ?? VecD.Zero,
                (data, value, state) =>
                {
                    if (data is not PathVectorData pathData) return;

                    var editable = new EditableVectorPath(pathData.Path);
                    var subshape = editable.GetSubShapeContainingIndex(pointIndex);
                    if (subshape == null) return;

                    int localIndex = editable.GetSubShapePointIndex(pointIndex, subshape);
                    subshape.SetPointPosition(localIndex, (VecF)value, true);
                    pathData.Path = editable.ToVectorPath();
                },
                new VecD(double.NegativeInfinity));

            if (point.Verb.VerbType == PathVerb.Conic)
            {
                AddCustomSizeProperty(
                    "ConicWeight",
                    "CONIC_WEIGHT",
                    PropertyCategories.ShapeData,
                    point.Verb.ConicWeight,
                    0.001,
                    "",
                    3,
                    (data, value) =>
                    {
                        UpdatePathPoint(data, pointIndex, p =>
                        {
                            p.Verb.ConicWeight = (float)value;
                        });
                    });
            }
            else
            {
                var (incoming, outgoing) = GetAdjacentControlPoints(pointIndex);

                if (incoming != null)
                {
                    AddPathControlPointProperties("ControlPoint1",
                        "CONTROL_POINT_1_X",
                        "CONTROL_POINT_1_Y",
                        incoming.Verb.ControlPoint2!.Value,
                        false,
                        incoming.Index);
                }

                if (outgoing != null)
                {
                    AddPathControlPointProperties("ControlPoint2",
                        "CONTROL_POINT_2_X",
                        "CONTROL_POINT_2_Y",
                        outgoing.Verb.ControlPoint1!.Value,
                        true,
                        outgoing.Index);
                }
            }
        }
    }

    private void CreatePointsProperty()
    {
        var selected = Document.PathOverlayViewModel.ActivePoints;

        AddVectorProperties("Points", "POINTS_X", "POINTS_Y",
            PropertyCategories.ShapeData,
            VecD.Zero,
            (data, state) => VecD.Zero,
            (data, value, state) =>
            {
                if (data is not PathVectorData pathData) return;

                var editable = new EditableVectorPath(pathData.Path);

                int ptIndex = 0;
                for (var i = 0; i < editable.SubShapes.Count; i++)
                {
                    var editableSubShape = editable.SubShapes[i];
                    foreach (var shapePoint in editableSubShape.Points)
                    {
                        int shapePointIndex = ptIndex;
                        if (selected.Contains(shapePointIndex))
                        {
                            editableSubShape.SetPointPosition(
                                shapePoint.Index,
                                shapePoint.Position + (VecF)value,
                                true);
                        }

                        ptIndex++;
                    }
                }

                pathData.Path = editable.ToVectorPath();
            },
            new VecD(double.NegativeInfinity),
            true);

        bool anyHasControlPoint1 = false;
        bool anyHasControlPoint2 = false;
        bool anyHasConicWeight = false;
        double conicOfFirst = 0.001;

        foreach (var pointIndex in selected)
        {
            var point = GetPoint(pointIndex);
            if (point == null) continue;

            if (point.Verb.VerbType == PathVerb.Conic)
            {
                if (!anyHasConicWeight)
                {
                    conicOfFirst = point.Verb.ConicWeight;
                }

                anyHasConicWeight = true;
                continue;
            }

            var (incoming, outgoing) = GetAdjacentControlPoints(pointIndex);

            anyHasControlPoint1 |= incoming != null;
            anyHasControlPoint2 |= outgoing != null;
        }

        if (anyHasControlPoint1)
        {
            AddBulkControlPointProperty("ControlPoints1", "CONTROL_POINTS_1_X", "CONTROL_POINTS_1_Y",
                false, selected);
        }

        if (anyHasControlPoint2)
        {
            AddBulkControlPointProperty("ControlPoints2", "CONTROL_POINTS_2_X", "CONTROL_POINTS_2_Y",
                true, selected);
        }

        if (anyHasConicWeight)
        {
            AddCustomSizeProperty(
                "ConicWeights",
                "CONIC_WEIGHTS",
                PropertyCategories.ShapeData,
                conicOfFirst,
                0.001,
                "",
                3,
                (data, value) =>
                {
                    if (data is not PathVectorData pathData) return;

                    var editable = new EditableVectorPath(pathData.Path);

                    foreach (var pointIndex in selected)
                    {
                        var point = GetPoint(pointIndex, data);
                        if (point?.Verb.VerbType != PathVerb.Conic) continue;

                        UpdatePathPoint(pointIndex, p =>
                        {
                            p.Verb.ConicWeight = (float)value;
                        }, editable);
                    }

                    pathData.Path = editable.ToVectorPath();
                });
        }
    }

    private void AddBulkControlPointProperty(string propertyName, string localizationKeyX, string localizationKeyY,
        bool outgoing,
        IReadOnlyCollection<int> selected)
    {
        AddVectorProperties(propertyName, localizationKeyX, localizationKeyY,
            PropertyCategories.ShapeData,
            VecD.Zero,
            (data, state) => VecD.Zero,
            (data, value, state) =>
            {
                if (data is not PathVectorData pathData) return;

                var editable = new EditableVectorPath(pathData.Path);

                var affectedPoints = new HashSet<ShapePoint>();

                foreach (var pointIndex in selected)
                {
                    var (incoming, nextOutgoing) = GetAdjacentControlPoints(pointIndex, editable);

                    var adjacent = outgoing ? nextOutgoing : incoming;
                    if (adjacent == null) continue;

                    if (!affectedPoints.Add(adjacent)) continue;

                    var subshape = editable.GetSubShapeContainingIndex(adjacent.Index);
                    if (subshape == null) continue;

                    var verb = adjacent.Verb;

                    var controlPoint = outgoing
                        ? verb.ControlPoint1
                        : verb.ControlPoint2;

                    if (controlPoint == null) continue;

                    var newPosition = (VecF)controlPoint.Value + (VecF)value;

                    if (outgoing)
                        verb.ControlPoint1 = newPosition;
                    else
                        verb.ControlPoint2 = newPosition;
                }

                pathData.Path = editable.ToVectorPath();
            },
            new VecD(double.NegativeInfinity), true);
    }

    private (ShapePoint? Incoming, ShapePoint? Outgoing) GetAdjacentControlPoints(
        int pointIndex,
        ShapeVectorData? data = null)
    {
        var editable = new EditableVectorPath(
            (data as PathVectorData)?.Path ?? Document.PathOverlayViewModel.Path);

        return GetAdjacentControlPoints(pointIndex, editable);
    }

    private static (ShapePoint? Incoming, ShapePoint? Outgoing) GetAdjacentControlPoints(int pointIndex,
        EditableVectorPath editable)
    {
        var subshape = editable.GetSubShapeContainingIndex(pointIndex);

        if (subshape == null)
            return (null, null);

        int localIndex = editable.GetSubShapePointIndex(pointIndex, subshape);

        ShapePoint? incoming = null;
        ShapePoint? outgoing = null;

        var previous = subshape.GetPreviousPoint(pointIndex);

        if (previous.Verb.ControlPoint2.HasValue)
            incoming = previous;

        var current = subshape.Points[localIndex];

        if (current.Verb.ControlPoint1.HasValue)
            outgoing = current;

        return (incoming, outgoing);
    }

    private void AddPathControlPointProperties(string prefix, string xLocalizationKey, string yLocalizationKey,
        VecF initialValue, bool first, int ownerPointIndex)
    {
        AddVectorProperties(
            prefix,
            xLocalizationKey,
            yLocalizationKey,
            PropertyCategories.ShapeData,
            (VecD)initialValue,
            (data, state) =>
            {
                var owner = GetPoint(ownerPointIndex, data);

                var controlPoint = first
                    ? owner?.Verb.ControlPoint1
                    : owner?.Verb.ControlPoint2;

                return controlPoint is { } value
                    ? (VecD)value
                    : VecD.Zero;
            },
            (data, value, state) =>
            {
                UpdatePathPoint(data, ownerPointIndex, point =>
                {
                    if (first)
                        point.Verb.ControlPoint1 = (VecF)value;
                    else
                        point.Verb.ControlPoint2 = (VecF)value;
                });
            },
            new VecD(double.NegativeInfinity));
    }

    private void UpdatePathPoint(ShapeVectorData data, int pointIndex, Action<ShapePoint> update)
    {
        if (data is not PathVectorData pathData)
            return;

        var editable = new EditableVectorPath(pathData.Path);
        if (!UpdatePathPoint(pointIndex, update, editable))
        {
            return;
        }

        pathData.Path = editable.ToVectorPath();
    }

    private static bool UpdatePathPoint(int pointIndex, Action<ShapePoint> update, EditableVectorPath editable)
    {
        var subshape = editable.GetSubShapeContainingIndex(pointIndex);

        if (subshape == null)
            return false;

        int localIndex = editable.GetSubShapePointIndex(pointIndex, subshape);
        var point = subshape.Points[localIndex];

        update(point);
        return true;
    }


    private ShapePoint? GetPoint(int pointIndex, ShapeVectorData? data = null)
    {
        var editable = new EditableVectorPath((data as PathVectorData)?.Path ?? Document.PathOverlayViewModel.Path);
        var subshape = editable.GetSubShapeContainingIndex(pointIndex);
        var point = subshape?.Points[editable.GetSubShapePointIndex(pointIndex, subshape)];
        return point;
    }

    private void SelectedPointsChanged(IReadOnlyCollection<int> pointIndices)
    {
        RecreateProperties();
    }

    private void AddVectorProperties(
        string prefix,
        string xLocalizationKey,
        string yLocalizationKey,
        string category,
        VecD value,
        Func<ShapeVectorData, UpdateState, VecD> getter,
        Action<ShapeVectorData, VecD, UpdateState> setter,
        VecD? min = null, bool draggerDeltaMode = false)
    {
        AddSizeProperty($"{prefix}X", xLocalizationKey, category, value.X,
            (data, x, state) =>
            {
                var current = getter(data, state);
                setter(data, new VecD(x, current.Y), state);
            }, min?.X ?? 0.00001, draggerDeltaMode);

        AddSizeProperty($"{prefix}Y", yLocalizationKey, category, value.Y,
            (data, y, state) =>
            {
                var current = getter(data, state);
                setter(data, new VecD(current.X, y), state);
            }, min?.Y ?? 0.00001, draggerDeltaMode);
    }

    private void AddSizeProperty(string name, string localizationKey, string category, double value,
        Action<ShapeVectorData, double, UpdateState> setter, double min = 0.00001, bool draggerDeltaMode = false)
    {
        properties.Add(name, new SizePropertyViewModel(name, localizationKey, category, (newValue, state) =>
        {
            var cloned = (ShapeVectorData)GetShapeData(
                Document.AnimationDataViewModel.ActiveFrameTime).Clone();

            setter(cloned, newValue, state);
            UpdateGeometryData(cloned, state);
        }, value)
        {
            MeasurementUnit = Document.MeasurementUnitBindable,
            ConverterData = Document.MeasurementConversionData,
            Min = min,
            DraggerDeltaMode = draggerDeltaMode
        });
    }

    private void AddCustomSizeProperty(string name, string localizationKey, string category, double value, double min, string unit,
        int decimals, Action<ShapeVectorData, double> setter)
    {
        properties.Add(name, new CustomSizePropertyViewModel(name, localizationKey, category, (newValue, state) =>
        {
            var cloned = (ShapeVectorData)GetShapeData(
                Document.AnimationDataViewModel.ActiveFrameTime).Clone();

            setter(cloned, newValue);
            UpdateGeometryData(cloned, state);
        }, value) { Min = min, Unit = unit, Decimals = decimals });
    }

    private void UpdateGeometryData(ShapeVectorData data, UpdateState state)
    {
        if (isUpdatingProperties || activePropertyController == null) return;
        activePropertyController.AddActions(this,
            new SetShapeGeometry_Action(Id, data, VectorShapeChangeType.GeometryData) { UpdateableChangeToken = Id });

        if (state is UpdateState.OneShot or UpdateState.Finish)
        {
            activePropertyController.AddFinishActions(this,
                new EndSetShapeGeometry_Action() { UpdateableChangeToken = Id });
            activePropertyController.MarkObjectFinished(this);
        }

        Document.Tools.UseTransformSelectedTool();
    }

    public IReadOnlyShapeVectorData? GetShapeData(KeyFrameTime frameTime)
    {
        if (cachedNode == null)
        {
            cachedNode = (IReadOnlyVectorNode)Internals.Tracker.Document.FindMember(Id);
        }

        return cachedNode?.ShapeData;
    }

    public void VectorShapeChanged()
    {
        var shapeData = GetShapeData(Document.AnimationDataViewModel.ActiveFrameTime);

        Type? currentType = shapeData?.GetType();

        if (lastVectorType != currentType)
        {
            OnPropertyChanged(nameof(LayerTypeIcon));
            RecreateProperties();
            lastVectorType = currentType;
        }
        else
        {
            UpdateProperties();
        }
    }

    public override void TransformChanged()
    {
        UpdateProperties(true);
    }

    private void UpdateProperties(bool transformOnly = false)
    {
        if (isUpdatingProperties) return;
        isUpdatingProperties = true;
        var shapeData = GetShapeData(Document.AnimationDataViewModel.ActiveFrameBindable);
        if (shapeData == null) return;

        if (!transformOnly)
        {
            switch (shapeData)
            {
                case RectangleVectorData rectangle:
                    UpdateVectorProperties("Center", rectangle.Center);
                    UpdateSizeProperty("Width", rectangle.Size.X);
                    UpdateSizeProperty("Height", rectangle.Size.Y);
                    break;

                case LineVectorData line:
                    UpdateVectorProperties("Start", line.Start);
                    UpdateVectorProperties("End", line.End);
                    break;

                case EllipseVectorData ellipse:
                    UpdateVectorProperties("Center", ellipse.Center);
                    UpdateVectorProperties("Radius", ellipse.Radius);
                    break;

                case TextVectorData text:
                    UpdateVectorProperties("Position", text.Position);
                    break;

                case PathVectorData shape:
                    if (Document.PathOverlayViewModel.ActivePoints.Count == 1)
                    {
                        int pointIndex = Document.PathOverlayViewModel.ActivePoints[0];
                        var point = GetPoint(pointIndex, shape);

                        if (point != null)
                        {
                            UpdateVectorProperties("Point", (VecD)point.Position);

                            if (point.Verb.VerbType == PathVerb.Conic)
                                UpdateSizeProperty("ConicWeight", point.Verb.ConicWeight);
                            else
                            {
                                var (incoming, outgoing) = GetAdjacentControlPoints(pointIndex, shape);
                                if (incoming != null)
                                    UpdateVectorProperties("ControlPoint1", (VecD)incoming.Verb.ControlPoint2!.Value);

                                if (outgoing != null)
                                    UpdateVectorProperties("ControlPoint2", (VecD)outgoing.Verb.ControlPoint1!.Value);
                            }
                        }
                    }
                    else if (Document.PathOverlayViewModel.ActivePoints.Count > 1)
                    {
                        UpdateVectorProperties("Points", VecD.Zero, false);
                        UpdateVectorProperties("ControlPoints1", VecD.Zero, false);
                        UpdateVectorProperties("ControlPoints2", VecD.Zero, false);
                    }

                    break;
            }
        }

        UpdateVectorProperties("Position", new VecD(shapeData.TransformationMatrix.TransX, shapeData.TransformationMatrix.TransY));
        UpdateSizeProperty("Rotation", double.RadiansToDegrees(shapeData.TransformationCorners.RectRotation));
        UpdateSizeProperty("SkewX", MathEx.SkewToDegrees(shapeData.TransformationMatrix.SkewX));
        UpdateSizeProperty("SkewY", MathEx.SkewToDegrees(shapeData.TransformationMatrix.SkewY));

        isUpdatingProperties = false;
    }

    public override bool CanQuickColorChange()
    {
        var shapeData = GetShapeData(Document.AnimationDataViewModel.ActiveFrameTime);

        if (shapeData is null)
            return false;

        return Document.TransformViewModel.TransformActive;
    }

    void IPropertiesObject.StartUpdates(PropertyUpdateController updateController)
    {
        Document.PropertyChanged -= DocumentOnPropertyChanged;
        Document.PropertyChanged += DocumentOnPropertyChanged;

        Document.PathOverlayViewModel.SelectedPointsChanged -= SelectedPointsChanged;
        Document.PathOverlayViewModel.SelectedPointsChanged += SelectedPointsChanged;
        activePropertyController?.MarkObjectFinished(this);
        activePropertyController = updateController;
    }

    void IPropertiesObject.StopUpdates()
    {
        Document.PropertyChanged -= DocumentOnPropertyChanged;
        Document.PathOverlayViewModel.SelectedPointsChanged -= SelectedPointsChanged;
        activePropertyController = null;
    }
}
