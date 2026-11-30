namespace PixiEditor.ChangeableDocument.Changes;

internal abstract class UpdateableChange : Change
{
    public Guid? UpdateableChangeToken { get; internal set; } = null;
    public abstract OneOf<None, IChangeInfo, List<IChangeInfo>> ApplyTemporarily(Document target);
}
