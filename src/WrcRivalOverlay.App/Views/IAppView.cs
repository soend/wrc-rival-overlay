using System;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>
    /// What a tab's view gets from the main window. The window calls <see cref="Attach"/> once, before it shows, and
    /// then <see cref="Show"/> with a fresh <see cref="AppStatus"/> each time the runner says something changed. Both
    /// run on the UI thread. A view calls the runner's actions from its own handlers, awaits the tasks they return and
    /// never blocks on them. When the app exits, the window calls <see cref="Close"/> once, and no <see cref="Show"/>
    /// follows.
    /// </summary>
    internal interface IAppView
    {
        void Attach(AppViewContext context);

        void Show(AppStatus status);

        /// <summary>Stops what the view runs on its own, such as a live picture's browser.</summary>
        void Close();
    }

    /// <summary>What the main window hands each view.</summary>
    internal sealed class AppViewContext
    {
        public AppViewContext(AppRunner runner, PreviewBrowser previewBrowser, Action<string> log)
        {
            Runner = runner;
            PreviewBrowser = previewBrowser;
            Log = log;
        }

        /// <summary>The app without its windows. Its actions are what the controls do.</summary>
        public AppRunner Runner { get; }

        /// <summary>The WebView2 environment every live picture of the tower uses.</summary>
        public PreviewBrowser PreviewBrowser { get; }

        /// <summary>One line for the app's log.</summary>
        public Action<string> Log { get; }
    }
}
