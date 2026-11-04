namespace BudgetApp.Core.Operations;

/// <summary>Longueurs maximales des textes d'une opération, en caractères visibles (éléments de texte Unicode).</summary>
public static class OperationLimits
{
    /// <summary>Description : obligatoire, 100 caractères au plus (§28, point 37, version 2.9).</summary>
    public const int DescriptionMaxLength = 100;

    /// <summary>Note facultative : 500 caractères au plus, sauts de ligne autorisés.</summary>
    public const int NoteMaxLength = 500;

    /// <summary>Motif facultatif d'un ajustement : 100 caractères au plus, sur une seule ligne (choix de l'implémentation, la spécification ne fixe pas de longueur).</summary>
    public const int ReasonMaxLength = 100;
}
