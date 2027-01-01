using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System.ComponentModel;
using System.Globalization;
using System.Net.Sockets;

namespace MidiRandomizer;

public partial class ShowXpressConnectionWindow : Window
{
    private readonly ShowXpressApiService _service;
    private readonly AppSettings _settings;
    private readonly ShowXpressCredentialStore _credentialStore = new();
    private bool _connecting;

    public ShowXpressConnectionWindow()
        : this(new ShowXpressApiService(), new AppSettings(), loadSavedPassword: false)
    {
    }

    public ShowXpressConnectionWindow(ShowXpressApiService service, AppSettings settings)
        : this(service, settings, loadSavedPassword: true)
    {
    }

    private ShowXpressConnectionWindow(
        ShowXpressApiService service,
        AppSettings settings,
        bool loadSavedPassword)
    {
        InitializeComponent();
        _service = service;
        _settings = settings;
        HostInput.Text = string.IsNullOrWhiteSpace(settings.ShowXpressHost)
            ? "127.0.0.1"
            : settings.ShowXpressHost;
        PortInput.Text = settings.ShowXpressPort.ToString(CultureInfo.InvariantCulture);
        ApplicationNameInput.Text = string.IsNullOrWhiteSpace(settings.ShowXpressApplicationName)
            ? "SX Randomizer"
            : settings.ShowXpressApplicationName;
        ConnectionStatusText.Text = service.Status;
        ButtonListStatusText.Text = service.AvailableButtons.Count == 0
            ? "Button list not refreshed"
            : $"{service.AvailableButtons.Count} button(s) available.";
        if (loadSavedPassword)
            LoadSavedPassword();
        UpdateConnectionControls();

        ConnectButton.Click += Connect_Click;
        DisconnectButton.Click += Disconnect_Click;
        ForgetPasswordButton.Click += ForgetPassword_Click;
        _service.StatusChanged += Service_StatusChanged;
        Opened += async (_, _) =>
        {
            if (_service.IsConnected)
            {
                if (_service.AvailableButtons.Count == 0)
                    await RefreshButtonListAsync();
                else
                    ButtonListStatusText.Text = $"{_service.AvailableButtons.Count} button(s) available.";
            }
            else
                await ConnectToShowXpressAsync();
        };
        Closed += (_, _) =>
        {
            _service.StatusChanged -= Service_StatusChanged;
        };
    }

    private async void Connect_Click(object? sender, RoutedEventArgs e) =>
        await ConnectToShowXpressAsync();

    private async Task ConnectToShowXpressAsync()
    {
        if (!int.TryParse(PortInput.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535)
        {
            ConnectionStatusText.Text = "Enter a TCP port between 1 and 65535.";
            return;
        }

        var host = HostInput.Text?.Trim() ?? string.Empty;
        var applicationName = ApplicationNameInput.Text?.Trim() ?? string.Empty;
        var password = PasswordInput.Text ?? string.Empty;
        _connecting = true;
        UpdateConnectionControls();
        try
        {
            await _service.ConnectAsync(host, port, applicationName, password);
            _settings.ShowXpressHost = host;
            _settings.ShowXpressPort = port;
            _settings.ShowXpressApplicationName = applicationName;
            ConnectionStatusText.Text = _service.Status;
            SavePassword(password);
            UpdateConnectionControls();
            await RefreshButtonListAsync();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or SocketException or OperationCanceledException or TimeoutException)
        {
            ConnectionStatusText.Text = $"Connection failed: {ex.Message}";
        }
        finally
        {
            _connecting = false;
            UpdateConnectionControls();
        }
    }

    private async void Disconnect_Click(object? sender, RoutedEventArgs e)
    {
        await _service.DisconnectAsync();
        UpdateConnectionControls();
    }

    private async Task RefreshButtonListAsync()
    {
        try
        {
            var buttons = await _service.RequestButtonListAsync();
            ButtonListStatusText.Text = $"{buttons.Count} button(s) refreshed.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException or OperationCanceledException or TimeoutException)
        {
            ButtonListStatusText.Text = $"Could not refresh buttons: {ex.Message}";
        }
    }

    private void LoadSavedPassword()
    {
        try
        {
            var password = _credentialStore.ReadPassword();
            PasswordInput.Text = password ?? string.Empty;
            CredentialStatusText.Text = password is null
                ? "No saved password."
                : "Saved password loaded from OS credential storage.";
        }
        catch (Exception ex) when (IsCredentialStoreException(ex))
        {
            CredentialStatusText.Text = $"Could not load the saved password: {ex.Message}";
        }
    }

    private void ForgetPassword_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _credentialStore.DeletePassword();
            PasswordInput.Text = string.Empty;
            CredentialStatusText.Text = "Saved password cleared.";
        }
        catch (Exception ex) when (IsCredentialStoreException(ex))
        {
            CredentialStatusText.Text = $"Could not clear the saved password: {ex.Message}";
        }
    }

    private static bool IsCredentialStoreException(Exception exception) =>
        exception is Win32Exception or InvalidOperationException or PlatformNotSupportedException or
            DllNotFoundException or EntryPointNotFoundException;

    private void Service_StatusChanged(string status)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_connecting)
                ConnectionStatusText.Text = status;
            UpdateConnectionControls();
        });
    }

    private void SavePassword(string password)
    {
        try
        {
            _credentialStore.SavePassword(password);
            CredentialStatusText.Text = password.Length == 0
                ? "Saved password cleared."
                : "Password saved in OS credential storage.";
            PasswordInput.Text = string.Empty;
        }
        catch (Exception ex) when (IsCredentialStoreException(ex))
        {
            CredentialStatusText.Text = $"Connected, but could not save the password: {ex.Message}";
        }
    }

    private void UpdateConnectionControls()
    {
        ConnectButton.IsEnabled = !_service.IsConnected && !_connecting;
        DisconnectButton.IsEnabled = _service.IsConnected;
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
