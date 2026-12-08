using System.Windows.Controls;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>The More tab. Empty for now.</summary>
    internal sealed partial class MoreView : UserControl, IAppView
    {
        public MoreView()
        {
            InitializeComponent();
        }

        public void Attach(AppViewContext context)
        {
        }

        public void Show(AppStatus status)
        {
        }
    }
}
