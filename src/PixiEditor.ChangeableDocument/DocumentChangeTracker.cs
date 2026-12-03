using System.Diagnostics;
using Drawie.Backend.Core;
using Drawie.Backend.Core.Bridge;
using PixiEditor.ChangeableDocument.Actions;
using PixiEditor.ChangeableDocument.Actions.Undo;
using PixiEditor.ChangeableDocument.Changeables.Interfaces;
using PixiEditor.ChangeableDocument.Changes;

namespace PixiEditor.ChangeableDocument;

public class DocumentChangeTracker : IDisposable
{
    private Document document;
    private bool disposed = false;
    private bool running = false;
    public IReadOnlyDocument Document => document;
    public bool HasSavedUndo => undoStack.Any();
    public bool HasSavedRedo => redoStack.Any();
    public bool IsRunning => running;

    private Queue<(ActionSource, IAction)> queue = new();
    private DateTime? carryOverTime;

    public event Func<List<(ActionSource, IAction)>, List<IChangeInfo?>, Task> WorkCompleted;


    public Guid? LastChangeGuid
    {
        get
        {
            if (!undoStack.Any())
                return null;
            var list = undoStack.Peek();
            if (list.changes.Count == 0)
                return null;
            return list.changes[^1].ChangeGuid;
        }
    }

    public bool IsDisposed => disposed;

    private Dictionary<Guid, UpdateableChange>? activeUpdateableChanges = new Dictionary<Guid, UpdateableChange>();
    private List<(ActionSource source, Change change)>? activePacket = null;

    private Stack<(ActionSource source, List<Change> changes)> undoStack = new();
    private Stack<(ActionSource source, List<Change> changes)> redoStack = new();

    public void Dispose()
    {
        if (running)
            throw new InvalidOperationException("Something is currently being processed");

        using var _ = DrawingBackendApi.Current.RenderingDispatcher.EnsureContext();

        if (activeUpdateableChanges != null)
        {
            foreach (var updateableChange in activeUpdateableChanges)
            {
                ApplyUpdateableChange(updateableChange.Value);
            }
        }

        if (disposed)
            return;
        disposed = true;

        document.Dispose();

        if (activeUpdateableChanges != null)
        {
            foreach (var updateableChange in activeUpdateableChanges)
            {
                updateableChange.Value?.Dispose();
            }
        }

        if (activePacket != null)
        {
            foreach (var change in activePacket)
                change.change.Dispose();
        }

        foreach (var list in undoStack)
        {
            foreach (var change in list.changes)
                change.Dispose();
        }

        foreach (var list in redoStack)
        {
            foreach (var change in list.changes)
                change.Dispose();
        }
    }

    public DocumentChangeTracker()
    {
        document = new Document();
    }

    public DocumentChangeTracker(IReadOnlyDocument doc)
    {
        if (doc is not Document actDoc)
            throw new ArgumentException("Document must be of type Document", nameof(doc));
        document = actDoc;
    }

    private void AddToUndo(Change change, ActionSource source)
    {
        if (activePacket is null)
            activePacket = new();
        activePacket.Add((source, change));

        foreach (var changesToDispose in redoStack)
        {
            foreach (var changeToDispose in changesToDispose.changes)
                changeToDispose.Dispose();
        }

        redoStack.Clear();
    }

    private void CompletePacket(ActionSource source)
    {
        if (activePacket is null)
            return;

        // maybe merge with previous
        if (activePacket.Count == 1 &&
            undoStack.Count > 0 &&
            (undoStack.Peek().source == ActionSource.Automated ||
             (IsHomologous(undoStack.Peek()) &&
              undoStack.Peek().changes[^1].IsMergeableWith(activePacket[0].change))))
        {
            var last = undoStack.Pop();
            last.changes.Add(activePacket[0].change);
            last.source = activePacket.Any(x => x.source == ActionSource.User) ? ActionSource.User : source;
            undoStack.Push(last);
        }
        else
        {
            undoStack.Push(
                (activePacket.Any(x => x.source == ActionSource.User) ? ActionSource.User : source,
                    activePacket.Select(x => x.change).ToList()));
        }

        activePacket = null;
    }

