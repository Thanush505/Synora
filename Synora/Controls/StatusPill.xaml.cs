using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Synora.Views;

namespace Synora.Controls;

/// <summary>
/// Reusable semantic status badge displaying an indicator dot and concise label.
/// </summary>
public sealed partial class StatusPill : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(StatusPill),
        new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone),
        typeof(StatusTone),
        typeof(StatusPill),
        new PropertyMetadata(StatusTone.Neutral, OnVisualPropertyChanged));

    public StatusPill()
    {
        InitializeComponent();
        ApplyVisualState();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public StatusTone Tone
    {
        get => (StatusTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatusPill pill)
        {
            pill.ApplyVisualState();
        }
    }

    private void ApplyVisualState()
    {
        PillLabel.Text = Text ?? string.Empty;
        (SolidColorBrush fg, SolidColorBrush bg, SolidColorBrush border) = UiStateHelper.GetToneBrushes(Tone);
        IndicatorDot.Fill = fg;
        PillLabel.Foreground = fg;
        PillBorder.Background = bg;
        PillBorder.BorderBrush = border;
    }
}
