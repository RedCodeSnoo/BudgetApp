namespace BudgetApp.Core.Accounts;

/// <summary>Résultat de la validation d'un nom. <see cref="Name"/> est le nom normalisé, uniquement s'il est valide.</summary>
/// <param name="Error">Raison du refus, ou <see cref="NameError.None"/>.</param>
/// <param name="Name">Nom normalisé (NFC, espaces extérieurs supprimés) ; vide si le nom est refusé.</param>
public readonly record struct NameValidation(NameError Error, string Name)
{
    public bool IsValid => Error == NameError.None;
}
