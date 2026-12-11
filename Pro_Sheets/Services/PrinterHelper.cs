using System;
using System.Runtime.InteropServices;

namespace Pro_Sheets.Services
{
    /// <summary>
    /// Provides helper methods to open native Windows printer driver settings and advanced document options.
    /// </summary>
    public static class PrinterHelper
    {
        [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

        [DllImport("winspool.drv", SetLastError = true)]
        public static extern bool ClosePrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern int DocumentProperties(
            IntPtr hWnd,
            IntPtr hPrinter,
            string pDeviceName,
            IntPtr pDevModeOutput,
            IntPtr pDevModeInput,
            int fMode);

        [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern int AdvancedDocumentProperties(
            IntPtr hWnd,
            IntPtr hPrinter,
            string pDeviceName,
            IntPtr pDevModeOutput,
            IntPtr pDevModeInput);

        public const int DM_UPDATE = 1;
        public const int DM_COPY = 2;
        public const int DM_PROMPT = 4;
        public const int DM_MODIFY = 8;

        public const int DM_IN_BUFFER = DM_MODIFY;   // 8
        public const int DM_IN_PROMPT = DM_PROMPT;   // 4
        public const int DM_OUT_BUFFER = DM_COPY;    // 2

        /// <summary>
        /// Displays the printer driver's native Advanced Document Settings / Properties dialog.
        /// Uses Windows printui.dll to guarantee the dialog opens reliably for any printer driver (physical or virtual).
        /// </summary>
        public static bool ShowAdvancedDocumentProperties(IntPtr hWnd, string printerName)
        {
            if (string.IsNullOrWhiteSpace(printerName))
                return false;

            try
            {
                // Launch Printer Properties dialog which contains the Advanced settings tab.
                // Using rundll32 printui.dll guarantees execution across all Windows drivers (including virtual/PDF printers).
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "rundll32.exe",
                    Arguments = $"printui.dll,PrintUIEntry /p /n \"{printerName}\"",
                    UseShellExecute = true
                };
                System.Diagnostics.Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ShowAdvancedDocumentProperties error: {ex.Message}");
                // Fallback to Winspool DocumentProperties if rundll32 fails
                return ShowDocumentPropertiesWinspool(hWnd, printerName);
            }
        }

        /// <summary>
        /// Displays the printer driver's native Printing Preferences dialog (Layout, Paper/Quality).
        /// Uses Windows printui.dll to guarantee the preferences dialog opens reliably for any printer driver.
        /// </summary>
        public static bool ShowDocumentProperties(IntPtr hWnd, string printerName)
        {
            if (string.IsNullOrWhiteSpace(printerName))
                return false;

            try
            {
                // Launch Printing Preferences dialog.
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "rundll32.exe",
                    Arguments = $"printui.dll,PrintUIEntry /e /n \"{printerName}\"",
                    UseShellExecute = true
                };
                System.Diagnostics.Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ShowDocumentProperties error: {ex.Message}");
                return ShowDocumentPropertiesWinspool(hWnd, printerName);
            }
        }

        private static bool ShowDocumentPropertiesWinspool(IntPtr hWnd, string printerName)
        {
            IntPtr hPrinter = IntPtr.Zero;
            IntPtr devModePtr = IntPtr.Zero;
            try
            {
                if (!OpenPrinter(printerName, out hPrinter, IntPtr.Zero))
                    return false;

                int size = DocumentProperties(hWnd, hPrinter, printerName, IntPtr.Zero, IntPtr.Zero, 0);
                if (size <= 0)
                    return false;

                devModePtr = Marshal.AllocHGlobal(size);
                int initRes = DocumentProperties(hWnd, hPrinter, printerName, devModePtr, IntPtr.Zero, DM_OUT_BUFFER);
                if (initRes < 0)
                    return false;

                int res = DocumentProperties(hWnd, hPrinter, printerName, devModePtr, devModePtr, DM_IN_PROMPT | DM_IN_BUFFER | DM_OUT_BUFFER);
                return res == 1;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (devModePtr != IntPtr.Zero)
                    Marshal.FreeHGlobal(devModePtr);
                if (hPrinter != IntPtr.Zero)
                    ClosePrinter(hPrinter);
            }
        }
    }
}
