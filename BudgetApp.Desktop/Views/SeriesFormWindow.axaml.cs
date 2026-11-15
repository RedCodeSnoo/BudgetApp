using Avalonia.Controls;

namespace BudgetApp.Desktop.Views;

public partial class SeriesFormWindow : Window
{
    public SeriesFormWindow()
    {
        InitializeComponent();

        // Le curseur est dans le champ du montant dès l'ouverture.
        Opened += (_, _) => AmountBox.Focus();
    }
}
