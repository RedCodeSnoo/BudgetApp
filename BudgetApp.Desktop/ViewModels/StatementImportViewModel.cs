using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Import;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une colonne proposée pour la correspondance d'un CSV (index -1 : aucune).</summary>
public sealed record ColumnChoice(string Label, int Index);

/// <summary>Une ligne du relevé dans l'aperçu : case « importer », catégorie choisie, état (nouvelle, déjà saisie ?, montant nul).</summary>
public sealed partial class ImportLineViewModel : ViewModelBase
{
    private readonly Action _changed;

    public ImportLineViewModel(ImportCandidate candidate, IReadOnlyList<FilterChoiceViewModel> categoryChoices, Action changed)
    {
        Candidate = candidate;
        _changed = changed;
        DateText = FrenchDate.Format(candidate.Line.Date);
        Description = candidate.Description;
        IsIncome = candidate.Type == OperationType.Income;
        AmountText = (IsIncome ? "+" : "−") + MoneyFormatter.Format(candidate.Amount);
        CategoryChoices = categoryChoices;
        CanImport = candidate.Status != ImportLineStatus.ZeroAmount;
        IsDuplicate = candidate.Status == ImportLineStatus.Duplicate;
        StatusText = candidate.Status switch
        {
            ImportLineStatus.Duplicate => "Déjà saisie ?",
            ImportLineStatus.ZeroAmount => "Montant nul",
            _ => string.Empty,
        };
        SelectedCategory = categoryChoices.FirstOrDefault(c => c.Id is not null && c.Id == candidate.SuggestedCategoryId) ?? categoryChoices[0];
        IsSuggested = candidate.SuggestedCategoryId is not null && SelectedCategory.Id == candidate.SuggestedCategoryId;
        IsSelected = candidate.Status == ImportLineStatus.New;
    }

    public ImportCandidate Candidate { get; }

    public string DateText { get; }

    public string Description { get; }

    public string AmountText { get; }

    public bool IsIncome { get; }

    public bool CanImport { get; }

    public bool IsDuplicate { get; }

    public string StatusText { get; }

    public bool HasStatus => StatusText.Length > 0;

    /// <summary>La catégorie a été proposée d'après les opérations au libellé semblable.</summary>
    public bool IsSuggested { get; }

    public IReadOnlyList<FilterChoiceViewModel> CategoryChoices { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial FilterChoiceViewModel SelectedCategory { get; set; }

    partial void OnIsSelectedChanged(bool value) => _changed();
}

/// <summary>
/// Import d'un relevé bancaire CSV, OFX ou QIF (demande de l'utilisateur du 2026-11-25). Rien n'est enregistré avant « Importer » : l'aperçu
/// montre chaque ligne, les doublons probables (décochés), la catégorie proposée et les lignes illisibles. L'import est tout ou rien.
/// </summary>
public partial class StatementImportViewModel : ViewModelBase
{
    private const int MaxPreviewErrors = 3;
    private bool _syncingColumns;

    private readonly StatementImportRepository _import;
    private readonly IReadOnlyList<Operation> _operations;
    private readonly IReadOnlyList<Category> _categories;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;
    private readonly StatementFormat _format;
    private readonly string _text;
    private readonly CsvAnalysis? _csv;
    private IReadOnlyList<StatementLine> _lines = [];
    private bool _ready;

