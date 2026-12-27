using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace OneApp;

// WPF gives a plain Border, UniformGrid or Canvas no automation peer, so a screen reader never
// gets the name that the window sets on it. These add only the peer.

public sealed class NamedBorder : Border
{
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}

public sealed class NamedUniformGrid : UniformGrid
{
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}

public sealed class NamedCanvas : Canvas
{
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
