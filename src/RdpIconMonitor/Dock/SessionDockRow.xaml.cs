using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using RdpIconMonitor.Rendering;
using RdpIconMonitor.Windows;
using Windows.UI.ViewManagement;

namespace RdpIconMonitor.Dock;

public sealed partial class SessionDockRow : UserControl
{
    private readonly Action<string> report;
    private readonly UISettings settings = new();
    private readonly AccessibilitySettings accessibility = new();
    private SessionDockItemState? item;
    private DockIcon? icon;
    private long lastIconRead;
    private bool readingIcon;
    private bool highContrast;
    private double desiredWidth;

    internal SessionDockRow(int index, Action<WindowIdentity> activate, Action<WindowIdentity> minimize, Action<string> report)
    {
        this.report = report;
        InitializeComponent();
        AutomationProperties.SetAutomationId(ActivateButton, $"ActivateSession{index}");
        AutomationProperties.SetAutomationId(Label, $"SessionLabel{index}");
        AutomationProperties.SetAutomationId(MinimizeButton, $"MinimizeSession{index}");
        ActivateButton.Click += (_, _) => activate(item!.Identity);
        MinimizeButton.Click += (_, _) => minimize(item!.Identity);
        ActivateButton.RegisterPropertyChangedCallback(Button.IsPressedProperty, (_, _) => UpdateScale());
        ActualThemeChanged += (_, _) => UpdateLabelColor();
        Loaded += (_, _) =>
        {
            UpdateLabelColor();
            if (item?.Alerting == true && settings.AnimationsEnabled) AttentionPulse.Begin();
        };
    }

    internal double Update(SessionDockItemState next)
    {
        var previous = item;
        item = next;
        if (previous?.Identity != next.Identity)
        {
            icon = null;
            lastIconRead = 0;
            AppIcon.Source = null;
            FallbackIcon.Visibility = Visibility.Visible;
        }
        RefreshIcon(next.Identity);
        if (previous != next || highContrast != accessibility.HighContrast)
        {
            Label.Text = next.Label;
            UpdateLabelColor();
            AutomationProperties.SetName(ActivateButton, $"Activate {next.Label}");
            AutomationProperties.SetItemStatus(ActivateButton, next.Alerting ? "Needs attention" :
                next.Current ? "Active" : next.Minimized ? "Minimized" : "Inactive");
            AutomationProperties.SetName(MinimizeButton, $"Minimize {next.Label}");
            ToolTipService.SetToolTip(ActivateButton, next.Label);
            MinimizeButton.Visibility = next.Minimized ? Visibility.Collapsed : Visibility.Visible;
            UpdateIndicators(previous, next);
            // Reserve a stable dock width, not a blank column on the minimized row.
            ActivateButton.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            desiredWidth = ActivateButton.DesiredSize.Width + MinimizeButton.Width +
                MinimizeButton.Margin.Left + MinimizeButton.Margin.Right;
        }
        return desiredWidth;
    }

    private void UpdateIndicators(SessionDockItemState? previous, SessionDockItemState next)
    {
        bool animate = settings.AnimationsEnabled;
        bool sameWindow = previous?.Identity == next.Identity;
        if (!sameWindow || !next.Alerting || !animate) AttentionPulse.Stop();
        foreach (var layer in new UIElement[] { RunningBar, ActiveSurface, ActiveBar, AttentionSurface, AttentionBar })
            layer.OpacityTransition = animate && sameWindow ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(160) } : null;
        Indicator.ScaleTransition = animate && sameWindow ? new Vector3Transition { Duration = TimeSpan.FromMilliseconds(180) } : null;
        IconSlot.ScaleTransition = animate ? new Vector3Transition { Duration = TimeSpan.FromMilliseconds(110) } : null;
        RunningBar.Opacity = next.Current || next.Alerting ? 0 : 1;
        ActiveSurface.Opacity = ActiveBar.Opacity = next.Current ? 1 : 0;
        AttentionSurface.Opacity = AttentionBar.Opacity = next.Alerting ? 1 : 0;
        UpdateScale();
        if (IsLoaded && animate && next.Alerting && (!sameWindow || previous?.Alerting != true))
            AttentionPulse.Begin();
    }

    private void UpdateScale()
    {
        if (item is null) return;
        bool pressed = ActivateButton.IsPressed && settings.AnimationsEnabled;
        float length = item.Current || item.Alerting ? 1f : 0.35f;
        Indicator.Scale = new Vector3(1, pressed ? length * 0.7f : length, 1);
        IconSlot.Scale = pressed ? new Vector3(0.84f, 0.84f, 1) : Vector3.One;
    }

    private void UpdateLabelColor()
    {
        highContrast = accessibility.HighContrast;
        if (highContrast || item?.Hue is not double hue)
        {
            Label.ClearValue(TextBlock.ForegroundProperty);
            return;
        }
        var color = new OklchColor(ActualTheme == ElementTheme.Dark ? 0.87 : 0.38, 0.13, hue);
        int rgb = Convert.ToInt32(color.ToHex()[1..], 16);
        Label.Foreground = new SolidColorBrush(ColorHelper.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }

    private async void RefreshIcon(WindowIdentity identity)
    {
        if (readingIcon || lastIconRead != 0 && Stopwatch.GetElapsedTime(lastIconRead) < TimeSpan.FromSeconds(2)) return;
        readingIcon = true;
        lastIconRead = Stopwatch.GetTimestamp();
        try
        {
            var previous = icon;
            var result = await Task.Run(() => DockIcon.Read(identity, previous));
            if (item?.Identity != identity || result is null || ReferenceEquals(previous, result)) return;
            using var stream = new MemoryStream(result.Png).AsRandomAccessStream();
            var bitmap = new BitmapImage();
            bitmap.SetSource(stream);
            AppIcon.Source = bitmap;
            FallbackIcon.Visibility = Visibility.Collapsed;
            icon = result;
        }
        catch (Exception error) when (error is ExternalException or InvalidOperationException or ArgumentException
            or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            report($"Cannot load dock icon for 0x{identity.Handle:X}: {error.Message}");
        }
        finally
        {
            readingIcon = false;
        }
    }
}
