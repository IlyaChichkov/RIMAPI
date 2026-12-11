using System;
using RIMAPI.Core;
using RIMAPI.Models;

namespace RIMAPI.Services
{
    public interface IWorkshopUploadService
    {
        ApiResult<WorkshopUploadDto> Upload(WorkshopUploadRequestDto request);
        ApiResult<WorkshopUploadDto> GetUpload(string operationId);
    }

    // The adapter owns game/Steam objects; none are included in HTTP DTOs.
    public interface IWorkshopUploadDriver
    {
        ApiResult Validate(string packageId, ulong publishedFileId);
        void Start(string packageId, ulong publishedFileId, Action<WorkshopUploadCompletion> completed);
        WorkshopUploadProgress Poll();
    }

    public sealed class WorkshopUploadProgress
    {
        public bool Submitting { get; set; }
        public string Stage { get; set; }
        public ulong BytesProcessed { get; set; }
        public ulong BytesTotal { get; set; }
    }

    public sealed class WorkshopUploadCompletion
    {
        public bool Succeeded { get; set; }
        public bool OutcomeUnknown { get; set; }
        public bool NeedsWorkshopAgreement { get; set; }
        public string SteamResult { get; set; }
        public string ErrorCode { get; set; }
        public string Error { get; set; }
    }
}
