using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PixiEditor.ViewModels.Document.Properties;

internal class PropertyGroupViewModel : ObservableObject
{
    public string Id { get; }

    public List<IPropertiesObject> ListeningObjects { get; set; }

    public ObservableCollection<PropertyViewModel> Properties
    {
        get;
        set
        {
            var old = field;
            if (SetProperty(ref field, value))
            {
                if (old != null)
                {
                    old.CollectionChanged -= OnPropCollectionChanged;
                    foreach (var propertyViewModel in old)
                    {
                        propertyViewModel.ValueUpdated -= OnValueUpdated;
                    }
                }

                if (value != null)
                {
                    value.CollectionChanged += OnPropCollectionChanged;
                    foreach (var newProp in value)
                    {
                        newProp.ValueUpdated += OnValueUpdated;
                    }
                }
            }
        }
    } = new ObservableCollection<PropertyViewModel>();

    public PropertyGroupViewModel(string id)
    {
        Id = id;
    }

    private void OnPropCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (var item in e.OldItems)
            {
                if (item is PropertyViewModel propertyViewModel)
                {
                    propertyViewModel.ValueUpdated -= OnValueUpdated;
                }
            }
        }

        if (e.NewItems != null)
        {
            foreach (var eNewItem in e.NewItems)
            {
                if (eNewItem is PropertyViewModel propertyViewModel)
                {
                    if (e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Replace)
                    {
                        propertyViewModel.ValueUpdated += OnValueUpdated;
                    }
                    else
                    {
                        propertyViewModel.ValueUpdated -= OnValueUpdated;
                    }
                }
            }
        }
    }


    private void OnValueUpdated(PropertyViewModel source, object old, object newValue, UpdateState state)
    {
        foreach (var propertyObject in ListeningObjects)
        {
            var prop = propertyObject.Properties.FirstOrDefault(x => x.Name == source.Name);
            if (prop == source || prop == null) continue;

            var propValue = prop.GetValue();
            if (old is double oldNumber && newValue is double newNumber &&
                propValue is double propNumber)
            {
                double delta = newNumber - oldNumber;
                prop?.SetValue(propNumber + delta, state);
            }
            else
            {
                prop?.SetValue(newValue, state);
            }
        }
    }
}