    private bool IsHomologous((ActionSource source, List<Change> changes) changes)
    {
        for (int i = 1; i < changes.changes.Count; i++)
        {
            if (!changes.changes[i].IsMergeableWith(changes.changes[i - 1]))
                return false;
        }

        return true;
    }

    private List<IChangeInfo> Undo()
    {
        if (undoStack.Count == 0)
            return new List<IChangeInfo>();
        if (activePacket is not null || activeUpdateableChanges is { Count: > 0 })
        {
            Trace.WriteLine(
                "Attempted to undo while there is an active updateable change or an unfinished undo packet");
            return new List<IChangeInfo>();
        }

        List<IChangeInfo> changeInfos = new();
        bool handledUserChange = false;

        (ActionSource source, List<Change> changes) changePacket;
        do
        {
            changePacket = undoStack.Pop();
            for (int i = changePacket.changes.Count - 1; i >= 0; i--)
            {
                changePacket.changes[i].Revert(document).Switch(
                    (None _) => { },
                    changeInfos.Add,
                    changeInfos.AddRange);
            }

            if (changePacket.source == ActionSource.User)
                handledUserChange = true;

            redoStack.Push(changePacket);
        } while (undoStack.Count > 0 &&
                 ((changePacket.source == ActionSource.Automated && !handledUserChange)
                  || undoStack.Peek().source == ActionSource.Automated));

        return changeInfos;
    }

    private List<IChangeInfo> Redo()
    {
        if (redoStack.Count == 0)
            return new List<IChangeInfo>();
        if (activePacket is not null || activeUpdateableChanges is { Count: > 0 })
        {
            Trace.WriteLine(
                "Attempted to redo while there is an active updateable change or an unfinished undo packet");
            return new List<IChangeInfo>();
        }

        List<IChangeInfo> changeInfos = new();
        (ActionSource source, List<Change> changes) changePacket;
        bool handledUserChange = false;

        do
        {
            changePacket = redoStack.Pop();
            for (int i = 0; i < changePacket.changes.Count; i++)
            {
                changePacket.changes[i].Apply(document, false, out _).Switch(
                    (None _) => { },
                    (IChangeInfo info) => changeInfos.Add(info),
                    (List<IChangeInfo> infos) => changeInfos.AddRange(infos));
            }

            if (changePacket.source == ActionSource.User)
                handledUserChange = true;

            undoStack.Push(changePacket);
        } while (redoStack.Count > 0
                 && ((changePacket.source == ActionSource.Automated && !handledUserChange)
                     || redoStack.Peek().source == ActionSource.Automated));

        return changeInfos;
    }

    private void DeleteAllChanges()
    {
        if (activePacket is not null || activeUpdateableChanges is { Count: > 0 })
        {
            Trace.WriteLine(
                "Attempted to delete all changes while there is an active updateable change or an unfinished undo packet");
            return;
        }

        foreach (var changesToDispose in redoStack)
        {
            foreach (var changeToDispose in changesToDispose.changes)
                changeToDispose.Dispose();
        }

        foreach (var changesToDispose in undoStack)
        {
            foreach (var changeToDispose in changesToDispose.changes)
                changeToDispose.Dispose();
        }

        redoStack.Clear();
        undoStack.Clear();
    }

