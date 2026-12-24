using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using TerrariaWorldSwitcher;
using UI.Views;

namespace UI;

public partial class MainWindow : Window
{
    //which game the lists are showing (vanilla and tModLoader keep their worlds in different folders)
    public GameEdition Edition { get; private set; }

    public MainWindow()
    {
        InitializeComponent();

        var settings = AppServices.LoadSettings();
        Edition = settings.Edition;
        NameInput.Text = settings.DisplayName;
        ShowEdition();

        NavigateToWorldList(); //default page at start
    }

    // Méthodes de navigation
    public void NavigateToWorldList()
    {
        PageContent.Content = new WorldListView(this);
    }

    public void NavigateToWorldDetails(WorldInfo world)
    {
        PageContent.Content = new WorldDetailsView(this, world);
    }

    public void NavigateToWorldHistory(WorldInfo world)
    {
        PageContent.Content = new WorldHistoryView(this, world);
    }

    //While a world is being sent, switching game / receiving / renaming would pull the page away from under the transfer
    public void SetBusy(bool busy)
    {
        TModLoaderOption.IsEnabled = !busy;
        VanillaOption.IsEnabled = !busy;
        NameInput.IsEnabled = !busy;
        ReceiveButton.IsEnabled = !busy;
    }

    private void ShowEdition()
    {
        TModLoaderOption.IsChecked = Edition == GameEdition.TModLoader;
        VanillaOption.IsChecked = Edition == GameEdition.Vanilla;
    }

    private void OnEditionClicked(object? sender, RoutedEventArgs e)
    {
        var clicked = ReferenceEquals(sender, VanillaOption) ? GameEdition.Vanilla : GameEdition.TModLoader;
        bool changed = clicked != Edition;

        Edition = clicked;
        ShowEdition(); //a toggle button un-checks itself when clicked twice, put both back in sync

        if (!changed) return;

        AppServices.UpdateSettings(s => s.Edition = clicked);
        NavigateToWorldList();
    }

    private void OnNameLostFocus(object? sender, RoutedEventArgs e) => SaveName();

    private void OnNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;

        SaveName();
        PageContent.Focus();
    }

    private void SaveName()
    {
        //an empty box goes back to the previous name instead of saving "Someone"
        if (string.IsNullOrWhiteSpace(NameInput.Text))
        {
            NameInput.Text = AppServices.LoadSettings().DisplayName;
            return;
        }

        string name = TransferProtocol.CleanName(NameInput.Text);
        NameInput.Text = name;
        AppServices.UpdateSettings(s => s.DisplayName = name);
    }

    // Action du bouton "Receive World"
    private async void OnReceiveWorldClicked(object? sender, RoutedEventArgs e)
    {
        SaveName();

        var dialog = new ReceiveWorldDialog();
        await dialog.ShowDialog(this);

        //the received world goes where the host says (vanilla or tModLoader): show that list
        if (dialog.ReceivedWorld != null && dialog.ReceivedWorld.Edition != Edition)
        {
            Edition = dialog.ReceivedWorld.Edition;
            ShowEdition();
            AppServices.UpdateSettings(s => s.Edition = Edition);
        }

        //refreshes world list after possibly getting one
        NavigateToWorldList();
    }
}
