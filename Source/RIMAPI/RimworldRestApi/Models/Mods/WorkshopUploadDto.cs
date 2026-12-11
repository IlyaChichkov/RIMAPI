using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RIMAPI.Models
{
    public class WorkshopUploadRequestDto
    {
        public string PackageId { get; set; }
        // A decimal string avoids loss of precision in JavaScript clients.
        public string PublishedFileId { get; set; }
        [JsonExtensionData(WriteData = false)]
        public IDictionary<string, JToken> AdditionalFields { get; set; }
    }

    public class WorkshopUploadDto
    {
        public string OperationId { get; set; }
        public string PackageId { get; set; }
        public string PublishedFileId { get; set; }
        public string Status { get; set; }
        public string Stage { get; set; }
        public double? Progress { get; set; }
        public ulong BytesProcessed { get; set; }
        public ulong BytesTotal { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public string SteamResult { get; set; }
        public bool NeedsWorkshopAgreement { get; set; }
        public string ErrorCode { get; set; }
        public string Error { get; set; }

        internal WorkshopUploadDto Copy() => (WorkshopUploadDto)MemberwiseClone();
    }
}
