using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Sitecore.Configuration;

namespace DeliveryDiagnostics
{
    public interface IDiagnosticsAnalyzer
    {
        string Analyze(string snapshotText);
    }

    /// <summary>
    /// Free, local, no network. Default analyzer — always available, no setup required.
    /// </summary>
    public sealed class HeuristicAnalyzer : IDiagnosticsAnalyzer
    {
        // Matches a dotted exception type name anywhere on a line, e.g. the
        // "Lucene.Net.Store.LockObtainFailedException" in "ERROR ... Exception:
        // Lucene.Net.Store.LockObtainFailedException". Deliberately not anchored
        // to the word "ERROR" itself — an optional group right after a lazy
        // quantifier matches zero-width before ever trying to consume anything,
        // so an earlier version of this pattern never actually found a name.
        private static readonly Regex ExceptionToken = new Regex(
            @"[A-Za-z_][\w\.]*Exception\b", RegexOptions.Compiled);

        public string Analyze(string snapshotText)
        {
            if (string.IsNullOrWhiteSpace(snapshotText)) return "Nothing to analyze.";

            var lines = snapshotText.Split('\n');
            var errorCount = lines.Count(l => l.Contains("ERROR"));
            var warnCount = lines.Count(l => l.Contains("WARN"));

            if (errorCount == 0 && warnCount == 0)
                return "Heuristic check: no ERROR or WARN lines found in this snapshot.";

            var exceptions = new Dictionary<string, int>();
            foreach (var line in lines)
            {
                if (line.IndexOf("ERROR", StringComparison.Ordinal) < 0) continue;
                var m = ExceptionToken.Match(line);
                var name = m.Success ? m.Value : "(unspecified)";
                int c;
                exceptions[name] = exceptions.TryGetValue(name, out c) ? c + 1 : 1;
            }

            var sb = new StringBuilder("Heuristic check: ");
            sb.Append(errorCount).Append(" ERROR line(s), ").Append(warnCount).Append(" WARN line(s)");
            if (exceptions.Count > 0)
            {
                sb.Append(". Exception types seen: ");
                sb.Append(string.Join(", ", exceptions
                    .OrderByDescending(kv => kv.Value)
                    .Select(kv => kv.Key + " (" + kv.Value + ")")));
            }
            sb.Append(". This is a local keyword count, not a root-cause analysis — switch DeliveryDiagnostics.Analyzer to \"remote\" for that.");
            return sb.ToString();
        }
    }

    /// <summary>
    /// Calls the sidecar in ai-sidecar/ over plain HTTP. The sidecar holds the official
    /// Anthropic SDK, which targets net8.0 and cannot load inside this module's .NET
    /// Framework process — see ai-sidecar/README.md for why that split exists. Opt-in via
    /// the DeliveryDiagnostics.Analyzer setting; never throws into the page.
    /// </summary>
    public sealed class RemoteAnalyzer : IDiagnosticsAnalyzer
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        public string Analyze(string snapshotText)
        {
            var endpoint = Settings.GetSetting("DeliveryDiagnostics.AnalyzerEndpoint");
            if (string.IsNullOrEmpty(endpoint))
                return "No analyzer endpoint configured (DeliveryDiagnostics.AnalyzerEndpoint).";

            var key = Settings.GetSetting("DeliveryDiagnostics.AnalyzerKey");
            if (string.IsNullOrEmpty(key))
                return "No analyzer key configured (DeliveryDiagnostics.AnalyzerKey) — the sidecar refuses unauthenticated requests by default.";

            try
            {
                var requestBody = Json.Serialize(new Dictionary<string, string> { { "text", snapshotText } });
                var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new StringContent(requestBody, Encoding.UTF8, "application/json")
                };
                httpRequest.Headers.Add("X-Analyzer-Key", key);
                var response = Http.SendAsync(httpRequest).GetAwaiter().GetResult();
                var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

                if (!response.IsSuccessStatusCode)
                    return "Sidecar returned " + (int)response.StatusCode + ": " + body;

                var parsed = Json.Deserialize<Dictionary<string, object>>(body);
                object summary;
                return parsed != null && parsed.TryGetValue("summary", out summary)
                    ? Convert.ToString(summary)
                    : body;
            }
            catch (Exception ex)
            {
                return "Could not reach the analyzer sidecar at " + endpoint + ": " + ex.Message;
            }
        }
    }

    public static class AnalyzerFactory
    {
        public static IDiagnosticsAnalyzer Create()
        {
            var mode = Settings.GetSetting("DeliveryDiagnostics.Analyzer", "heuristic");
            if (string.Equals(mode, "remote", StringComparison.OrdinalIgnoreCase))
            {
                return new RemoteAnalyzer();
            }
            return new HeuristicAnalyzer();
        }
    }
}
