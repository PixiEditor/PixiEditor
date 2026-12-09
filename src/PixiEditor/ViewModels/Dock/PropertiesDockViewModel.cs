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

    public ObservableCollection<PropertyGroupViewModel> PropertyGroups
    {
        get;
        set => SetProperty(ref field, value);
    } = new ObservableCollection<PropertyGroupViewModel>();

    public LocalizedString ObjectTitle
    {
        get;
        set => SetProperty(ref field, value);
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
            PropertyGroups = new ObservableCollection<PropertyGroupViewModel>();
            ObjectTitle = "";
            currentPropertiesObject?.PropertiesUpdated -= OnPropertiesUpdated;
            currentPropertiesObject = null;
            return;
        }

        OnPropertiesUpdated(e.NewDocument.Properties);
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
        OnPropertiesUpdated(propertiesObject.Properties);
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
            var matchingPropGroup = PropertyGroups.FirstOrDefault(x => x.Id == property.Category);
            if (matchingPropGroup == null)
            {
                matchingPropGroup = new PropertyGroupViewModel(property.Category);
                matchingPropGroup.Properties.Add(property);
                PropertyGroups.Add(matchingPropGroup);
                matchingPropGroup.ListeningObjects = listeningObjects;
            }
            else if(matchingPropGroup.Properties.All(x => x.Name != property.Name))
            {
                matchingPropGroup.Properties.Add(property);
            }
        }
    }

    private void OnPropertiesUpdated(IReadOnlyCollection<PropertyViewModel> prop)
    {
        // TODO: diff based
        PropertyGroups.Clear();
        foreach (var propVM in prop)
        {
            var matchingPropGroup = PropertyGroups.FirstOrDefault(x => x.Id == propVM.Category);
            if (matchingPropGroup == null)
            {
                matchingPropGroup = new PropertyGroupViewModel(propVM.Category);
                PropertyGroups.Add(matchingPropGroup);
                matchingPropGroup.ListeningObjects = listeningObjects;
            }

            matchingPropGroup.Properties.Add(propVM);
        }
    }
}