    public StatementImportViewModel(
        StatementImportRepository import,
        IReadOnlyList<Account> accounts,
        IReadOnlyList<Operation> operations,
        IReadOnlyList<Category> categories,
        string fileName,
        string text,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage)
    {
        _import = import;
        _operations = operations;
        _categories = categories;
        _today = today;
        _showMessage = showMessage;
        _text = text;
        _format = StatementReader.Detect(text);
        FileText = $"{fileName} — {(_format switch { StatementFormat.Ofx => "relevé OFX", StatementFormat.Qif => "relevé QIF", _ => "fichier CSV" })}";

        AccountChoices = accounts
            .Where(a => a.State == AccountState.Active)
            .OrderBy(a => a.Name, Comparer<string>.Create(NameRules.CompareForSort))
            .Select(a => FilterChoiceViewModel.ForId(a.Name, a.Id))
            .ToList();
        SelectedAccount = AccountChoices.FirstOrDefault();

        ExpenseChoices = Choices(CategoryKind.Expense);
        IncomeChoices = Choices(CategoryKind.Income);

        if (_format == StatementFormat.Csv)
        {
            _csv = CsvStatement.Analyze(text);
            var width = _csv.Rows.Count == 0 ? 0 : _csv.Rows.Max(r => r.Count);
            var sample = _csv.Rows.Skip(_csv.HeaderIndex + 1).FirstOrDefault() ?? [];
            ColumnChoices = new[] { new ColumnChoice("(aucune)", -1) }
                .Concat(Enumerable.Range(0, width).Select(i => new ColumnChoice(ColumnLabel(i, sample), i)))
                .ToList();
            var map = _csv.SuggestedMap;
            DateColumn = Column(map?.Date);
            DescriptionColumn = Column(map?.Description);
            AmountColumn = Column(map?.Amount);
            DebitColumn = Column(map?.Debit);
            CreditColumn = Column(map?.Credit);
            NeedsMapping = map is null;
        }

        _ready = true;
        Read();
    }

    public event Action<bool>? CloseRequested;

    public string FileText { get; }

    public bool IsCsv => _format == StatementFormat.Csv;

    public IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; }

    public IReadOnlyList<FilterChoiceViewModel> ExpenseChoices { get; }

    public IReadOnlyList<FilterChoiceViewModel> IncomeChoices { get; }

    public IReadOnlyList<ColumnChoice> ColumnChoices { get; } = [];

    /// <summary>Les colonnes n'ont pas été reconnues par leur nom : l'utilisateur doit les indiquer.</summary>
    public bool NeedsMapping { get; }

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial ColumnChoice? DateColumn { get; set; }

    [ObservableProperty]
    public partial ColumnChoice? DescriptionColumn { get; set; }

    [ObservableProperty]
    public partial ColumnChoice? AmountColumn { get; set; }

    [ObservableProperty]
    public partial ColumnChoice? DebitColumn { get; set; }

    [ObservableProperty]
    public partial ColumnChoice? CreditColumn { get; set; }

    [ObservableProperty]
    public partial bool MarkChecked { get; set; } = true;

    [ObservableProperty]
    public partial IReadOnlyList<ImportLineViewModel> Lines { get; set; } = [];

    [ObservableProperty]
    public partial string ErrorsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProblemText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanImport { get; set; }

    public bool HasErrors => ErrorsText.Length > 0;

    public bool HasProblem => ProblemText.Length > 0;

    public bool HasLines => Lines.Count > 0;

    partial void OnErrorsTextChanged(string value) => OnPropertyChanged(nameof(HasErrors));

    partial void OnProblemTextChanged(string value) => OnPropertyChanged(nameof(HasProblem));

    partial void OnLinesChanged(IReadOnlyList<ImportLineViewModel> value) => OnPropertyChanged(nameof(HasLines));

    partial void OnSelectedAccountChanged(FilterChoiceViewModel? value) => Plan();

    partial void OnDateColumnChanged(ColumnChoice? value) => Read();

    partial void OnDescriptionColumnChanged(ColumnChoice? value) => Read();

    // Un fichier a soit une colonne « montant » (+ ou −), soit deux colonnes « débit » et « crédit » : choisir l'une vide l'autre (correction du
    // 2026-11-29 : les deux à la fois rendaient toutes les lignes illisibles).
    partial void OnAmountColumnChanged(ColumnChoice? value)
    {
        if (!_syncingColumns && value is { Index: >= 0 })
        {
            _syncingColumns = true;
            DebitColumn = Column(null);
            CreditColumn = Column(null);
            _syncingColumns = false;
        }

        if (!_syncingColumns)
            Read();
    }

