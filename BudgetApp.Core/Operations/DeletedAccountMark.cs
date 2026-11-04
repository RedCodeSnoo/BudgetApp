namespace BudgetApp.Core.Operations;

/// <summary>
/// Mention enregistrée sur un virement dont l'un des deux comptes a été supprimé (§7.4, point 30 du §28, version 2.9) :
/// le virement est conservé sur le compte restant, avec une mention explicite et sans le nom de l'ancien compte.
/// Les valeurs numériques sont stockées en base : elles ne changent jamais.
/// </summary>
public enum DeletedAccountMark
{
    /// <summary>Aucun compte supprimé : le virement relie encore ses deux comptes (ou l'opération n'est pas un virement).</summary>
    None = 0,

    /// <summary>Le compte source a été supprimé : virement reçu par le compte conservé, « compte d'origine supprimé ».</summary>
    SourceDeleted = 1,

    /// <summary>Le compte destinataire a été supprimé : virement envoyé par le compte conservé, « compte destinataire supprimé ».</summary>
    DestinationDeleted = 2,
}
