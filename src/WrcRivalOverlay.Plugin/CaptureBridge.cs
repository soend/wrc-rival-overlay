#pragma warning disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Plugin
{
    /// <summary>
    /// Capture-branch-only in-process WPF visual tree inspector and scroll/control bridge for SimHub,
    /// which disables external Windows UI Automation on its main window. Active only when
    /// %LOCALAPPDATA%\WrcRivalOverlay\capture-bridge.txt exists.
    /// </summary>
    internal static class CaptureBridge
    {
        private static int _started;
        private static HttpListener? _listener;

        public static void EnsureStarted(string dataFolder, Action<string> log)
        {
            var marker = Path.Combine(dataFolder, "capture-bridge.txt");
            if (!File.Exists(marker))
                return;
            if (Interlocked.Exchange(ref _started, 1) == 1)
                return;

            try
            {
                var url = File.ReadAllText(marker).Trim();
                if (string.IsNullOrEmpty(url))
                    url = "http://127.0.0.1:18889/";
                if (!url.EndsWith("/", StringComparison.Ordinal))
                    url += "/";

                var listener = new HttpListener();
                listener.Prefixes.Add(url);
                listener.Start();
                _listener = listener;

                var thread = new Thread(() => ServeLoop(listener, log))
                {
                    IsBackground = true,
                    Name = "CaptureBridge",
                };
                thread.Start();
                log("CaptureBridge listening on " + url);
            }
            catch (Exception e)
            {
                log("CaptureBridge failed to start: " + e);
            }
        }

        private static void ServeLoop(HttpListener listener, Action<string> log)
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = listener.GetContext();
                }
                catch
                {
                    break;
                }

                try
                {
                    Handle(ctx);
                }
                catch (Exception e)
                {
                    log("CaptureBridge request error: " + e.Message);
                    WriteJson(ctx.Response, 500, new JObject { ["error"] = e.ToString() });
                }
            }
        }

        private static void Handle(HttpListenerContext ctx)
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            var query = ParseQuery(ctx.Request.Url?.Query ?? "");

            if (path == "/ping")
            {
                WriteJson(ctx.Response, 200, new JObject { ["ok"] = true });
                return;
            }

            var app = Application.Current;
            if (app == null)
            {
                WriteJson(ctx.Response, 503, new JObject { ["error"] = "Application.Current is null" });
                return;
            }

            JObject result = app.Dispatcher.Invoke(() =>
            {
                if (path == "/tree")
                    return DumpTree(query);
                if (path == "/scroll")
                    return ScrollSettings(query);
                if (path == "/expand")
                    return ExpandSection(query);
                if (path == "/select-club")
                    return SelectClub(query);
                return new JObject { ["error"] = "Unknown path: " + path };
            });

            WriteJson(ctx.Response, 200, result);
        }

        private static JObject DumpTree(Dictionary<string, string> query)
        {
            query.TryGetValue("titleContains", out var titleFilter);
            var windowsArr = new JArray();
            var elementsArr = new JArray();
            var toWalk = new List<Window>();

            foreach (Window w in Application.Current.Windows)
            {
                var info = new JObject
                {
                    ["title"] = w.Title ?? "",
                    ["type"] = w.GetType().Name,
                    ["isVisible"] = w.IsVisible,
                    ["isActive"] = w.IsActive,
                };
                var r = TryScreenRect(w);
                if (r != null)
                    info["rect"] = r;
                windowsArr.Add(info);

                if (w.IsVisible)
                {
                    if (!string.IsNullOrEmpty(titleFilter))
                    {
                        if ((w.Title ?? "").IndexOf(titleFilter, StringComparison.OrdinalIgnoreCase) >= 0)
                            toWalk.Add(w);
                    }
                    else
                    {
                        toWalk.Add(w);
                    }
                }
            }

            foreach (var win in toWalk)
            {
                WalkVisual(win, 0, elementsArr);
            }

            return new JObject
            {
                ["windows"] = windowsArr,
                ["elements"] = elementsArr,
            };
        }

        private static void WalkVisual(DependencyObject node, int depth, JArray output)
        {
            if (depth > 120 || output.Count >= 12000)
                return;

            if (node is FrameworkElement fe)
            {
                if (!fe.IsVisible)
                    return;

                var rect = TryScreenRect(fe);
                var text = ExtractText(fe);
                var name = fe.Name ?? "";
                var autoId = AutomationProperties.GetAutomationId(fe) ?? "";
                var typeName = fe.GetType().Name;

                bool isControl = fe is Button
                    || fe is ToggleButton
                    || fe is ComboBox
                    || fe is TextBox
                    || fe is Slider
                    || fe is TabItem
                    || fe is Expander
                    || fe is ScrollViewer
                    || fe is ListBoxItem
                    || fe is MenuItem
                    || fe is Window
                    || typeName.StartsWith("SH", StringComparison.Ordinal);

                bool interesting = !string.IsNullOrEmpty(text)
                    || isControl
                    || (!string.IsNullOrEmpty(name) && !name.StartsWith("PART_", StringComparison.Ordinal)
                        && typeName != "Grid" && typeName != "Rectangle" && typeName != "Path" && typeName != "ContentPresenter");

                if (interesting && rect != null)
                {
                    output.Add(new JObject
                    {
                        ["depth"] = depth,
                        ["controlType"] = "WPF." + typeName,
                        ["name"] = text ?? "",
                        ["elementName"] = name,
                        ["automationId"] = !string.IsNullOrEmpty(autoId) ? autoId : name,
                        ["className"] = typeName,
                        ["isEnabled"] = fe.IsEnabled,
                        ["isOffscreen"] = false,
                        ["rect"] = rect,
                    });
                }
            }

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                WalkVisual(VisualTreeHelper.GetChild(node, i), depth + 1, output);
            }
        }

        private static string? ExtractText(FrameworkElement fe)
        {
            if (fe is Window w && !string.IsNullOrEmpty(w.Title))
                return w.Title;
            if (fe is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text))
                return tb.Text.Trim();
            if (fe is TextBox box && !string.IsNullOrWhiteSpace(box.Text))
                return box.Text.Trim();
            if (fe is HeaderedContentControl hcc && hcc.Header is string hs && !string.IsNullOrWhiteSpace(hs))
                return hs.Trim();
            if (fe is ContentControl cc && cc.Content is string cs && !string.IsNullOrWhiteSpace(cs))
                return cs.Trim();
            if (fe is ComboBox cb && cb.SelectedItem != null)
                return cb.SelectedItem.ToString();

            // SimHub SHSection and similar controls expose a Title property.
            var titleProp = fe.GetType().GetProperty("Title");
            if (titleProp != null && titleProp.PropertyType == typeof(string))
            {
                var val = titleProp.GetValue(fe) as string;
                if (!string.IsNullOrWhiteSpace(val))
                    return val.Trim();
            }

            return null;
        }

        private static JObject? TryScreenRect(FrameworkElement fe)
        {
            try
            {
                if (fe.ActualWidth <= 0 || fe.ActualHeight <= 0)
                    return null;
                if (PresentationSource.FromVisual(fe) == null)
                    return null;
                var tl = fe.PointToScreen(new Point(0, 0));
                var br = fe.PointToScreen(new Point(fe.ActualWidth, fe.ActualHeight));
                int x = (int)Math.Round(tl.X);
                int y = (int)Math.Round(tl.Y);
                int w = (int)Math.Round(br.X - tl.X);
                int h = (int)Math.Round(br.Y - tl.Y);
                if (w <= 0 || h <= 0)
                    return null;
                return new JObject { ["x"] = x, ["y"] = y, ["w"] = w, ["h"] = h };
            }
            catch
            {
                return null;
            }
        }

        private static SettingsControl? FindSettingsControl()
        {
            foreach (Window w in Application.Current.Windows)
            {
                if (!w.IsVisible) continue;
                var found = FindDescendant<SettingsControl>(w);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static JObject ScrollSettings(Dictionary<string, string> query)
        {
            var ctrl = FindSettingsControl();
            if (ctrl == null)
                return new JObject { ["error"] = "SettingsControl not visible" };
            var sv = FindDescendant<ScrollViewer>(ctrl);
            if (sv == null)
                return new JObject { ["error"] = "ScrollViewer not found in SettingsControl" };

            if (query.TryGetValue("text", out var targetText) && !string.IsNullOrEmpty(targetText))
            {
                var target = FindElementByText(ctrl, targetText);
                if (target == null)
                    return new JObject { ["error"] = "Section text not found: " + targetText };
                if (sv.Content is Visual contentVisual)
                {
                    var pt = target.TransformToAncestor(contentVisual).Transform(new Point(0, 0));
                    double pad = 12;
                    if (query.TryGetValue("pad", out var padStr) && double.TryParse(padStr, out var p))
                        pad = p;
                    sv.ScrollToVerticalOffset(Math.Max(0, pt.Y - pad));
                    sv.UpdateLayout();
                }
            }
            else if (query.TryGetValue("offset", out var offStr) && double.TryParse(offStr, out var off))
            {
                sv.ScrollToVerticalOffset(off);
                sv.UpdateLayout();
            }
            else if (query.TryGetValue("bottom", out _))
            {
                sv.ScrollToEnd();
                sv.UpdateLayout();
            }

            return new JObject
            {
                ["ok"] = true,
                ["offset"] = sv.VerticalOffset,
                ["scrollableHeight"] = sv.ScrollableHeight,
                ["viewportHeight"] = sv.ViewportHeight,
            };
        }

        private static JObject ExpandSection(Dictionary<string, string> query)
        {
            var ctrl = FindSettingsControl();
            if (ctrl == null)
                return new JObject { ["error"] = "SettingsControl not visible" };
            query.TryGetValue("header", out var header);
            int expanded = 0;
            foreach (var exp in FindAllDescendants<Expander>(ctrl))
            {
                var h = exp.Header?.ToString() ?? "";
                if (string.IsNullOrEmpty(header) || string.Equals(h, header, StringComparison.OrdinalIgnoreCase))
                {
                    exp.IsExpanded = true;
                    expanded++;
                }
            }
            ctrl.UpdateLayout();
            return new JObject { ["ok"] = true, ["expanded"] = expanded };
        }

        private static JObject SelectClub(Dictionary<string, string> query)
        {
            var ctrl = FindSettingsControl();
            if (ctrl == null)
                return new JObject { ["error"] = "SettingsControl not visible" };
            query.TryGetValue("name", out var clubName);
            foreach (var cb in FindAllDescendants<ComboBox>(ctrl))
            {
                if (cb.Name == "PinnedClub")
                {
                    foreach (var item in cb.Items)
                    {
                        if (string.Equals(item?.ToString(), clubName, StringComparison.OrdinalIgnoreCase))
                        {
                            cb.SelectedItem = item;
                            ctrl.UpdateLayout();
                            return new JObject { ["ok"] = true, ["selected"] = item?.ToString() };
                        }
                    }
                    var items = new JArray();
                    foreach (var item in cb.Items) items.Add(item?.ToString());
                    return new JObject { ["error"] = "Club not found", ["items"] = items };
                }
            }
            return new JObject { ["error"] = "PinnedClub ComboBox not found" };
        }

        private static FrameworkElement? FindElementByText(DependencyObject root, string targetText)
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is FrameworkElement fe)
                {
                    var text = ExtractText(fe);
                    if (string.Equals(text, targetText, StringComparison.OrdinalIgnoreCase))
                        return fe;
                }
                var deeper = FindElementByText(child, targetText);
                if (deeper != null)
                    return deeper;
            }
            return null;
        }

        private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match)
                    return match;
                var deeper = FindDescendant<T>(child);
                if (deeper != null)
                    return deeper;
            }
            return null;
        }

        private static List<T> FindAllDescendants<T>(DependencyObject root) where T : DependencyObject
        {
            var list = new List<T>();
            CollectDescendants(root, list);
            return list;
        }

        private static void CollectDescendants<T>(DependencyObject root, List<T> list) where T : DependencyObject
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match)
                    list.Add(match);
                CollectDescendants(child, list);
            }
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query))
                return dict;
            var trimmed = query.StartsWith("?", StringComparison.Ordinal) ? query.Substring(1) : query;
            foreach (var part in trimmed.Split('&'))
            {
                if (string.IsNullOrEmpty(part)) continue;
                var idx = part.IndexOf('=');
                if (idx < 0)
                    dict[Uri.UnescapeDataString(part.Replace('+', ' '))] = "";
                else
                    dict[Uri.UnescapeDataString(part.Substring(0, idx).Replace('+', ' '))] =
                        Uri.UnescapeDataString(part.Substring(idx + 1).Replace('+', ' '));
            }
            return dict;
        }

        private static void WriteJson(HttpListenerResponse response, int status, JObject obj)
        {
            response.StatusCode = status;
            response.ContentType = "application/json; charset=utf-8";
            var bytes = Encoding.UTF8.GetBytes(obj.ToString(Formatting.None));
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
            response.OutputStream.Close();
        }
    }
}
