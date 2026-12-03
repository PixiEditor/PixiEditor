using Drawie.Backend.Core.Numerics;
using PixiEditor.ChangeableDocument.Changeables.Graph.Interfaces;
using PixiEditor.ChangeableDocument.ChangeInfos.Objects;
using PixiEditor.ChangeableDocument.Helpers;

namespace PixiEditor.ChangeableDocument.Changes.Drawing;

internal class SetTransformationMatrix_UpdateableChange : UpdateableChange
{
    public Matrix3X3 NewMatrix { get; set; }
    private Matrix3X3 original;
    private Guid memberGuid;

    [GenerateUpdateableChangeActions]
    public SetTransformationMatrix_UpdateableChange(Matrix3X3 matrix, Guid memberGuid)
    {
        NewMatrix = matrix;
        this.memberGuid = memberGuid;
    }

    [UpdateChangeMethod]
    public void Update(Matrix3X3 matrix)
    {
        NewMatrix = matrix;
    }

    public override bool InitializeAndValidate(Document target)
    {
        if (target.TryFindMember(memberGuid, out var member))
        {
            return member is ITransformableObject;
        }

        return false;
    }

    public override OneOf<None, IChangeInfo, List<IChangeInfo>> ApplyTemporarily(Document target)
    {
        return ApplyTransform(target, NewMatrix, out _);
    }

    public override OneOf<None, IChangeInfo, List<IChangeInfo>> Apply(Document target, bool firstApply, out bool ignoreInUndo)
    {
        return ApplyTransform(target, NewMatrix, out ignoreInUndo);
    }

    public override OneOf<None, IChangeInfo, List<IChangeInfo>> Revert(Document target)
    {
        return ApplyTransform(target, original, out _);
    }

    private OneOf<None, IChangeInfo, List<IChangeInfo>> ApplyTransform(Document target, Matrix3X3 matrix,
        out bool ignoreInUndo)
    {
        if (!target.TryFindMember(memberGuid, out var member))
            throw new InvalidOperationException("Member not found");

        var area = AffectedAreasUtility.GetTightLayerArea(member, 0);
        if (member is ITransformableObject transformable)
        {
            transformable.TransformationMatrix = matrix;
        }
        else
        {
            throw new InvalidOperationException("Member is not transformable");
        }

        area.UnionWith(AffectedAreasUtility.GetTightLayerArea(member, 0));

        ignoreInUndo = false;
        return new TransformObject_ChangeInfo(memberGuid, area);
    }

    public override bool IsMergeableWith(Change other)
    {
        return other is SetTransformationMatrix_UpdateableChange change && change.memberGuid == this.memberGuid;
    }
}
