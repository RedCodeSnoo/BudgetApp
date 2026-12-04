using System;
using System.Collections.Generic;
using System.Linq;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Periods;
using BudgetApp.Desktop.Controls.Charts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Un graphique de la page Prévisions ouvert en grand, par-dessus l'application (demande de l'utilisateur du 2026-12-04) : évolution du solde ou
/// cash flow mois par mois, sur 6 mois, 1 an, 2 ans ou 5 ans, décalable mois par mois (le passé est réel, l'avenir prévu par le moteur de
/// prévision, habitudes comprises), pour un compte ou tous les comptes actifs. Les calculs viennent de Core.
/// </summary>
public partial class ForecastExplorerViewModel : ViewModelBase
{
    private readonly ForecastInput _input;
    private readonly Func<DateOnly> _today;
    private readonly Action _close;
    private DateOnly _start;

    /// <param name="isBalance">Évolution du solde (sinon cash flow).</param>
    public ForecastExplorerViewModel(ForecastInput input, bool isBalance, long? accountId, int months, Func<DateOnly> today, Action close)
    {
        _input = input;
        _today = today;
        _close = close;
        IsBalance = isBalance;
        Title = isBalance ? "Évolution du solde" : "Cash flow prévu";
        AccountChoices = new[] { FilterChoiceViewModel.All("Tous les comptes actifs") }
            .Concat(input.Accounts.Where(a => a.State == AccountState.Active).Select(a => FilterChoiceViewModel.ForId(a.Name, a.Id)))
            .ToList();
        _selectedAccount = AccountChoices.FirstOrDefault(c => c.Id is not null && c.Id == accountId) ?? AccountChoices[0];
        _count = months switch { <= 6 => 6, <= 12 => 12, <= 24 => 24, _ => 60 };
        _start = DefaultStart();
        Build();
    }

    public string Title { get; }

    public bool IsBalance { get; }

    public bool IsCashFlow => !IsBalance;

    public IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; }

    private FilterChoiceViewModel? _selectedAccount;

    public FilterChoiceViewModel? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (SetProperty(ref _selectedAccount, value))
                Build();
        }
    }

    private int _count;

    /// <summary>Nombre de mois affichés : 6, 12, 24 ou 60.</summary>
    public int Count
    {
        get => _count;
        private set
        {
            if (!SetProperty(ref _count, value))
                return;
            OnPropertyChanged(nameof(Is6));
            OnPropertyChanged(nameof(Is12));
            OnPropertyChanged(nameof(Is24));
            OnPropertyChanged(nameof(Is60));
            OnPropertyChanged(nameof(ShowValues));
            Build();
        }
    }

    public bool Is6 => Count == 6;

    public bool Is12 => Count == 12;

    public bool Is24 => Count == 24;

    public bool Is60 => Count == 60;

    /// <summary>Les montants sont écrits sur les barres jusqu'à un an ; au-delà, l'infobulle les donne.</summary>
    public bool ShowValues => Count <= 12;

    [ObservableProperty]
    public partial string PeriodText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> Labels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> Series { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> Overlays { get; set; } = [];

    [ObservableProperty]
    public partial int Highlight { get; set; } = -1;

    [RelayCommand]
    private void Show6() => Count = 6;

    [RelayCommand]
    private void Show12() => Count = 12;

    [RelayCommand]
    private void Show24() => Count = 24;

    [RelayCommand]
    private void Show60() => Count = 60;

    [RelayCommand]
    private void Previous()
    {
        _start = _start.AddMonths(-1);
        Build();
    }

    [RelayCommand]
    private void Next()
    {
        // Le moteur de prévision va jusqu'à dix ans.
        if (_start.AddMonths(Count - 1) < CalendarPeriods.MonthContaining(_today()).Start.AddMonths(ForecastEngine.MaxHorizonMonths))
            _start = _start.AddMonths(1);
        Build();
    }

    [RelayCommand]
    private void Today()
    {
        _start = DefaultStart();
        Build();
    }

    [RelayCommand]
    private void Close() => _close();

    // Le solde montre un peu de passé (le quart de la durée), le cash flow commence au mois en cours.
    private DateOnly DefaultStart() =>
        CalendarPeriods.MonthContaining(_today()).Start.AddMonths(IsBalance ? -Math.Max(1, Count / 4) : 0);

    private void Build()
    {
        var today = _today();
        var first = CalendarPeriods.MonthContaining(_start);
        var last = CalendarPeriods.MonthContaining(_start.AddMonths(Count - 1));
        PeriodText = $"{FrenchDate.MonthYearTitle(first.Start)} → {FrenchDate.MonthYearTitle(last.Start)}";
        IReadOnlyList<ForecastChartMonth> months;
        try
        {
            months = ForecastChartData.Months(_input, today, SelectedAccount?.Id, first, last);
        }
        catch (OverflowException)
        {
            Note = "Un montant prévu dépasse la capacité de calcul de l'application.";
            Series = [];
            return;
        }

        Labels = months.Select(m => m.Label).ToList();
        if (IsBalance)
        {
            var chart = ForecastChartData.Balance(months);
            Series = chart.Series;
            Overlays = chart.Overlays;
            Highlight = chart.Highlight;
            Note = "Une barre par mois : le solde en fin de mois. Pleines : réel ; estompées : prévu (opérations prévues, récurrentes et habitudes). Le mois en cours est mis en valeur.";
        }
        else
        {
            var chart = ForecastChartData.Flow(months, SelectedAccount?.Id is not null);
            Series = chart.Series;
            Overlays = chart.Overlays;
            Highlight = months.Select((m, i) => (m, i)).FirstOrDefault(x => x.m.IsCurrent, (null!, -1)).i;
            Note = SelectedAccount?.Id is null
                ? "Revenus et dépenses de chaque mois ; barres estompées : prévu (habitudes comprises). La courbe donne la variation du solde."
                : "Entrées et sorties du compte, virements compris ; barres estompées : prévu. La courbe donne la variation du solde.";
        }
    }
}
