using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DFOverlay
{
    internal static class FormBrowser
    {
        static bool loaderReady;

        internal static Assembly ResolveSdkAssembly(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            if (name != "Microsoft.Web.WebView2.Core" && name != "Microsoft.Web.WebView2.Wpf") return null;
            return Assembly.Load(ResourceBytes(name + ".dll"));
        }

        static byte[] ResourceBytes(string name)
        {
            using (var stream = typeof(FormBrowser).Assembly.GetManifestResourceStream("DFOverlay." + name))
            using (var buffer = new MemoryStream())
            {
                stream.CopyTo(buffer);
                return buffer.ToArray();
            }
        }

        internal static WebView2 Create()
        {
            if (!loaderReady)
            {
                string architecture = !Environment.Is64BitProcess ? "x86" :
                    String.Equals(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"), "ARM64", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x64";
                byte[] loader = ResourceBytes("WebView2Loader." + architecture + ".dll");
                string folder = Path.Combine(Preferences.Folder, "WebView2Loader", typeof(CoreWebView2Environment).Assembly.GetName().Version.ToString(), architecture);
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "WebView2Loader.dll");
                if (!File.Exists(path))
                {
                    string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        File.WriteAllBytes(temp, loader);
                        try { File.Move(temp, path); }
                        catch (IOException) { if (!File.Exists(path)) throw; }
                    }
                    finally { File.Delete(temp); }
                }
                if (!File.ReadAllBytes(path).SequenceEqual(loader)) throw new InvalidDataException();
                CoreWebView2Environment.SetLoaderDllFolderPath(folder);
                loaderReady = true;
            }
            return new WebView2 { CreationProperties = new CoreWebView2CreationProperties {
                UserDataFolder = Path.Combine(Preferences.Folder, "FormBrowser") } };
        }
    }

    internal sealed partial class OverlayWindow
    {
        static FrameworkElement FormPanel(string title, string url)
        {
            var root = new DockPanel { Margin = new Thickness(14) };
            var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var external = PortalAction("В браузере ↗", () => OpenExternalForm(url));
            DockPanel.SetDock(external, Dock.Right);
            toolbar.Children.Add(external);
            var heading = Label(title, ink, 17, true);
            heading.VerticalAlignment = VerticalAlignment.Center;
            toolbar.Children.Add(heading);
            DockPanel.SetDock(toolbar, Dock.Top);
            root.Children.Add(toolbar);
            var page = new Grid();
            root.Children.Add(page);
            var status = Label("Загрузка Google Формы…", muted, 14);
            page.Children.Add(status);
            RoutedEventHandler onLoaded = null;
            onLoaded = delegate {
                root.Loaded -= onLoaded;
                try { AttachForm(page, status, url); }
                catch (Exception) { status.Text = "Не удалось запустить встроенный просмотр. Нажмите «В браузере ↗»."; }
            };
            root.Loaded += onLoaded;
            return root;
        }

        static void AttachForm(Grid page, TextBlock status, string url)
        {
            var browser = FormBrowser.Create();
            browser.CoreWebView2InitializationCompleted += delegate(object sender, CoreWebView2InitializationCompletedEventArgs e)
            {
                if (!e.IsSuccess)
                {
                    browser.Visibility = Visibility.Collapsed;
                    status.Text = "Для встроенного просмотра нужен Microsoft Edge WebView2. Форму можно открыть кнопкой «В браузере ↗».";
                }
            };
            browser.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e)
            {
                if (e.IsSuccess) status.Visibility = Visibility.Collapsed;
                else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                {
                    browser.Visibility = Visibility.Collapsed;
                    status.Visibility = Visibility.Visible;
                    status.Text = "Не удалось загрузить форму. Проверьте соединение или нажмите «В браузере ↗».";
                }
            };
            page.Children.Add(browser);
            page.Unloaded += delegate { browser.Dispose(); };
            browser.Source = new Uri(url);
        }
    }
}
