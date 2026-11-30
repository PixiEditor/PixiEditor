using PixiEditor.ChangeableDocument.Changeables.Graph.Interfaces;

namespace PixiEditor.Models.DocumentModels.UpdateableChangeExecutors.Features;

public interface IShapeModifierExecutor : IExecutorFeature
{
    void ShapeUpdatedExternally(IReadOnlyShapeVectorData data);
}
