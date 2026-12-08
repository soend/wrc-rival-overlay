using System.Windows.Controls;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>The Appearance tab. Empty for now.</summary>
    internal sealed partial class AppearanceView : UserControl, IAppView
    {
        public AppearanceView()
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
