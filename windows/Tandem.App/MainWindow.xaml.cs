using System.ComponentModel;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tandem.App.Services;
using Tandem.App.Views;

namespace Tandem.App;

public sealed partial class MainWindow : Window
{
    public MainWindow(string? startupError)
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "tandem.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(Scale(1120), Scale(760)));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Scale(820);
            presenter.PreferredMinimumHeight = Scale(560);
        }

        if (startupError is not null)
        {
            ShowFatalError(startupError);
            Nav.IsEnabled = false;
            return;
        }

        var session = AppServices.Current.Session;
        session.PropertyChanged += OnSessionChanged;
        FilesItem.IsEnabled = session.IsConnected;
        session.PhonesChanged += RenderPhones;
        RenderPhones();
        // Otherwise the first thing in the window, the phone button, starts with a focus outline.
        Nav.Loaded += (_, _) => PhoneItem.Focus(FocusState.Programmatic);
        AppServices.Current.Notifications.Items.CollectionChanged += (_, _) => UpdateBadge();
        var updates = AppServices.Current.Updates;
        updates.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UpdateService.State)) ShowUpdateBar();
        };
        ShowUpdateBar();
        Nav.SelectedItem = PhoneItem;
    }

    /// <summary>The phone button above the pages, and its menu.</summary>
    private void RenderPhones()
    {
        var session = AppServices.Current.Session;
        var current = session.Current;
        PhoneSwitcher.Visibility = session.Known.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PhoneSwitcherText.Text = current?.Name ?? "Choose a phone";
        var online = current is not null && session.IsOnline(current.Serial);
        PhoneDot.Fill = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[
            online ? "SystemFillColorSuccessBrush" : "TextFillColorTertiaryBrush"];
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PhoneSwitcher,
            current is null ? "Choose a phone" : $"Phone: {current.Name}, {(online ? "connected" : "not connected")}");

        PhoneMenu.Items.Clear();
        foreach (var phone in session.Known.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = phone.Name,
                IsChecked = phone.Serial == current?.Serial,
                KeyboardAcceleratorTextOverride = session.IsOnline(phone.Serial) ? "Connected" : "Not connected",
            };
            item.Click += async (_, _) => await SwitchPhoneAsync(phone.Serial);
            PhoneMenu.Items.Add(item);
        }
        PhoneMenu.Items.Add(new MenuFlyoutSeparator());
        var add = new MenuFlyoutItem { Text = "Add a phone", Icon = new FontIcon { Glyph = "\uE710" } };
        add.Click += (_, _) => NavigateTo("add");
        PhoneMenu.Items.Add(add);
    }

    public async Task SwitchPhoneAsync(string serial)
    {
        var services = AppServices.Current;
        // The mirror window belongs to the phone being left.
        if (services.Session.Current?.Serial != serial) await services.Mirror.StopAsync();
        services.Session.Choose(serial);
        if (ContentFrame.CurrentSourcePageType == typeof(AddPhonePage)) NavigateTo("home");
    }

    private void ShowUpdateBar()
    {
        var updates = AppServices.Current.Updates;
        UpdateBar.Message = updates.StatusText;
        UpdateBar.IsOpen = updates.IsReady;
    }

    private async void RestartToUpdate_Click(object sender, RoutedEventArgs e) =>
        await ((App)Application.Current).RestartToUpdateAsync();

    /// <summary>How many notifications are waiting on the phone, on the nav item.</summary>
    private void UpdateBadge()
    {
        var count = AppServices.Current.Notifications.Items.Count;
        NotificationsBadge.Value = count;
        NotificationsBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowFatalError(string message)
    {
        FatalBar.Message = message;
        FatalBar.IsClosable = false;
        FatalBar.IsOpen = true;
    }

    /// <summary>A dismissible error banner for non-fatal problems.</summary>
    public void ShowError(string message)
    {
        FatalBar.Message = message;
        FatalBar.IsClosable = true;
        FatalBar.IsOpen = true;
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PhoneSession.IsConnected)) return;
        var connected = AppServices.Current.Session.IsConnected;
        FilesItem.IsEnabled = connected;
        if (!connected && ReferenceEquals(Nav.SelectedItem, FilesItem)) Nav.SelectedItem = PhoneItem;
    }

    public void NavigateTo(string tag)
    {
        Nav.SelectedItem = tag switch
        {
            "files" => FilesItem,
            "notifications" => NotificationsItem,
            "settings" => Nav.SettingsItem,
            _ => PhoneItem,
        };
        if (tag == "add") Show(typeof(AddPhonePage)); // part of Phone, not a page in the list
        else if (tag == "home") Show(typeof(HomePage)); // from "add", where Phone is selected already
    }

    /// <summary>Clicking Phone while adding a phone leaves the guide (the selection doesn't change).</summary>
    private void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (ReferenceEquals(args.InvokedItemContainer, PhoneItem)) Show(typeof(HomePage));
    }

    private void Show(Type page)
    {
        if (ContentFrame.CurrentSourcePageType != page)
            ContentFrame.Navigate(page, null, new Microsoft.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo());
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = args.IsSettingsSelected
            ? typeof(SettingsPage)
            : (args.SelectedItem as NavigationViewItem)?.Tag switch
            {
                "files" => typeof(FilesPage),
                "notifications" => typeof(NotificationsPage),
                _ => typeof(HomePage),
            };
        Show(page);
    }

    private int Scale(int dip) => (int)Math.Round(dip * (Content?.XamlRoot?.RasterizationScale ?? GetDpiScale()));

    private double GetDpiScale()
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        return GetDpiForWindow(hwnd) / 96.0;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
