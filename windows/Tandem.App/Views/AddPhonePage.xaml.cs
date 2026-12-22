using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Tandem.App.Views;

/// <summary>The setup guide for one more phone, while another one may be connected and in use.</summary>
public sealed partial class AddPhonePage : Page
{
    public AddPhonePage() => InitializeComponent();

    private void Guide_Finished(object? sender, EventArgs e) =>
        (((App)Application.Current).Window as MainWindow)?.NavigateTo("home");
}
