using Avalonia.Controls;

namespace BudgetApp.Desktop.Views;

public partial class EnvelopeFormWindow : Window
{
    public EnvelopeFormWindow()
    {
        InitializeComponent();

        // Le curseur est dans le champ du nom dès l'ouverture.
        Opened += (_, _) => NameBox.Focus();
    }
}
