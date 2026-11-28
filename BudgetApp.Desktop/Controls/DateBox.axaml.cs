using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using BudgetApp.Desktop.ViewModels;

namespace BudgetApp.Desktop.Controls;

/// <summary>
/// Saisie d'une date au format jj/mm/aaaa (demande de l'utilisateur du 2026-11-28) : on tape seulement les chiffres, les barres obliques
/// s'ajoutent toutes seules (« 25112026 » devient « 25/11/2026 ») ; le bouton ouvre un calendrier (semaine du lundi au dimanche).
/// <see cref="Text"/> reste un texte : la vérification de la date est faite par le ViewModel, comme avant.
/// </summary>
public partial class DateBox : UserControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<DateBox, string?>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> PlaceholderProperty =
        AvaloniaProperty.Register<DateBox, string?>(nameof(Placeholder), "jj/mm/aaaa");

    private bool _updating;

    public DateBox()
    {
        InitializeComponent();
        Input.TextChanged += (_, _) => OnInputChanged();
        CalendarButton.Flyout!.Opened += (_, _) => OnCalendarOpened();
        Picker.SelectedDatesChanged += (_, _) => OnDatePicked();
        Input.PlaceholderText = Placeholder;
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    /// <summary>Le champ de saisie, pour lui donner le focus à l'ouverture d'une fenêtre.</summary>
    public TextBox InputBox => Input;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty && !_updating && Input.Text != Text)
        {
            _updating = true;
            Input.Text = Text;
            _updating = false;
        }
        else if (change.Property == PlaceholderProperty)
        {
            Input.PlaceholderText = Placeholder;
        }
    }

    private void OnInputChanged()
    {
        if (_updating)
            return;
        var formatted = DateMask.Format(Input.Text);
        _updating = true;
        if (formatted != Input.Text)
        {
            Input.Text = formatted;
            Input.CaretIndex = formatted.Length;
        }

        Text = formatted;
        _updating = false;
    }

    private void OnCalendarOpened()
    {
        var date = FrenchDate.TryParse(Text, out var parsed) ? parsed : DateOnly.FromDateTime(DateTime.Today);
        _updating = true;
        Picker.SelectedDate = FrenchDate.TryParse(Text, out _) ? date.ToDateTime(TimeOnly.MinValue) : null;
        Picker.DisplayDate = date.ToDateTime(TimeOnly.MinValue);
        _updating = false;
    }

    private void OnDatePicked()
    {
        if (_updating || Picker.SelectedDate is not { } picked)
            return;
        Text = FrenchDate.Format(DateOnly.FromDateTime(picked));
        CalendarButton.Flyout?.Hide();
        Input.Focus();
    }
}

/// <summary>
/// Mise en forme d'une date pendant la frappe : les chiffres remplissent le jour (2), le mois (2) puis l'année (4) et les « / » se placent seuls
/// (« 25112026 » → « 25/11/2026 »). Un séparateur tapé (/, point, tiret, espace) termine le jour ou le mois en ajoutant le zéro manquant
/// (« 1/3/2026 » → « 01/03/2026 »). Aucun « / » n'est ajouté sans qu'on l'ait tapé ou qu'un chiffre le suive : l'effacement reste naturel.
/// </summary>
public static class DateMask
{
    private static readonly int[] Lengths = [2, 2, 4];

    public static string Format(string? text)
    {
        var parts = new System.Collections.Generic.List<string> { string.Empty };
        foreach (var c in text ?? string.Empty)
        {
            var index = parts.Count - 1;
            if (char.IsAsciiDigit(c))
            {
                if (parts[index].Length == Lengths[index])
                {
                    if (index == Lengths.Length - 1)
                        continue;
                    parts.Add(string.Empty);
                    index++;
                }

                parts[index] += c;
            }
            else if (c is '/' or '.' or '-' or ' ' && parts[index].Length > 0 && index < Lengths.Length - 1)
            {
                if (parts[index].Length == 1)
                    parts[index] = "0" + parts[index];
                parts.Add(string.Empty);
            }
        }

        return string.Join("/", parts);
    }
}
