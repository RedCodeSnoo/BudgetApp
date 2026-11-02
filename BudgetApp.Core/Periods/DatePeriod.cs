namespace BudgetApp.Core.Periods;

/// <summary>
/// Période de dates calendaires (sans heure), début et fin inclus.
/// La valeur par défaut est la période d'un seul jour : le 1er janvier de l'an 1, premier jour représentable.
/// </summary>
public readonly struct DatePeriod : IEquatable<DatePeriod>
{
    private readonly DateOnly _start;
    private readonly DateOnly _end;

    /// <summary>Crée une période. Lève une <see cref="ArgumentException"/> si la fin précède le début.</summary>
    public DatePeriod(DateOnly start, DateOnly end)
    {
        if (end < start)
            throw new ArgumentException("La fin de la période précède son début.", nameof(end));

        _start = start;
        _end = end;
    }

    /// <summary>Premier jour de la période (inclus).</summary>
    public DateOnly Start => _start;

    /// <summary>Dernier jour de la période (inclus).</summary>
    public DateOnly End => _end;

    /// <summary>Nombre de jours de la période, début et fin compris.</summary>
    public int DayCount => _end.DayNumber - _start.DayNumber + 1;

    /// <summary>Indique si la date appartient à la période, début et fin compris.</summary>
    public bool Contains(DateOnly date) => date >= _start && date <= _end;

    public bool Equals(DatePeriod other) => _start == other._start && _end == other._end;

    public override bool Equals(object? obj) => obj is DatePeriod other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(_start, _end);

    public static bool operator ==(DatePeriod left, DatePeriod right) => left.Equals(right);

    public static bool operator !=(DatePeriod left, DatePeriod right) => !left.Equals(right);
}
