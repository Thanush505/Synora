using System.ComponentModel;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Synora.Logging;
using Synora.ViewModels;
using Windows.Storage.Streams;

namespace Synora.Views.Pages;

/// <summary>
/// Optional iPhone Companion &amp; Relay pairing route page.
/// </summary>
public sealed partial class RelayPage : Page
{
    private AppLogger? _logger;

    public MainViewModel ViewModel { get; private set; } = null!;

    public RelayPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext ctx)
        {
            ViewModel = ctx.ViewModel;
            _logger = ctx.Logger;
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            Bindings.Update();
            UpdateRelayVisuals();
            await UpdatePairingQrImageAsync(ViewModel.PairingQrPngBytes);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        base.OnNavigatedFrom(e);
    }

    private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.PairingQrPngBytes))
        {
            await UpdatePairingQrImageAsync(ViewModel.PairingQrPngBytes);
        }

        if (e.PropertyName is nameof(MainViewModel.IsRelayConnected)
            or nameof(MainViewModel.IsPairedToIos)
            or nameof(MainViewModel.RelayStatusBadgeText)
            or nameof(MainViewModel.HasRelayFeedback)
            or nameof(MainViewModel.IsRelayFeedbackError))
        {
            UpdateRelayVisuals();
        }
    }

    private void UpdateRelayVisuals()
    {
        if (ViewModel is null)
        {
            return;
        }

        RelayStatusPill.Text = ViewModel.RelayStatusBadgeText;
        RelayStatusPill.Tone = UiStateHelper.GetRelayTone(ViewModel.IsRelayConnected, ViewModel.IsPairedToIos);

        RelayFeedbackPill.Text = ViewModel.IsRelayFeedbackError ? "Notice" : "OK";
        RelayFeedbackPill.Tone = ViewModel.IsRelayFeedbackError ? StatusTone.Warning : StatusTone.Success;
    }

    private async Task UpdatePairingQrImageAsync(byte[]? pngBytes)
    {
        if (pngBytes is null || pngBytes.Length == 0)
        {
            PairingQrImage.Source = null;
            return;
        }

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(pngBytes.AsBuffer());
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            PairingQrImage.Source = bitmap;
        }
        catch (Exception ex)
        {
            _logger?.Warning("UI", $"Failed to render pairing QR image: {ex.Message}");
        }
    }

    private async void OnCheckRelayConnectionClick(object sender, RoutedEventArgs e) => await ViewModel.CheckRelayConnectionAsync();
    private async void OnStartPairingClick(object sender, RoutedEventArgs e) => await ViewModel.StartPairingAsync();
    private async void OnRefreshPairingStatusClick(object sender, RoutedEventArgs e) => await ViewModel.RefreshPairingStatusAsync();
    private async void OnCancelPairingClick(object sender, RoutedEventArgs e) => await ViewModel.CancelPairingAsync();
    private async void OnDisconnectPairedDeviceClick(object sender, RoutedEventArgs e) => await ViewModel.DisconnectPairedDeviceAsync();
    private async void OnResetRelayConfigClick(object sender, RoutedEventArgs e) => await ViewModel.ResetRelayConfigurationAsync();
}
