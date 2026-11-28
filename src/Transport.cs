using System;
using System.Runtime.Serialization;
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
    }

    [DataContract]
    public sealed class SnapshotReply
    {
        [DataMember] public Guid Id { get; set; }
        [DataMember] public string Instance { get; set; }
        [DataMember] public string Text { get; set; }
    }

    public static class Transport
    {
        public static void Send<T>(T value) where T : class
        {
            var database = Factory.GetDatabase(Settings.GetSetting("DeliveryDiagnostics.QueueDatabase", "core"));
            database.RemoteEvents.EventQueue.QueueEvent<T>(value, true, true);
        }
    }
}
