using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web;
using Sitecore;
using Sitecore.Configuration;
using Sitecore.Eventing;
using Sitecore.Events.Hooks;

namespace DeliveryDiagnostics
{
    public sealed class DeliveryHook : IHook
    {
        public void Initialize() { EventManager.Subscribe(new Action<SnapshotRequest>(Handle)); }

        private static void Handle(SnapshotRequest request)
        {
            if (request == null || request.Id == Guid.Empty || request.ExpiresUtc < DateTime.UtcNow) return;
            if (!Transport.Verify(request)) return;
            string text;
            try
            {
                switch (request.Operation)
                {
                    case "log": text = Snapshots.LatestLog(MainUtil.MapPath(Settings.LogFolder), request.LogType); break;
                    case "inventory": text = Snapshots.Inventory(HttpRuntime.AppDomainAppPath); break;
                    default: return;
                }
            }
            catch (IOException) { text = "Snapshot unavailable: file changed or could not be read."; }
            catch (UnauthorizedAccessException) { text = "Snapshot unavailable: access denied."; }

            Transport.Send(new SnapshotReply { Id = request.Id, Instance = Settings.InstanceName, Text = text });
        }
    }

    public static class Snapshots
    {
        public const int Limit = 8192;

        // Mirrors Sitecore's own log file naming convention (log*.txt, search.log.*.txt,
        // publishing.log.*.txt, and so on for the other built-in categories).
        // Restricting to a known list keeps an externally supplied LogType from
        // turning into an arbitrary file-search pattern.
        public static readonly string[] KnownLogTypes =
        {
            "log", "404", "Client", "Crawling", "EDS", "EXM", "FXM",
            "Owin", "Publishing", "Search", "SPE", "Sitecron", "WebDAV"
        };

        public static string NormalizeLogType(string logType)
        {
            foreach (var known in KnownLogTypes)
            {
                if (string.Equals(known, logType, StringComparison.OrdinalIgnoreCase)) return known;
            }
            return "log";
        }

        public static string LatestLog(string folder, string logType)
        {
            var type = NormalizeLogType(logType);
            var latest = new DirectoryInfo(folder).EnumerateFiles(type + "*.txt")
                .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(f => f.CreationTimeUtc).ThenByDescending(f => f.Name).FirstOrDefault();
            if (latest == null) return "[" + type + "] No matching log.";
            using (var stream = new FileStream(latest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var bytes = new byte[Limit];
                var length = stream.Length;
                stream.Position = Math.Max(0, length - Limit);
                int count = 0, read;
                while (count < bytes.Length && (read = stream.Read(bytes, count, bytes.Length - count)) > 0) count += read;
                var tail = Encoding.UTF8.GetString(bytes, 0, count);
                return "[" + type + "] " + latest.Name + (length > Limit ? " (last 8 KiB)" : "") + Environment.NewLine + tail;
            }
        }

        public static string Inventory(string root)
        {
            var output = new StringBuilder();
            foreach (var part in new[] { "bin", "App_Config" })
            {
                var pending = new Stack<DirectoryInfo>();
                pending.Push(new DirectoryInfo(Path.Combine(root, part)));
                while (pending.Count > 0)
                {
                    var dir = pending.Pop();
                    if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (var entry in dir.EnumerateFileSystemInfos().OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        var child = entry as DirectoryInfo;
                        if (child != null) { pending.Push(child); continue; }
                        bool dll = entry.Extension.Equals(".dll", StringComparison.OrdinalIgnoreCase);
                        if (!dll && !entry.Extension.Equals(".config", StringComparison.OrdinalIgnoreCase)) continue;
                        string version = dll ? System.Diagnostics.FileVersionInfo.GetVersionInfo(entry.FullName).FileVersion : "";
                        string row = entry.FullName.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1)
                            + " | " + version + " | " + entry.LastWriteTimeUtc.ToString("u");
                        if (output.Length + row.Length + 2 > Limit) return output + "[inventory truncated]";
                        output.AppendLine(row);
                    }
                }
            }
            return output.Length == 0 ? "No matching files." : output.ToString();
        }
    }
}
