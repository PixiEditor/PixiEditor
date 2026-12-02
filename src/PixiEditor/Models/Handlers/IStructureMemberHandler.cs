using System.ComponentModel;
using Drawie.Backend.Core.Numerics;
using PixiEditor.Models.Layers;
using Drawie.Numerics;
using PixiEditor.ViewModels.Document;
using BlendMode = PixiEditor.ChangeableDocument.Enums.BlendMode;

namespace PixiEditor.Models.Handlers;

internal interface IStructureMemberHandler : INodeHandler
{
    public bool HasMaskBindable { get; }
    public TexturePreview? MaskPreview { get; set; }
    public TexturePreview? Preview { get; set; }
    public bool MaskIsVisibleBindable { get; set; }
    public StructureMemberSelectionType Selection { get; set; }
    public float OpacityBindable { get; set; }
    public IDocument Document { get; }
    public bool IsVisibleBindable { get; set; }
    public bool IsLockedBindable { get; set; }
    public RectD? TightBounds { get; }
    public ShapeCorners TransformationCorners { get; }
    public bool IsVisibleStructurally { get; }
    public bool ClipToMemberBelowEnabledBindable { get; }
    bool IsLockedStructurally { get; }
    public void SetMaskIsVisible(bool infoIsVisible);
    public void SetClipToMemberBelowEnabled(bool infoClipToMemberBelow);
    public void SetBlendMode(BlendMode infoBlendMode);
    public void SetHasMask(bool infoHasMask);
    public void SetOpacity(float infoOpacity);
    public void SetIsVisible(bool infoIsVisible);
    public void SetName(string infoName);
    event PropertyChangedEventHandler PropertyChanged;
    public bool CanQuickColorChange();
    public void SetLayerLock(bool infoIsLocked);
    void TransformChanged();
}
