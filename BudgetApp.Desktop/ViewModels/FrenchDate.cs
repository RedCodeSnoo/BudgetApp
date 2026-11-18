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

    /// <summary>« novembre 2026 ».</summary>
    private static readonly string[] ShortMonths = ["janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc."];

    /// <summary>Mois abrégé pour un axe de graphique : « nov. 26 ».</summary>
    public static string ShortMonth(DateOnly date) => $"{ShortMonths[date.Month - 1]} {date.Year % 100:00}";

    public static string MonthYear(DateOnly date) => date.ToString("MMMM yyyy", French);

    /// <summary>« Novembre 2026 » (majuscule initiale, pour un titre).</summary>
    public static string MonthYearTitle(DateOnly date)
    {
        var text = MonthYear(date);
        return char.ToUpper(text[0], French) + text[1..];
    }

    /// <summary>« 4 novembre 2026 ».</summary>
    public static string Long(DateOnly date) => date.ToString("d MMMM yyyy", French);

    /// <summary>
    /// Une période au format long : « du 2 au 8 novembre 2026 », « du 30 novembre au 6 décembre 2026 » ou « du 28 décembre 2026 au 3 janvier 2027 ».
    /// </summary>
    public static string Range(DateOnly start, DateOnly end)
    {
        if (start.Year != end.Year)
            return $"du {Long(start)} au {Long(end)}";
        if (start.Month != end.Month)
            return $"du {start.ToString("d MMMM", French)} au {Long(end)}";
        return $"du {start.Day} au {Long(end)}";
    }
}
