

using System;
using System.IO;
using Microsoft.Win32;

namespace Pro_Sheets.Services
{
    /// <summary>
    /// Safely detects whether Autodesk AutoCAD is installed and accessible on the host machine
    /// without making it a hard runtime dependency.
    /// Checks Windows Registry, registered COM ProgIDs, and standard Autodesk program files.
    /// </summary>
    public static class AutoCadAvailabilityService
    {
        private static bool? _isCachedAvailable;
        private static string? _cachedVersionName;
        private static string? _cachedProgId;
        private static readonly object _lock = new();

        /// <summary>
        /// Checks whether AutoCAD is available on this system.
        /// </summary>
        /// <param name="versionName">Returns a human-readable version string such as 'AutoCAD 2026' or 'AutoCAD 2024'.</param>
        /// <param name="progId">Returns the detected COM ProgID (e.g. 'AutoCAD.Application').</param>
        public static bool IsAvailable(out string versionName, out string progId)
        {
            lock (_lock)
            {
                if (_isCachedAvailable.HasValue)
                {
                    versionName = _cachedVersionName ?? "AutoCAD";
                    progId = _cachedProgId ?? "AutoCAD.Application";
                    return _isCachedAvailable.Value;
                }

                bool found = CheckAvailability(out versionName, out progId);
                _isCachedAvailable = found;
                _cachedVersionName = versionName;
                _cachedProgId = progId;
                return found;
            }
        }

        public static bool IsAvailable(out string versionName)
        {
            return IsAvailable(out versionName, out _);
        }

        public static bool IsAvailable()
        {
            return IsAvailable(out _, out _);
        }

        /// <summary>
        /// Resets the cached detection state (useful if AutoCAD was installed or registered while running).
        /// </summary>
        public static void ResetCache()
        {
            lock (_lock)
            {
                _isCachedAvailable = null;
                _cachedVersionName = null;
                _cachedProgId = null;
            }
        }

        private static bool CheckAvailability(out string versionName, out string progId)
        {
            versionName = "Not Detected";
            progId = string.Empty;

            try
            {
                // 1. Check version-specific ProgIDs in order of newest to older
                // AutoCAD 2026 = R25.1 / .26, AutoCAD 2025 = R25.0 / .25, AutoCAD 2024 = R24.3 / .24.3, etc.
                string[] candidateProgIds = {
                    "AutoCAD.Application.26",
                    "AutoCAD.Application.25",
                    "AutoCAD.Application.24.3",
                    "AutoCAD.Application.24.2",
                    "AutoCAD.Application.24.1",
                    "AutoCAD.Application.24",
                    "AutoCAD.Application.23",
                    "AutoCAD.Application" // Default registered ProgID
                };

                foreach (var candidate in candidateProgIds)
                {
                    Type? type = Type.GetTypeFromProgID(candidate);
                    if (type != null)
                    {
                        progId = candidate;
                        versionName = ResolveVersionFromProgId(candidate);
                        return true;
                    }
                }

                // 2. Check Windows Registry (HKLM & HKCU)
                if (CheckRegistry(Registry.LocalMachine, out versionName, out progId) ||
                    CheckRegistry(Registry.CurrentUser, out versionName, out progId))
                {
                    return true;
                }

                // 3. Check File System paths for acad.exe
                string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string autodeskDir = Path.Combine(programFiles, "Autodesk");
                if (Directory.Exists(autodeskDir))
                {
                    for (int year = 2026; year >= 2020; year--)
                    {
                        string acadExe = Path.Combine(autodeskDir, $"AutoCAD {year}", "acad.exe");
                        if (File.Exists(acadExe))
                        {
                            versionName = $"AutoCAD {year}";
                            progId = "AutoCAD.Application";
                            return true;
                        }
                    }
                }
            }
            catch
            {
                // Safe detection should never throw
            }

            return false;
        }

        private static bool CheckRegistry(RegistryKey rootKey, out string versionName, out string progId)
        {
            versionName = string.Empty;
            progId = string.Empty;

            try
            {
                using var key = rootKey.OpenSubKey(@"SOFTWARE\Autodesk\AutoCAD");
                if (key != null)
                {
                    var curVer = key.GetValue("CurVer") as string;
                    var subKeyNames = key.GetSubKeyNames();

                    if (subKeyNames != null && subKeyNames.Length > 0)
                    {
                        // Check if AutoCAD.Application COM type is registered
                        Type? generalType = Type.GetTypeFromProgID("AutoCAD.Application");
                        if (generalType != null)
                        {
                            progId = "AutoCAD.Application";
                            versionName = !string.IsNullOrWhiteSpace(curVer) ? $"AutoCAD ({curVer})" : "AutoCAD";
                            return true;
                        }
                    }
                }
            }
            catch { }

            return false;
        }

        private static string ResolveVersionFromProgId(string progId)
        {
            if (progId.EndsWith(".26", StringComparison.OrdinalIgnoreCase)) return "AutoCAD 2026";
            if (progId.EndsWith(".25", StringComparison.OrdinalIgnoreCase)) return "AutoCAD 2025";
            if (progId.StartsWith("AutoCAD.Application.24", StringComparison.OrdinalIgnoreCase)) return "AutoCAD 2024";
            if (progId.EndsWith(".23", StringComparison.OrdinalIgnoreCase)) return "AutoCAD 2023";
            return "AutoCAD";
        }

        /// <summary>
        /// Locates the headless accoreconsole.exe tool in the installed AutoCAD directory.
        /// </summary>
        public static string? GetAcCoreConsolePath()
        {
            try
            {
                string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string autodeskDir = Path.Combine(programFiles, "Autodesk");
                if (Directory.Exists(autodeskDir))
                {
                    for (int year = 2027; year >= 2018; year--)
                    {
                        string candidate = Path.Combine(autodeskDir, $"AutoCAD {year}", "accoreconsole.exe");
                        if (File.Exists(candidate))
                            return candidate;
                    }

                    foreach (var dir in Directory.GetDirectories(autodeskDir, "AutoCAD*"))
                    {
                        string candidate = Path.Combine(dir, "accoreconsole.exe");
                        if (File.Exists(candidate))
                            return candidate;
                    }
                }

                string[] hives = { @"SOFTWARE\Autodesk\AutoCAD", @"SOFTWARE\Autodesk\AutoCAD LT" };
                foreach (var hive in hives)
                {
                    using var baseKey = Registry.LocalMachine.OpenSubKey(hive);
                    if (baseKey != null)
                    {
                        foreach (var sub in baseKey.GetSubKeyNames())
                        {
                            using var subKey = baseKey.OpenSubKey(sub);
                            if (subKey != null)
                            {
                                var acadPath = subKey.GetValue("AcadLocation") as string;
                                if (!string.IsNullOrWhiteSpace(acadPath))
                                {
                                    string console = Path.Combine(acadPath, "accoreconsole.exe");
                                    if (File.Exists(console)) return console;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return null;
        }
    }
}
