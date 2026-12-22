using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tandem.App.Services;
using Tandem.Core;
using Tandem.Core.Companion;
using Tandem.Core.Devices;
using Windows.Storage.Pickers;

namespace Tandem.App.Views;

public sealed partial class SettingsPage : Page
{
    private readonly bool _ready;

    public SettingsPage()
    {
        InitializeComponent();
        var s = Store.Current;
        Select(SizeBox, s.MirrorMaxSize);
        Select(BitRateBox, s.MirrorBitRateMbps);
        Select(FpsBox, s.MirrorMaxFps);
        OnTopToggle.IsOn = s.MirrorAlwaysOnTop;
        StartupToggle.IsOn = s.StartWithWindows;
        MessageTextToggle.IsOn = s.ShowMessageText;
        var notifications = AppServices.Current.Notifications;
        TestCallButton.IsEnabled = notifications.IsConnected;
        ReconnectText.Text = ReconnectDescription(notifications);
        DownloadFolderText.Text = s.DownloadFolder;
        var version = typeof(App).Assembly.GetName().Version;
        VersionText.Text = $"Tandem {version?.ToString(3)} · scrcpy {ToolPaths.ScrcpyVersion}";
        RenderPhones();
        AppServices.Current.Session.PhonesChanged += RenderPhones;
        Unloaded += (_, _) => AppServices.Current.Session.PhonesChanged -= RenderPhones;
        _ready = true;
    }

    private void RenderPhones()
    {
        var session = AppServices.Current.Session;
        PhonesList.Children.Clear();
        foreach (var phone in session.Known.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var online = session.IsOnline(phone.Serial);
            var row = new Grid { ColumnSpacing = 16, MinHeight = 44 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = phone.Name });
            text.Children.Add(new TextBlock
            {
                Text = online ? "Connected" : "Not connected",
                FontSize = 12,
                Style = (Style)Application.Current.Resources["SecondaryText"],
            });
            row.Children.Add(text);
            // A connected phone would be back on the list a second later.
            if (!online)
            {
                var remove = new Button { Content = "Remove", VerticalAlignment = VerticalAlignment.Center };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, $"Remove {phone.Name}");
                remove.Click += (_, _) => session.Forget(phone.Serial);
                Grid.SetColumn(remove, 1);
                row.Children.Add(remove);
            }
            PhonesList.Children.Add(row);
        }
    }

    private void AddPhone_Click(object sender, RoutedEventArgs e) =>
        (((App)Application.Current).Window as MainWindow)?.NavigateTo("add");

    private static SettingsStore Store => AppServices.Current.Settings;

    public UpdateService Updates => AppServices.Current.Updates;

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await Updates.CheckNowAsync();

    private async void RestartToUpdate_Click(object sender, RoutedEventArgs e) =>
        await ((App)Application.Current).RestartToUpdateAsync();

    private static string ReconnectDescription(NotificationService notifications)
    {
        if (!notifications.IsConnected) return "Needs the Tandem phone app (set it up on the Phone page).";
        return notifications.Reconnect switch
        {
            ReconnectState.On =>
                "On. After a restart, or when Wi-Fi drops, your phone turns Wireless debugging back on by itself, on Wi-Fi where you've used Tandem. If you switch it off on the phone, it stays off until you switch it on again.",
            ReconnectState.SwitchedOff => "Off. It's turned off in the Tandem app on your phone.",
            ReconnectState.NoPermission when AppServices.Current.Session.Phone is { } phone && PhoneChecks.IsXiaomi(phone.Info) =>
                "Off. Your phone didn't allow it. Turn on \"USB debugging (Security settings)\" in Developer options, then restart Tandem.",
            ReconnectState.NoPermission => "Off. Your phone didn't allow it.",
            _ => "Off. Update the phone app on the Phone page to turn this on.",
        };
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var s = Store.Current;
        s.MirrorMaxSize = SelectedValue(SizeBox, s.MirrorMaxSize);
        s.MirrorBitRateMbps = SelectedValue(BitRateBox, s.MirrorBitRateMbps);
        s.MirrorMaxFps = SelectedValue(FpsBox, s.MirrorMaxFps);
        s.MirrorAlwaysOnTop = OnTopToggle.IsOn;
        Store.Save();
    }

    private void MessageText_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Store.Current.ShowMessageText = MessageTextToggle.IsOn;
        Store.Save();
    }

    private async void TestCall_Click(object sender, RoutedEventArgs e) =>
        await AppServices.Current.Notifications.SendTestCallAsync();

    private void Startup_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Store.Current.StartWithWindows = StartupToggle.IsOn;
        Store.Save();
        StartupRegistration.Apply(StartupToggle.IsOn);
    }

    private async void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        var window = ((App)Application.Current).Window!;
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        if (await picker.PickSingleFolderAsync() is not { } folder) return;
        Store.Current.DownloadFolder = folder.Path;
        Store.Save();
        DownloadFolderText.Text = folder.Path;
    }

    private static void Select(ComboBox box, int value)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == value.ToString(CultureInfo.InvariantCulture))
                           ?? box.Items[0];
    }

    private static int SelectedValue(ComboBox box, int fallback) =>
        box.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, CultureInfo.InvariantCulture, out var v) ? v : fallback;
}
