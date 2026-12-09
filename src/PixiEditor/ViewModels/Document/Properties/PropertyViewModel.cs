using CommunityToolkit.Mvvm.ComponentModel;

namespace PixiEditor.ViewModels.Document.Properties;

internal abstract class PropertyViewModel : ObservableObject
{
    public string Category { get; }
    public string Name
    {
        get;
    }

    public string Label
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool IsReadOnly
    {
        get;
        set => SetProperty(ref field, value);
    }

    public event Action<PropertyViewModel, object, object, UpdateState> ValueUpdated;

    public PropertyViewModel(string name, string category)
    {
        Name = name;
        Category = category;
    }

    public abstract object GetValue();
    public abstract void SetValue(object newValue, UpdateState state);

    protected void OnValueUpdated(object old, object value, UpdateState state)
    {
        ValueUpdated?.Invoke(this, old, value, state);
    }

}

internal abstract class PropertyViewModel<T> : PropertyViewModel
{
    private bool skipNextSyncBack;
    private T _value;
    public T Value
    {
        get => _value;
        set
        {
            var old = _value;
            if (SetProperty(ref _value, value))
            {
                if (!skipNextSyncBack)
                {
                    var state = MergeChanges ? UpdateState.Updating : UpdateState.OneShot;
                    SyncBack?.Invoke(value, state);
                    OnValueUpdated(old, value, state);
                }

                skipNextSyncBack = false;
            }
        }
    }

    public override object GetValue()
    {
        return Value;
    }

    public override void SetValue(object newValue, UpdateState state)
    {
        if (newValue is T tVal)
        {
            SetValueWithoutSyncBack(tVal);
            SyncBack?.Invoke(tVal, state);
        }
    }

    public bool MergeChanges
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                if (!value)
                {
                    SyncBack?.Invoke(Value, UpdateState.Finish);
                    OnValueUpdated(Value, Value, UpdateState.Finish);
                }
            }
        }
    }

    public Action<T, UpdateState> SyncBack
    {
        get;
    }


    public void SetValueWithoutSyncBack(T value)
    {
        _value = value;
        OnPropertyChanged(nameof(Value));
    }

    public PropertyViewModel(string name, string category, Action<T, UpdateState> syncBack, T defaultValue) : base(name, category)
    {
        SyncBack = syncBack;
        _value = defaultValue;
        skipNextSyncBack = true;
    }
}

public enum UpdateState
{
    OneShot,
    Updating,
    Finish
}
