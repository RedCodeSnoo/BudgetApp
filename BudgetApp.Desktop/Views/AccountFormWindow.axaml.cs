using Avalonia.Controls;

namespace BudgetApp.Desktop.Views;

public partial class AccountFormWindow : Window
{
    public AccountFormWindow()
    {
        InitializeComponent();

        // Le curseur est dans le champ « Nom » dès l'ouverture.
        Opened += (_, _) => NameBox.Focus();
    }
}
