using Avalonia.Controls;

namespace BudgetApp.Desktop.Views;

public partial class BudgetFormWindow : Window
{
    public BudgetFormWindow()
    {
        InitializeComponent();

        // Le curseur est dans le champ du montant dès l'ouverture.
        Opened += (_, _) => AmountBox.Focus();
    }
}
