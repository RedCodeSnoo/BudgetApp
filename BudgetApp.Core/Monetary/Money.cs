namespace BudgetApp.Core.Monetary;

/// <summary>
/// Montant en euros, stocké en centimes dans un entier 64 bits signé (12,50 € = 1 250 centimes).
/// Le montant peut être positif, négatif ou nul. La valeur par défaut est zéro.
/// Toute opération qui dépasse la capacité de l'entier lève une <see cref="OverflowException"/> : il n'y a jamais de dépassement silencieux.
/// </summary>
public readonly struct Money : IEquatable<Money>, IComparable<Money>
{
    private readonly long _cents;

    private Money(long cents)
    {
        _cents = cents;
    }

    /// <summary>Montant nul. Identique à la valeur par défaut du type.</summary>
    public static Money Zero => default;

    /// <summary>Nombre de centimes (négatif pour un montant négatif).</summary>
    public long Cents => _cents;

    /// <summary>-1 pour un montant négatif, 0 pour zéro, 1 pour un montant positif.</summary>
    public int Sign => Math.Sign(_cents);

    /// <summary>Crée un montant à partir d'un nombre de centimes. Toute valeur de l'entier 64 bits est acceptée.</summary>
    public static Money FromCents(long cents) => new(cents);

    /// <summary>Opposé du montant. Lève une <see cref="OverflowException"/> pour le plus petit montant possible, dont l'opposé n'existe pas.</summary>
    public Money Negate() => new(checked(-_cents));

    public static Money operator -(Money value) => value.Negate();

    // Chaque opération est vérifiée explicitement : elle ne dépend ni d'une option du projet ni du contexte de l'appelant.
    public static Money operator +(Money left, Money right) => new(checked(left._cents + right._cents));

    public static Money operator -(Money left, Money right) => new(checked(left._cents - right._cents));

    public bool Equals(Money other) => _cents == other._cents;

    public override bool Equals(object? obj) => obj is Money other && Equals(other);

    public override int GetHashCode() => _cents.GetHashCode();

    // Comparaison directe des valeurs, sans soustraction qui pourrait dépasser la capacité.
    public int CompareTo(Money other) => _cents.CompareTo(other._cents);

    public static bool operator ==(Money left, Money right) => left.Equals(right);

    public static bool operator !=(Money left, Money right) => !left.Equals(right);

    public static bool operator <(Money left, Money right) => left._cents < right._cents;

    public static bool operator >(Money left, Money right) => left._cents > right._cents;

    public static bool operator <=(Money left, Money right) => left._cents <= right._cents;

    public static bool operator >=(Money left, Money right) => left._cents >= right._cents;
}
