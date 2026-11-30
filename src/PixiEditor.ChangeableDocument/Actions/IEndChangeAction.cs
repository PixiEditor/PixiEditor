using PixiEditor.ChangeableDocument.Changes;

namespace PixiEditor.ChangeableDocument.Actions;

internal interface IEndChangeAction : IAction
{
    Guid? UpdateableChangeToken { get; set; }
    bool IsChangeTypeMatching(Change change);
}
