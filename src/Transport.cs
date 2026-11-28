using System;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using Sitecore.Configuration;

namespace DeliveryDiagnostics
{
    [DataContract]
    public sealed class SnapshotRequest
    {
        [DataMember] public Guid Id { get; set; }
        [DataMember] public DateTime ExpiresUtc { get; set; }
        [DataMember] public string Operation { get; set; }
        [DataMember] public string LogType { get; set; }
        [DataMember] public string Signature { get; set; }
    }

    [DataContract]
    public sealed class SnapshotReply
    {
        [DataMember] public Guid Id { get; set; }
        [DataMember] public string Instance { get; set; }
        [DataMember] public string Text { get; set; }
        [DataMember] public string Signature { get; set; }
    }

    /// <summary>
    /// Signs and verifies SnapshotRequest/SnapshotReply with an HMAC over a shared
    /// secret (the DeliveryDiagnostics.SharedSecret setting), so a process with
    /// write access to the shared event queue database cannot forge a request or
    /// a reply without also knowing the secret. If the secret is not configured
    /// on a given role, that role neither signs nor requires a signature — set it
    /// identically on every role (CM and every CD) to turn this on. A role with
    /// the secret set will reject anything signed by a different (or no) secret,
    /// so a half-configured deployment fails visibly rather than silently
    /// trusting unsigned traffic. See README "Trust model".
    /// </summary>
    public static class Transport
    {
        public static void Send<T>(T value) where T : class
        {
            Sign(value);
            var database = Factory.GetDatabase(Settings.GetSetting("DeliveryDiagnostics.QueueDatabase", "core"));
            database.RemoteEvents.EventQueue.QueueEvent<T>(value, true, true);
        }

        public static bool Verify(SnapshotRequest request)
        {
            if (request == null) return false;
            return FixedTimeEquals(request.Signature, Compute(request.Id, request.ExpiresUtc, request.Operation, request.LogType));
        }

        public static bool Verify(SnapshotReply reply)
        {
            if (reply == null) return false;
            return FixedTimeEquals(reply.Signature, Compute(reply.Id, reply.Instance, reply.Text));
        }

        private static void Sign(object value)
        {
            var request = value as SnapshotRequest;
            if (request != null)
            {
                request.Signature = Compute(request.Id, request.ExpiresUtc, request.Operation, request.LogType);
                return;
            }
            var reply = value as SnapshotReply;
            if (reply != null)
            {
                reply.Signature = Compute(reply.Id, reply.Instance, reply.Text);
            }
        }

        private static string Compute(params object[] parts)
        {
            var secret = Settings.GetSetting("DeliveryDiagnostics.SharedSecret");
            if (string.IsNullOrEmpty(secret)) return null;

            var payload = string.Join("", parts.Select(ToInvariantString));
            using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret)))
            {
                return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
            }
        }

        private static string ToInvariantString(object value)
        {
            if (value == null) return string.Empty;
            if (value is DateTime) return ((DateTime)value).ToString("O", CultureInfo.InvariantCulture);
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        // Hand-rolled constant-time compare: System.Security.Cryptography.CryptographicOperations
        // (the BCL's own fixed-time compare) needs netstandard2.1+ and isn't available on the
        // net462/net48 targets this module builds for. Public so the admin page's CSRF token
        // check can reuse it instead of a plain StringComparison.Ordinal compare.
        public static bool FixedTimeEquals(string a, string b)
        {
            var left = Encoding.UTF8.GetBytes(a ?? string.Empty);
            var right = Encoding.UTF8.GetBytes(b ?? string.Empty);
            if (left.Length != right.Length) return false;

            int diff = 0;
            for (int i = 0; i < left.Length; i++) diff |= left[i] ^ right[i];
            return diff == 0;
        }
    }
}
