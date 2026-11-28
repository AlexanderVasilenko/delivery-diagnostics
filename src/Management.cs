using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Web;
using System.Web.Caching;
using Sitecore.Eventing;
using Sitecore.Events.Hooks;

namespace DeliveryDiagnostics
{
    public sealed class ManagementHook : IHook
    {
        public void Initialize() { EventManager.Subscribe(new Action<SnapshotReply>(Receive)); }

        private static string Key(Guid id) { return "DeliveryDiagnostics:" + id.ToString("N"); }

        public static Guid Request(string operation, string logType = null)
        {
            if (operation != "log" && operation != "inventory") throw new ArgumentException("Unknown operation.");
            var id = Guid.NewGuid();
            HttpRuntime.Cache.Insert(Key(id), new ConcurrentDictionary<string,string>(), null,
                DateTime.UtcNow.AddMinutes(10), Cache.NoSlidingExpiration);
            Transport.Send(new SnapshotRequest
            {
                Id = id,
                ExpiresUtc = DateTime.UtcNow.AddMinutes(2),
                Operation = operation,
                LogType = operation == "log" ? logType : null
            });
            return id;
        }

        private static void Receive(SnapshotReply reply)
        {
            if (reply == null || String.IsNullOrWhiteSpace(reply.Instance) || reply.Instance.Length > 256
                || reply.Text == null || reply.Text.Length > 10000) return;
            if (!Transport.Verify(reply)) return;
            var results = HttpRuntime.Cache[Key(reply.Id)] as ConcurrentDictionary<string,string>;
            if (results != null) results.TryAdd(reply.Instance, reply.Text);
        }

        public static IDictionary<string,string> Results(Guid id)
        {
            return HttpRuntime.Cache[Key(id)] as ConcurrentDictionary<string,string>;
        }
    }
}