    private OneOf<None, IChangeInfo, List<IChangeInfo>> ProcessMakeChangeAction(IMakeChangeAction act,
        ActionSource source)
    {
        if (activeUpdateableChanges is { Count: > 0 } &&
            activeUpdateableChanges.Any(x => x.Value is not InterruptableUpdateableChange))
        {
            Trace.WriteLine(
                $"Attempted to execute make change action {act} while {activeUpdateableChanges.Count} updateable changes are active");
            return new None();
        }

        bool ignoreInUndo = false;
        System.Collections.Generic.List<IChangeInfo> changeInfos = new();

        if (activeUpdateableChanges != null)
        {
            foreach (var updateableChange in activeUpdateableChanges)
            {
                TryInterruptUpdateable(source, changeInfos, updateableChange.Value);
            }
        }

        activeUpdateableChanges = null;

        var change = act.CreateCorrespondingChange();
        var validationResult = change.InitializeAndValidate(document);
        if (!validationResult)
        {
            string? failedMessage = change.FailedMessage;
            Trace.WriteLine($"Change {change} failed validation. Reason: {failedMessage}");
            change.Dispose();
            return string.IsNullOrEmpty(failedMessage) ? new None() : new ChangeError_Info(failedMessage);
        }

        var info = change.Apply(document, true, out ignoreInUndo);
        info.Switch(
            static (None _) => { },
            (IChangeInfo changeInfo) => changeInfos.Add(changeInfo),
            (List<IChangeInfo> infos) => changeInfos.AddRange(infos));

        if (!ignoreInUndo)
            AddToUndo(change, source);
        else
            change.Dispose();
        return changeInfos;
    }

    private bool TryInterruptUpdateable(ActionSource source, List<IChangeInfo> changeInfos,
        UpdateableChange? updateableChange)
    {
        bool ignoreInUndo;
        if (updateableChange is InterruptableUpdateableChange interruptable)
        {
            var applyInfo = interruptable.Apply(document, false, out ignoreInUndo);
            if (!ignoreInUndo)
                AddToUndo(interruptable, source);
            else
                interruptable.Dispose();

            applyInfo.Switch(
                static (None _) => { },
                changeInfos.Add,
                changeInfos.AddRange);
            return true;
        }

        return false;
    }

    private OneOf<None, IChangeInfo, List<IChangeInfo>> ProcessStartOrUpdateChangeAction(IStartOrUpdateChangeAction act,
        ActionSource source, BudgetedCall? budgetCall, out IAction? unfinishedWorkAction)
    {
        unfinishedWorkAction = null;
        UpdateableChange? processingUpdateableChange = null;
        if (activeUpdateableChanges != null)
        {
            if (act.UpdateableChangeToken == null)
            {
                processingUpdateableChange =
                    activeUpdateableChanges.FirstOrDefault(x => x.Value != null && act.IsChangeTypeMatching(x.Value))
                        .Value;
            }
            else
            {
                processingUpdateableChange =
                    activeUpdateableChanges
                        .FirstOrDefault(x => x.Value.UpdateableChangeToken == act.UpdateableChangeToken).Value;
            }
        }

        if (processingUpdateableChange is null)
        {
            if (CreateUpdateableChange(act, ref processingUpdateableChange, out var processStartOrUpdateChangeAction))
            {
                return processStartOrUpdateChangeAction;
            }
        }
        else if (!act.IsChangeTypeMatching(processingUpdateableChange))
        {
            if (processingUpdateableChange is InterruptableUpdateableChange)
            {
                var applyInfo = processingUpdateableChange.Apply(document, false, out bool ignoreInUndo);
                if (!ignoreInUndo)
                    AddToUndo(processingUpdateableChange, source);
                else
                    processingUpdateableChange.Dispose();

                activeUpdateableChanges.Remove(processingUpdateableChange.UpdateableChangeToken ??
                                               processingUpdateableChange.ChangeGuid);
                processingUpdateableChange = null;

                List<IChangeInfo> changeInfos = new();
                applyInfo.Switch(
                    static (None _) => { },
                    changeInfos.Add,
                    changeInfos.AddRange);

                if (CreateUpdateableChange(act, ref processingUpdateableChange,
                        out var processStartOrUpdateChangeAction))
                {
                    processStartOrUpdateChangeAction.Switch(
                        static (None _) => { },
                        changeInfos.Add,
                        changeInfos.AddRange);
                }

                return changeInfos;
            }

            Trace.WriteLine(
                $"Tried to start or update a change using action {act} while a change of type {processingUpdateableChange} is active");
            return new None();
        }

        act.UpdateCorrespodingChange(processingUpdateableChange);

        IBudgetedUpdateableChange? budgetedChange = null;
        if (processingUpdateableChange is IBudgetedUpdateableChange budgetedUpdateableChange)
        {
            budgetedUpdateableChange.Budget = budgetCall;
            budgetedChange = budgetedUpdateableChange;
        }

        var applied = processingUpdateableChange.ApplyTemporarily(document);
        if (budgetedChange != null)
        {
            if (budgetedChange.HasUnfinishedWork)
            {
                unfinishedWorkAction = budgetedChange.GetIncrementWorkAction();
            }
        }

        return applied;
    }

