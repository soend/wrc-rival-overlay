using System.Windows.Controls;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>The Tower tab. Empty for now.</summary>
    internal sealed partial class TowerView : UserControl, IAppView
    {
        public TowerView()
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
