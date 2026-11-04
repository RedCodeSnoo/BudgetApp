using System;
using System.Globalization;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Saisie et affichage des dates au format français « jj/mm/aaaa » (conversion de présentation : la règle de calendrier reste dans <c>Core</c>).</summary>
internal static class FrenchDate
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly string[] Formats = ["dd/MM/yyyy", "d/M/yyyy"];

    public static bool TryParse(string? text, out DateOnly date)
    {
        date = default;
        return !string.IsNullOrWhiteSpace(text)
            && DateOnly.TryParseExact(text.Trim(), Formats, French, DateTimeStyles.None, out date);
    }

    public static string Format(DateOnly date) => date.ToString("dd/MM/yyyy", French);
}
