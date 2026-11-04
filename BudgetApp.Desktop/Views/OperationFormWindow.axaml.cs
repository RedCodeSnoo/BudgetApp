using Avalonia.Controls;

namespace BudgetApp.Desktop.Views;

public partial class OperationFormWindow : Window
{
    public OperationFormWindow()
    {
        InitializeComponent();

        // Le curseur est dans le champ « Montant » dès l'ouverture.
        Opened += (_, _) => AmountBox.Focus();
    }
}
