using PixiEditor.ChangeableDocument.Changes;

namespace PixiEditor.ChangeableDocument.Actions;

internal interface IStartOrUpdateChangeAction : IAction
{
    Guid? UpdateableChangeToken { get; set; }
    bool IsChangeTypeMatching(Change change);
    void UpdateCorrespodingChange(UpdateableChange change);
    UpdateableChange CreateCorrespondingChange();
}
