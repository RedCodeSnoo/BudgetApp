using BudgetApp.Core.Operations;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Un choix d'une liste de filtres de la page Opérations (type, compte ou catégorie). Il ne porte que ce que le filtre de <c>Core</c> attend :
/// aucune règle n'est écrite ici. Un choix sans valeur est l'entrée « Tous… », qui ne filtre rien.
/// </summary>
public sealed class FilterChoiceViewModel : ViewModelBase
{
    private FilterChoiceViewModel(string label, long? id, OperationType? type, bool withoutCategory)
    {
        Label = label;
        Id = id;
        Type = type;
        WithoutCategory = withoutCategory;
    }

    public string Label { get; }

    /// <summary>Identifiant du compte ou de la catégorie choisi ; vide pour « Tous… » et « Sans catégorie ».</summary>
    public long? Id { get; }

    /// <summary>Type d'opération choisi ; vide pour « Toutes ».</summary>
    public OperationType? Type { get; }

    /// <summary>Vrai pour l'entrée « Sans catégorie ».</summary>
    public bool WithoutCategory { get; }

    public static FilterChoiceViewModel All(string label) => new(label, null, null, false);

    public static FilterChoiceViewModel ForType(string label, OperationType type) => new(label, null, type, false);

    public static FilterChoiceViewModel ForId(string label, long id) => new(label, id, null, false);

    public static FilterChoiceViewModel NoCategory(string label) => new(label, null, null, true);
}
