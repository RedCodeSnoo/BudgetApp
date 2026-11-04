using Avalonia.Controls;

namespace BudgetApp.Desktop.Views;

public partial class CategoryFormWindow : Window
{
    public CategoryFormWindow()
    {
        InitializeComponent();

        // Le curseur est dans le champ « Nom » dès l'ouverture.
        Opened += (_, _) => NameBox.Focus();
    }
}
