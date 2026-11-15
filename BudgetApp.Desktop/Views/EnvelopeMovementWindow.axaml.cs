using Avalonia.Controls;

namespace BudgetApp.Desktop.Views;

public partial class EnvelopeMovementWindow : Window
{
    public EnvelopeMovementWindow()
    {
        InitializeComponent();

        // Le curseur est dans le champ du montant dès l'ouverture.
        Opened += (_, _) => AmountBox.Focus();
    }
}
