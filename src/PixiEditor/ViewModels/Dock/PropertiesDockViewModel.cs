using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Threading;
using AvaloniaEdit.Utils;
using PixiEditor.Models.Handlers;
using PixiEditor.UI.Common.Localization;
using PixiEditor.ViewModels.Document;
using PixiEditor.ViewModels.Document.Properties;

namespace PixiEditor.ViewModels.Dock;

internal class PropertiesDockViewModel : DockableViewModel
{
    public override string Id { get; } = "Properties";
    public override string Title => new LocalizedString("PROPERTIES_TITLE");
    public override bool CanFloat { get; } = true;
    public override bool CanClose { get; } = true;

    public DocumentManagerViewModel DocumentManagerViewModel { get; }

    public LocalizedString ObjectTitle
    {
        get;
        set => SetProperty(ref field, value);
    }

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

    private IPropertiesObject? currentPropertiesObject;
    private List<IPropertiesObject> listeningObjects = new List<IPropertiesObject>();

    public PropertiesDockViewModel(DocumentManagerViewModel documentManagerViewModel)
    {
        DocumentManagerViewModel = documentManagerViewModel;
        DocumentManagerViewModel.ActiveDocumentChanged += DocumentManagerViewModelOnActiveDocumentChanged;
    }

    private void DocumentManagerViewModelOnActiveDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        if (e.OldDocument != null)
        {
            e.OldDocument.PropertyChanged += NewDocumentOnPropertyChanged;
        }

        if (e.NewDocument == null)
        {
            Properties = new ObservableCollection<PropertyViewModel>();
            ObjectTitle = "";
            currentPropertiesObject?.PropertiesUpdated -= OnPropertiesUpdated;
            currentPropertiesObject = null;
            return;
        }

        Properties = new ObservableCollection<PropertyViewModel>(e.NewDocument.Properties);
        ObjectTitle = e.NewDocument.LabelKey;

        currentPropertiesObject?.PropertiesUpdated -= OnPropertiesUpdated;
        e.NewDocument.PropertyChanged += NewDocumentOnPropertyChanged;

        currentPropertiesObject = e.NewDocument;

        currentPropertiesObject?.PropertiesUpdated += OnPropertiesUpdated;
    }

    private void NewDocumentOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentViewModel.SelectedStructureMember) ||
            e.PropertyName == nameof(DocumentViewModel.SoftSelectedStructureMembers))
        {
            if (DocumentManagerViewModel.ActiveDocument.SelectedStructureMember is IPropertiesObject propertiesObject)
            {
                if (DocumentManagerViewModel.ActiveDocument.SelectedMembers.Count == 1)
                {
                    var controller = DocumentManagerViewModel.ActiveDocument.CreatePropertiesController();
                    SetFromPropertiesObject(propertiesObject, controller);
                }
                else
                {
                    var propertyObjects = DocumentManagerViewModel.ActiveDocument.SelectedMembers.Select(x =>
                            DocumentManagerViewModel.ActiveDocument.StructureHelper.Find(x) as IPropertiesObject)
                        .Where(x => x != null).ToList();
                    SetCommonProperties(propertyObjects);
                }
            }
            else
            {
                var controller = DocumentManagerViewModel.ActiveDocument.CreatePropertiesController();
                SetFromPropertiesObject(DocumentManagerViewModel.ActiveDocument, controller);
            }
        }
    }

    private void SetFromPropertiesObject(IPropertiesObject propertiesObject, PropertyUpdateController updateController)
    {
        foreach (var listeningObject in listeningObjects)
        {
            listeningObject?.StopUpdates();
        }

        listeningObjects?.Clear();

        currentPropertiesObject?.StopUpdates();
        currentPropertiesObject?.PropertiesUpdated -= OnPropertiesUpdated;
        Properties = new ObservableCollection<PropertyViewModel>(propertiesObject.Properties);
        ObjectTitle = propertiesObject.LabelKey;
        currentPropertiesObject = propertiesObject;
        currentPropertiesObject?.PropertiesUpdated += OnPropertiesUpdated;
        currentPropertiesObject.StartUpdates(updateController);
    }

    private void SetCommonProperties(List<IPropertiesObject?> propertyObjects)
    {
        PropertyUpdateController controller = DocumentManagerViewModel.ActiveDocument.CreatePropertiesController();
        for (var index = 0; index < propertyObjects.Count; index++)
        {
            var propertyObject = propertyObjects[index];
            if (index == 0)
            {
                SetFromPropertiesObject(propertyObject, controller);
            }
            else
            {
                AddMissingProperties(propertyObject);
                listeningObjects.Add(propertyObject);
                propertyObject.StartUpdates(controller);
            }
        }
    }

    private void AddMissingProperties(IPropertiesObject? propertyObject)
    {
        foreach (var property in propertyObject.Properties)
        {
            if (Properties.All(x => x.Name != property.Name))
            {
                Properties.Add(property);
            }
        }
    }

    private void OnPropertiesUpdated(IReadOnlyCollection<PropertyViewModel> prop)
    {
        Properties = new ObservableCollection<PropertyViewModel>(prop);
    }

    private void OnValueUpdated(PropertyViewModel source, object old, object newValue, UpdateState state)
    {
        foreach (var propertyObject in listeningObjects)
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