    private bool CreateUpdateableChange(IStartOrUpdateChangeAction act,
        ref UpdateableChange? processingUpdateableChange,
        out OneOf<None, IChangeInfo, List<IChangeInfo>> processStartOrUpdateChangeAction)
    {
        var newChange = act.CreateCorrespondingChange();
        newChange.UpdateableChangeToken = act.UpdateableChangeToken;

        var validationResult = newChange.InitializeAndValidate(document);
        if (!validationResult)
        {
            Trace.WriteLine($"Change {newChange} failed validation");
            newChange.Dispose();
            processStartOrUpdateChangeAction = new None();
            return true;
        }

        processingUpdateableChange = newChange;

        if (activeUpdateableChanges == null)
        {
            activeUpdateableChanges = new Dictionary<Guid, UpdateableChange>();
        }

        activeUpdateableChanges.Add(newChange.UpdateableChangeToken ?? newChange.ChangeGuid, newChange);
        processStartOrUpdateChangeAction = new None();
        return false;
    }

    private OneOf<None, IChangeInfo, List<IChangeInfo>> ProcessEndChangeAction(IEndChangeAction act,
        ActionSource source)
    {
        if (activeUpdateableChanges == null || activeUpdateableChanges.Count == 0)
        {
            Trace.WriteLine($"Attempted to end a change using action {act} while no changes are active");
            return new None();
        }

        UpdateableChange? targetUpdateableChange = null;

        if (act.UpdateableChangeToken == null)
        {
            var firstMatching = activeUpdateableChanges.FirstOrDefault(x => act.IsChangeTypeMatching(x.Value)).Value;
            if (firstMatching == null)
            {
                Trace.WriteLine(
                    $"No type matching updateable change for {act} is active. There are {activeUpdateableChanges.Count} updateable changes active.");
                return new None();
            }

            targetUpdateableChange = firstMatching;
        }
        else
        {
            var firstMatching = activeUpdateableChanges
                .FirstOrDefault(x => act.UpdateableChangeToken == x.Value.UpdateableChangeToken).Value;
            if (firstMatching == null)
            {
                Trace.WriteLine(
                    $"No matching updateable change for {act} with token {act.UpdateableChangeToken} is active. There are {activeUpdateableChanges.Count} updateable changes active.");
                return new None();
            }

            targetUpdateableChange = firstMatching;
        }

        if (targetUpdateableChange is IBudgetedUpdateableChange budgetedUpdateableChange)
        {
            budgetedUpdateableChange.EnsureAllWorkDone(document);
        }

        var info = targetUpdateableChange.Apply(document, true, out bool ignoreInUndo);
        if (!ignoreInUndo)
            AddToUndo(targetUpdateableChange, source);
        else
            targetUpdateableChange.Dispose();
        activeUpdateableChanges.Remove(
            targetUpdateableChange.UpdateableChangeToken ?? targetUpdateableChange.ChangeGuid);
        return info;
    }

