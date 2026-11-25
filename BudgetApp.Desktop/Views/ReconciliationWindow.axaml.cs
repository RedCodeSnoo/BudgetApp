using Avalonia.Controls;

namespace BudgetApp.Desktop.Views;

public partial class ReconciliationWindow : Window
{
    public ReconciliationWindow()
    {
        InitializeComponent();

        // Le curseur est dans le champ du solde du relevé dès l'ouverture.
        Opened += (_, _) => BalanceBox.Focus();
    }
}