    partial void OnDebitColumnChanged(ColumnChoice? value) => OnDebitOrCreditChanged(value);

    partial void OnCreditColumnChanged(ColumnChoice? value) => OnDebitOrCreditChanged(value);

    private void OnDebitOrCreditChanged(ColumnChoice? value)
    {
        if (!_syncingColumns && value is { Index: >= 0 } && AmountColumn is { Index: >= 0 })
        {
            _syncingColumns = true;
            AmountColumn = Column(null);
            _syncingColumns = false;
        }

        if (!_syncingColumns)
            Read();
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var line in Lines.Where(l => l.CanImport))
            line.IsSelected = true;
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var line in Lines)
            line.IsSelected = false;
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        if (SelectedAccount?.Id is not { } accountId)
            return;
        var chosen = Lines.Where(l => l.IsSelected && l.CanImport).ToList();
        if (chosen.Count == 0)
            return;

        var items = chosen
            .Select(l => new ImportItem(ImportPlanner.ToInput(l.Candidate, accountId, l.SelectedCategory.Id), MarkChecked))
            .ToList();
        ImportResult result;
        try
        {
            result = _import.Import(items, _today());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Import non effectué", "Le relevé n'a pas pu être importé. Aucune opération n'a été créée.");
            return;
        }

        if (result.Status == ImportStatus.Imported)
        {
            var planned = chosen.Count(l => l.Candidate.Line.Date > _today());
            var detail = planned > 0 ? $" Dont {planned} datée(s) après aujourd'hui, enregistrée(s) comme opérations prévues." : string.Empty;
            await _showMessage("Relevé importé", $"{result.Created} opération(s) créée(s) sur le compte « {SelectedAccount.Label} ».{detail}");
            CloseRequested?.Invoke(true);
            return;
        }

        var line = result.InvalidIndex is { } index ? chosen[index] : null;
        var errors = string.Join(" ", result.Errors.Select(Message));
        ProblemText = line is null
            ? "Une opération est refusée : rien n'a été importé."
            : $"La ligne du {line.DateText} « {line.Description} » est refusée ({errors}). Rien n'a été importé : décochez-la ou corrigez-la.";
    }

    private void Read()
    {
        if (!_ready)
            return;
        StatementReadResult read;
        if (_format == StatementFormat.Ofx)
        {
            read = OfxStatement.Read(_text);
        }
        else if (_format == StatementFormat.Qif)
        {
            read = QifStatement.Read(_text);
        }
        else
        {
            var map = new CsvColumnMap(
                DateColumn?.Index ?? -1, DescriptionColumn?.Index ?? -1, Index(AmountColumn), Index(DebitColumn), Index(CreditColumn));
            if (!map.IsComplete)
            {
                _lines = [];
                ErrorsText = string.Empty;
                ProblemText = "Indiquez au moins la colonne de la date, celle du libellé et celle du montant (ou du débit et du crédit).";
                Plan();
                return;
            }

            read = CsvStatement.Read(_csv!.Rows, _csv.HeaderIndex, map);
        }

        _lines = read.Lines;
        if (read.Lines.Count == 0 && read.Errors.Count > 0)
        {
            // Aucune ligne lisible : c'est presque toujours une mauvaise colonne choisie, pas un fichier abîmé.
            ProblemText = "Aucune ligne n'a pu être lue avec ces colonnes. Vérifiez la colonne de la date et celle du montant (ou du débit et du crédit) : "
                + "elle doit contenir des montants comme « -12,50 ». Exemple : ligne " + read.Errors[0].LineNumber + ", " + read.Errors[0].Message + ".";
            ErrorsText = string.Empty;
        }
        else
        {
            ProblemText = read.Lines.Count == 0 ? "Aucune opération n'a été trouvée dans ce fichier." : string.Empty;
            ErrorsText = read.Errors.Count == 0
                ? string.Empty
                : $"{read.Errors.Count} ligne(s) illisible(s), non importée(s) : "
                  + string.Join(" ; ", read.Errors.Take(MaxPreviewErrors).Select(e => $"ligne {e.LineNumber}, {e.Message}"))
                  + (read.Errors.Count > MaxPreviewErrors ? " ; …" : ".");
        }
        Plan();
    }

    private void Plan()
    {
        if (!_ready)
            return;
        if (SelectedAccount?.Id is not { } accountId)
        {
            Lines = [];
            ProblemText = "Aucun compte actif : créez d'abord un compte sur la page Comptes.";
            UpdateSummary();
            return;
        }

        var candidates = ImportPlanner.Plan(_lines, accountId, _operations, _categories);
        Lines = candidates.Select(c => new ImportLineViewModel(c, c.Type == OperationType.Income ? IncomeChoices : ExpenseChoices, UpdateSummary)).ToList();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var chosen = Lines.Where(l => l.IsSelected && l.CanImport).ToList();
        var duplicates = Lines.Count(l => l.IsDuplicate);
        Money expenses = Money.Zero, income = Money.Zero;
        try
        {
            foreach (var line in chosen)
            {
                if (line.Candidate.Type == OperationType.Income)
                    income += line.Candidate.Amount;
                else
                    expenses += line.Candidate.Amount;
            }
        }
        catch (OverflowException)
        {
            SummaryText = "Les totaux dépassent la capacité de calcul de l'application.";
            CanImport = false;
            return;
        }

        SummaryText = $"{chosen.Count} ligne(s) sur {Lines.Count} à importer : {chosen.Count(l => !l.IsIncome)} dépense(s) pour {MoneyFormatter.Format(expenses)}, "
            + $"{chosen.Count(l => l.IsIncome)} revenu(s) pour {MoneyFormatter.Format(income)}."
            + (duplicates > 0 ? $" {duplicates} ligne(s) semblent déjà saisies (même date, même montant) : elles sont décochées." : string.Empty);
        CanImport = chosen.Count > 0 && SelectedAccount?.Id is not null;
    }

    private static string Message(OperationError error)
    {
        var name = error.ToString();
        return name.StartsWith("Description", StringComparison.Ordinal) ? OperationMessages.ForDescription(error)
            : name.StartsWith("Account", StringComparison.Ordinal) ? OperationMessages.ForAccount(error)
            : name.StartsWith("Category", StringComparison.Ordinal) ? OperationMessages.ForCategory(error)
            : name.StartsWith("Amount", StringComparison.Ordinal) ? OperationMessages.ForAmount(error)
            : "opération non valide";
    }

    private IReadOnlyList<FilterChoiceViewModel> Choices(CategoryKind kind) =>
        new[] { FilterChoiceViewModel.All("Sans catégorie") }
            .Concat(_categories
                .Where(c => c.Kind == kind && c.State == CategoryState.Active)
                .OrderBy(c => c, CategoryOrdering.Instance)
                .Select(c => FilterChoiceViewModel.ForId(c.Name, c.Id)))
            .ToList();

    private ColumnChoice? Column(int? index) => ColumnChoices.FirstOrDefault(c => c.Index == (index ?? -1));

    private static int? Index(ColumnChoice? choice) => choice is { Index: >= 0 } c ? c.Index : null;

    private string ColumnLabel(int index, IReadOnlyList<string> sample)
    {
        var header = _csv!.HeaderIndex >= 0 && index < _csv.Headers.Count && _csv.Headers[index].Length > 0 ? _csv.Headers[index] : $"Colonne {index + 1}";
        var example = index < sample.Count && sample[index].Length > 0 ? sample[index] : null;
        if (example is { Length: > 24 })
            example = example[..24] + "…";
        return example is null ? header : $"{header} (ex. : {example})";
    }
}
