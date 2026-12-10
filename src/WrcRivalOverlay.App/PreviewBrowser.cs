using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// The one WebView2 environment behind the app's live pictures of the tower, with its profile in
    /// <c>%LOCALAPPDATA%\WrcRivalOverlay\app-preview</c>. The plugin's preview uses <c>preview</c>, so the two never share
    /// a profile. Every picture asks this for the environment, since two environments on one profile must match.
    /// Used on the UI thread only.
    /// </summary>
    internal sealed class PreviewBrowser
    {
        private readonly string _profileFolder;
        private readonly Action<string> _log;
        private Task<CoreWebView2Environment>? _environment;

        public PreviewBrowser(string profileFolder, Action<string> log)
        {
            _profileFolder = profileFolder;
            _log = log;
        }

        /// <summary>The environment, made on the first call. A failed try is tried again on the next call.</summary>
        public Task<CoreWebView2Environment> EnvironmentAsync()
        {
            var environment = _environment;
            if (environment == null || environment.IsFaulted || environment.IsCanceled)
                environment = _environment = CreateAsync();
            return environment;
        }

        /// <summary>What the picture says in its place when WebView2 does not start.</summary>
        public static string Reason(Exception e)
        {
            if (e is WebView2RuntimeNotFoundException)
                return "The live picture needs Microsoft's WebView2 runtime, which is not installed on this PC.";
            return "The live picture could not start: " + e.Message;
        }

        private async Task<CoreWebView2Environment> CreateAsync()
        {
            Directory.CreateDirectory(_profileFolder);
            var environment = await CoreWebView2Environment.CreateAsync(null, _profileFolder);
            _log("Picture: browser " + environment.BrowserVersionString + " started with the profile in " + _profileFolder + ".");
            return environment;
        }
    }
}
