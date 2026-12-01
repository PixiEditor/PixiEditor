using PixiEditor.ChangeableDocument.Actions;
using PixiEditor.Models.DocumentModels;
using PixiEditor.Models.DocumentModels.Public;

namespace PixiEditor.ViewModels.Document.Properties;

internal class PropertyUpdateController
{
    private DocumentInternalParts internals;
    private bool begun;
    private bool changeBlockActive;

    private Dictionary<IPropertiesObject, bool> objectsState = new Dictionary<IPropertiesObject, bool>();

    internal PropertyUpdateController(DocumentInternalParts internals)
    {
        this.internals = internals;
    }

    public void Begin(params IPropertiesObject[] properties)
    {
        if (begun) return;

        begun = true;
        foreach (var propertiesObject in properties)
        {
            objectsState[propertiesObject] = false;
        }
    }

    public void AddActions(IPropertiesObject propertiesObject, params IAction[] action)
    {
        if (!objectsState.ContainsKey(propertiesObject) || objectsState[propertiesObject]) return;

        if (!changeBlockActive)
        {
            internals.ActionAccumulator.StartChangeBlock();
            changeBlockActive = true;
        }

        if (!AnyFinished())
        {
            internals.ActionAccumulator.AddActionsChangeBlockIgnore(action);
        }
        else
        {
            internals.ActionAccumulator.AddActions(action);
        }
    }

    public void AddFinishActions(IPropertiesObject propertiesObject, params IAction[] action)
    {
        if (!objectsState.ContainsKey(propertiesObject) || objectsState[propertiesObject]) return;
        internals.ActionAccumulator.AddFinishedActions(action);
    }

    public void MarkObjectFinished(IPropertiesObject finishedObject)
    {
        objectsState[finishedObject] = true;
        if (AllFinished())
        {
            internals.ActionAccumulator.EndChangeBlock();
            changeBlockActive = false;
            ResetObjectsState();
        }
    }

    private void ResetObjectsState()
    {
        foreach (var propertiesObject in objectsState)
        {
            objectsState[propertiesObject.Key] = false;
        }
    }

    private bool AllFinished()
    {
        return objectsState.All(x => x.Value);
    }

    private bool AnyFinished()
    {
        return objectsState.Any(x => x.Value);
    }
}
