namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un choix de la liste des types du formulaire : un type existant, ou l'entrée « Nouveau type… ».</summary>
public sealed class TypeChoiceViewModel : ViewModelBase
{
    public const string NewTypeLabel = "＋ Nouveau type…";

    private TypeChoiceViewModel(long id, string label, bool isNew)
    {
        Id = id;
        Label = label;
        IsNew = isNew;
    }

    public long Id { get; }

    public string Label { get; }

    /// <summary>Vrai pour l'entrée « Nouveau type… » : le type sera créé en même temps que le compte.</summary>
    public bool IsNew { get; }

    public static TypeChoiceViewModel Existing(long id, string name) => new(id, name, false);

    public static TypeChoiceViewModel NewType() => new(0, NewTypeLabel, true);
}
