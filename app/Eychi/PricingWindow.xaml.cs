using System.Windows;

namespace Eychi;

public partial class PricingWindow : ShellWindow
{
    public PricingWindow() => InitializeComponent();

    public void SetHosted(bool hosted) =>
        BrandHeader.Visibility = hosted ? Visibility.Collapsed : Visibility.Visible;
}