    private List<IChangeInfo> ProcessAction((ActionSource, IAction) action, BudgetedCall? budgetCall,
        out IAction unfinishedWorkAction)
    {
        List<IChangeInfo> changeInfos = new();

        void AddInfo(OneOf<None, IChangeInfo, List<IChangeInfo>> info) =>
            info.Switch(
                static (None _) => { },
                (IChangeInfo changeInfo) => changeInfos.Add(changeInfo),
                (List<IChangeInfo> infos) => changeInfos.AddRange(infos));

        unfinishedWorkAction = null;
        switch (action.Item2)
        {
            case IMakeChangeAction act:
                AddInfo(ProcessMakeChangeAction(act, action.Item1));
                break;
            case IStartOrUpdateChangeAction act:
                AddInfo(ProcessStartOrUpdateChangeAction(act, action.Item1, budgetCall, out unfinishedWorkAction));
                break;
            case IEndChangeAction act:
                AddInfo(ProcessEndChangeAction(act, action.Item1));
                break;
            case Undo_Action:
                AddInfo(Undo());
                break;
            case Redo_Action:
                AddInfo(Redo());
                break;
            case ChangeBoundary_Action:
                CompletePacket(action.Item1);
                break;
            case DeleteRecordedChanges_Action:
                DeleteAllChanges();
                break;
            //used for "passthrough" actions (move viewport)
            case IChangeInfo act:
                changeInfos.Add(act);
                break;
        }

        return changeInfos;
    }

    public void Enqueue(List<(ActionSource, IAction)> item)
    {
        foreach (var action in item)
        {
            queue.Enqueue(action);
        }
    }


    public bool ProcessFor(TimeSpan budget, out IAction? unfinishedWorkAction)
    {
        var sw = Stopwatch.StartNew();
        List<(ActionSource, IAction)> executed = new();
        List<IChangeInfo> changeInfos = new List<IChangeInfo>();

        BudgetedCall budgetCall = new BudgetedCall(carryOverTime ?? (DateTime.Now + budget));
        using var _ = DrawingBackendApi.Current.RenderingDispatcher.EnsureContext();
        while (queue.Count > 0)
        {
            var action = queue.Dequeue();
            executed.Add(action);
            changeInfos.AddRange(ProcessAction(action, budgetCall, out unfinishedWorkAction));

            // Uncomment below to enable catch-up work even if no user actions are enabled. Unfortunately this at the moment kills performance for some reason
            if (sw.Elapsed > budget || unfinishedWorkAction != null)
            {
                carryOverTime = DateTime.Now;
                if (executed.Count > 0)
                    WorkCompleted?.Invoke(executed, changeInfos);

                return false;
            }
        }

        if (executed.Count > 0)
        {
            WorkCompleted?.Invoke(executed, changeInfos);
        }

        unfinishedWorkAction = null;
        carryOverTime = null;
        return true;
    }

    public List<IChangeInfo> ProcessAll(List<(ActionSource source, IAction action)> toExecute)
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(DocumentChangeTracker));
        if (running)
            throw new InvalidOperationException("Already currently processing");
        running = true;
        try
        {
            using var _ = DrawingBackendApi.Current.RenderingDispatcher.EnsureContext();
            List<IChangeInfo> changeInfos = new List<IChangeInfo>();
            // Process pending
            while(queue.Count > 0)
            {
                var queueItem = queue.Dequeue();
                changeInfos.AddRange(ProcessAction(queueItem, null, out var _));
            }

            foreach (var action in toExecute)
            {
                changeInfos.AddRange(ProcessAction(action, null, out var _));
            }

            return changeInfos;
        }
        finally
        {
            running = false;
        }
    }

    private void ApplyUpdateableChange(UpdateableChange updateableChange)
    {
        try
        {
            updateableChange.Apply(document, false, out var _);
        }
        catch (Exception e)
        {
            Trace.WriteLine($"Failed to apply active updateable change {updateableChange}: {e}");
        }
    }
}

public enum ActionSource
{
    User,
    Automated
}
