using System.Text;

namespace BudgetApp.Core.Monetary;

/// <summary>
/// Affichage d'un pourcentage donné en dixièmes de pour cent (point 28 : une décimale, arrondi explicite fait en amont) :
/// 452 → « 45,2 % ». Conventions françaises comme pour les montants (décision D8.4) : virgule décimale, espace fine insécable
/// avant « % » et entre les milliers, signe moins typographique.
/// </summary>
public static class PercentFormatter
{
    public static string FormatTenths(long tenths)
    {
        var magnitude = tenths < 0 ? (ulong)~tenths + 1UL : (ulong)tenths;
        var whole = (magnitude / 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var fraction = (int)(magnitude % 10);

        var builder = new StringBuilder(whole.Length + 8);
        if (tenths < 0)
            builder.Append(MoneyFormatter.MinusSign);

        for (var index = 0; index < whole.Length; index++)
        {
            if (index > 0 && (whole.Length - index) % 3 == 0)
                builder.Append(MoneyFormatter.ThousandsSeparator);
            builder.Append(whole[index]);
        }

        builder.Append(MoneyFormatter.DecimalSeparator).Append((char)('0' + fraction)).Append(' ').Append('%');
        return builder.ToString();
    }
}
