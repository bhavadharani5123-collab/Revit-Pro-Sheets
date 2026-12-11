using System;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using Pro_Sheets.Commands;

namespace Pro_Sheets
{
    /// <summary>
    ///     Application entry point — creates the Sheet Flow ribbon panel and button.
    ///     Uses native Autodesk Revit API to prevent third-party DLL version collisions.
    /// </summary>
    [UsedImplicitly]
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Application : IExternalApplication
    {
        private static bool _resolverRegistered;

        public static void EnsureAssemblyResolver()
        {
            if (_resolverRegistered) return;
            _resolverRegistered = true;
            try
            {
                AppDomain.CurrentDomain.AssemblyResolve += CurrentDomain_AssemblyResolve;
                RegisterGlobalExceptionHandling();
            }
            catch { }
        }

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                EnsureAssemblyResolver();
                CreateRibbon(application);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                LogFatalCrash("OnStartup", ex);
                Autodesk.Revit.UI.TaskDialog.Show("Sheet Flow Startup Error", "Failed to initialize Sheet Flow ribbon: " + ex.Message);
                return Result.Failed;
            }
        }

        private static Assembly? CurrentDomain_AssemblyResolve(object? sender, ResolveEventArgs args)
        {
            try
            {
                var requestedName = new AssemblyName(args.Name);
                string shortName = requestedName.Name ?? string.Empty;
                if (string.IsNullOrEmpty(shortName)) return null;

                // 1. Resolve RevitAPI and RevitAPIUI to whatever version the host Revit has already loaded
                if (string.Equals(shortName, "RevitAPI", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(shortName, "RevitAPIUI", StringComparison.OrdinalIgnoreCase))
                {
                    var loaded = AppDomain.CurrentDomain.GetAssemblies()
                        .FirstOrDefault(a => string.Equals(a.GetName().Name, shortName, StringComparison.OrdinalIgnoreCase));
                    if (loaded != null) return loaded;
                }

                // 2. Resolve any dependencies located in the add-in's own directory
                string pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;
                if (!string.IsNullOrEmpty(pluginDir))
                {
                    string candidatePath = Path.Combine(pluginDir, shortName + ".dll");
                    if (File.Exists(candidatePath))
                    {
                        return Assembly.LoadFrom(candidatePath);
                    }
                }
            }
            catch { }

            return null;
        }

        private static void RegisterGlobalExceptionHandling()
        {
            try
            {
                AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                {
                    if (e.ExceptionObject is Exception ex)
                    {
                        LogFatalCrash("AppDomain.UnhandledException", ex);
                    }
                };
            }
            catch { }
        }

        public static void LogFatalCrash(string source, Exception ex)
        {
            try
            {
                string tempDir = Path.GetTempPath();
                string logPath = Path.Combine(tempDir, "SheetFlow_Crash.log");
                string content = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex.GetType().FullName}: {ex.Message}\nStack Trace:\n{ex.StackTrace}\n\n";
                File.AppendAllText(logPath, content);
            }
            catch { }
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }

        private void CreateRibbon(UIControlledApplication application)
        {
            const string tabName = "Sheet Flow";
            const string panelName = "Export";

            // 1. Create or get Ribbon Tab
            try
            {
                application.CreateRibbonTab(tabName);
            }
            catch
            {
                // Tab may already exist if created previously
            }

            // 2. Create or get Ribbon Panel
            RibbonPanel? panel = null;
            try
            {
                var panels = application.GetRibbonPanels(tabName);
                if (panels != null)
                {
                    foreach (var p in panels)
                    {
                        if (string.Equals(p.Name, panelName, StringComparison.OrdinalIgnoreCase))
                        {
                            panel = p;
                            break;
                        }
                    }
                }
            }
            catch { }

            if (panel == null)
            {
                try
                {
                    panel = application.CreateRibbonPanel(tabName, panelName);
                }
                catch
                {
                    panel = application.CreateRibbonPanel(panelName);
                }
            }

            // 3. Add PushButton
            string thisAssemblyPath = Assembly.GetExecutingAssembly().Location;

            var buttonData = new PushButtonData(
                "SheetFlow_Export_Button",
                "Sheet Flow",
                thisAssemblyPath,
                typeof(StartupCommand).FullName)
            {
                ToolTip = "Batch export Revit sheets to DWG, PDF, DWF with automatic OLE image embedding and custom naming.",
                LargeImage = LoadPngResource("RibbonIcon32.png"),
                Image = LoadPngResource("RibbonIcon16.png")
            };

            panel.AddItem(buttonData);
        }

        private static BitmapImage? LoadPngResource(string iconFileName)
        {
            try
            {
                var uri = new Uri($"pack://application:,,,/Pro_Sheets;component/Resources/Icons/{iconFileName}", UriKind.Absolute);
                return new BitmapImage(uri);
            }
            catch
            {
                // Fallback: try loading from local Resources\Icons\ directory beside DLL
                try
                {
                    string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
                    string localPath = Path.Combine(dir, "Resources", "Icons", iconFileName);
                    if (File.Exists(localPath))
                    {
                        return new BitmapImage(new Uri(localPath, UriKind.Absolute));
                    }
                }
                catch { }
            }
            return null;
        }
    }
}