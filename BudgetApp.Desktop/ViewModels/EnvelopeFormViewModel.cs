using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Envelopes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Formulaire d'une enveloppe (§7.5) : nom, objectif et date cible facultatifs, catégorie dont les nouvelles dépenses sont proposées dans
/// l'enveloppe (règle facultative, jamais rétroactive). Les règles viennent de <c>Core</c> (<see cref="EnvelopeRules"/>) et du dépôt.
/// </summary>
public partial class EnvelopeFormViewModel : ViewModelBase
{
    private readonly EnvelopeRepository _repository;
    private readonly Envelope? _editing;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;

    public EnvelopeFormViewModel(
        EnvelopeRepository repository,
        IReadOnlyList<Category> categories,
        Envelope? editing,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage)
    {
        _repository = repository;
        _editing = editing;
        _today = today;
        _showMessage = showMessage;

        Title = editing is null ? "Nouvelle enveloppe" : "Modifier l'enveloppe";
        RuleChoices = new[] { FilterChoiceViewModel.All("Aucune") }
            .Concat(categories
                .Where(c => c.Kind == CategoryKind.Expense && (c.State == CategoryState.Active || c.Id == editing?.RuleCategoryId))
                .Select(c => FilterChoiceViewModel.ForId(c.State == CategoryState.Inactive ? c.Name + " (inactive)" : c.Name, c.Id)))
            .ToList();
        Name = editing?.Name ?? string.Empty;
        TargetText = editing?.Target is { } target ? MoneyFormatter.Format(target) : string.Empty;
        TargetDateText = editing?.TargetDate is { } date ? FrenchDate.Format(date) : string.Empty;
        SelectedRule = RuleChoices.FirstOrDefault(c => c.Id is not null && c.Id == editing?.RuleCategoryId) ?? RuleChoices[0];
    }

    public event Action<bool>? CloseRequested;

    public string Title { get; }

    public IReadOnlyList<FilterChoiceViewModel> RuleChoices { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetDateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedRule { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNameError))]
    public partial string NameError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetError))]
    public partial string TargetError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetDateError))]
    public partial string TargetDateError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRuleError))]
    public partial string RuleError { get; set; } = string.Empty;

    public bool HasNameError => NameError.Length > 0;

    public bool HasTargetError => TargetError.Length > 0;

    public bool HasTargetDateError => TargetDateError.Length > 0;

    public bool HasRuleError => RuleError.Length > 0;

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private async Task SaveAsync()
    {
        NameError = TargetError = TargetDateError = RuleError = string.Empty;
        var invalid = false;

        Money? target = null;
        if (!string.IsNullOrWhiteSpace(TargetText))
        {
            var parsed = MoneyParser.Parse(TargetText);
            if (parsed.IsSuccess)
            {
                target = parsed.Value;
            }
            else
            {
                TargetError = AccountMessages.For(parsed.Error!.Value);
                invalid = true;
            }
        }

        DateOnly? targetDate = null;
        if (!string.IsNullOrWhiteSpace(TargetDateText))
        {
            if (FrenchDate.TryParse(TargetDateText, out var date))
            {
                targetDate = date;
            }
            else
            {
                TargetDateError = SeriesMessages.EndDateInvalid;
                invalid = true;
            }
        }

        if (invalid)
            return;

        var input = new EnvelopeInput(Name, _editing?.ColorKey, target, targetDate, SelectedRule?.Id);
        EnvelopeSaveResult result;
        try
        {
            result = _editing is null ? _repository.Create(input, _today()) : _repository.Update(_editing.Id, input);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Enveloppe non enregistrée", "L'enveloppe n'a pas pu être enregistrée. Rien n'a été modifié.");
            return;
        }

        switch (result.Status)
        {
            case EnvelopeSaveStatus.Saved:
                CloseRequested?.Invoke(true);
                break;
            case EnvelopeSaveStatus.DuplicateName:
                NameError = "Une enveloppe porte déjà ce nom.";
                break;
            case EnvelopeSaveStatus.RuleCategoryTaken:
                RuleError = "Cette catégorie sert déjà de règle à une autre enveloppe.";
                break;
            case EnvelopeSaveStatus.RuleCategoryInvalid:
                RuleError = "Cette catégorie n'existe plus ou n'est pas une catégorie de dépense.";
                break;
            case EnvelopeSaveStatus.NotFound:
                await _showMessage("Enveloppe introuvable", "Cette enveloppe n'existe plus. La liste a été actualisée.");
                CloseRequested?.Invoke(true);
                break;
            default:
                foreach (var error in result.Errors)
                {
                    if (error == EnvelopeError.NameInvalid)
                        NameError = "Saisissez un nom de 50 caractères au plus.";
                    else if (error == EnvelopeError.TargetNotPositive)
                        TargetError = "L'objectif doit être supérieur à zéro, ou laissé vide.";
                }

                break;
        }
    }
}
