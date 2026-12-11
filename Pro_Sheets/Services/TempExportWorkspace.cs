using System;
using System.IO;
using System.Threading;

namespace Pro_Sheets.Services
{
    /// <summary>
    /// Manages an isolated temporary workspace directory per DWG export job.
    /// Follows the required structure:
    /// Temp/
    ///    JobId/
    ///       Export/       (Native Revit DWG export output)
    ///       Processing/   (AutoCAD post-processing workspace)
    ///       Final/        (Validated final DWG ready for delivery)
    /// </summary>
    public sealed class TempExportWorkspace : IDisposable
    {
        public string JobId { get; }
        public string RootPath { get; }
        public string ExportDir { get; }
        public string ProcessingDir { get; }
        public string FinalDir { get; }

        public TempExportWorkspace(string? jobId = null)
        {
            string resolvedId = string.IsNullOrWhiteSpace(jobId) 
                ? Guid.NewGuid().ToString("N").Substring(0, 6) 
                : (jobId!.Length > 6 ? jobId.Substring(0, 6) : jobId);
            JobId = resolvedId;

            // Prefer C:\Temp\PS\<id> for minimum path length, with %TEMP%\P\<id> fallback
            string candidateRoot = Path.Combine(@"C:\Temp", "PS", resolvedId);
            try
            {
                Directory.CreateDirectory(candidateRoot);
                RootPath = candidateRoot;
            }
            catch
            {
                RootPath = Path.Combine(Path.GetTempPath(), "P", resolvedId);
                Directory.CreateDirectory(RootPath);
            }

            ExportDir = Path.Combine(RootPath, "E");
            ProcessingDir = Path.Combine(RootPath, "P");
            FinalDir = Path.Combine(RootPath, "F");

            Directory.CreateDirectory(ExportDir);
            Directory.CreateDirectory(ProcessingDir);
            Directory.CreateDirectory(FinalDir);
        }

        public string GetExportFilePath(string fileName) => Path.Combine(ExportDir, fileName);
        public string GetProcessingFilePath(string fileName) => Path.Combine(ProcessingDir, fileName);
        public string GetFinalFilePath(string fileName) => Path.Combine(FinalDir, fileName);

        public void Dispose()
        {
            // Attempt clean deletion with a few retries to handle any transient file locks
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    if (Directory.Exists(RootPath))
                    {
                        Directory.Delete(RootPath, true);
                    }
                    break;
                }
                catch (IOException)
                {
                    if (attempt < 3) Thread.Sleep(150);
                }
                catch (UnauthorizedAccessException)
                {
                    if (attempt < 3) Thread.Sleep(150);
                }
                catch
                {
                    break;
                }
            }
        }
    }
}
