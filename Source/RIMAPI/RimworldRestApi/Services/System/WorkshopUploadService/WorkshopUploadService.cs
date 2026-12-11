using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using RIMAPI.Core;
using RIMAPI.Models;

namespace RIMAPI.Services
{
    /// <summary>Game-thread operation history. API-server restarts do not discard an upload.</summary>
    public class WorkshopUploadService : IWorkshopUploadService
    {
        private readonly IWorkshopUploadDriver driver;
        private readonly int capacity;
        private readonly Dictionary<string, WorkshopUploadDto> operations = new Dictionary<string, WorkshopUploadDto>();
        private readonly Queue<string> order = new Queue<string>();
        private WorkshopUploadDto active;

        public WorkshopUploadService(IWorkshopUploadDriver driver, int capacity = 100)
        {
            this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity;
        }

        public ApiResult<WorkshopUploadDto> Upload(WorkshopUploadRequestDto request)
        {
            if (request?.AdditionalFields?.Count > 0)
                return ApiResult<WorkshopUploadDto>.ValidationFail("Only package_id and published_file_id are supported; unknown body fields are rejected.");
            if (request == null || string.IsNullOrWhiteSpace(request.PackageId) || request.PackageId.Trim().Length > 120)
                return ApiResult<WorkshopUploadDto>.ValidationFail("package_id is required (at most 120 characters)");
            if (!ulong.TryParse(request.PublishedFileId, NumberStyles.None, CultureInfo.InvariantCulture, out var itemId) || itemId == 0)
                return ApiResult<WorkshopUploadDto>.ValidationFail("published_file_id must be a non-zero unsigned 64-bit decimal string");

            Update();
            if (active != null)
            {
                var conflict = ApiResult<WorkshopUploadDto>.Fail("A Workshop upload is already in progress; inspect data.operation_id before retrying.", HttpStatusCode.Conflict);
                conflict.Data = active.Copy();
                return conflict;
            }

            string packageId = request.PackageId.Trim();
            var validation = driver.Validate(packageId, itemId);
            if (!validation.Success)
                return ApiResult<WorkshopUploadDto>.Fail(validation.Errors.Count > 0 ? validation.Errors[0] : "Workshop upload validation failed", validation.StatusCode, validation.ErrorCode);

            while (order.Count >= capacity) operations.Remove(order.Dequeue());
            var operation = new WorkshopUploadDto
            {
                OperationId = Guid.NewGuid().ToString("N"), PackageId = packageId,
                PublishedFileId = itemId.ToString(CultureInfo.InvariantCulture),
                Status = "preparing", Stage = "preparing", StartedAt = DateTime.UtcNow,
            };
            operations.Add(operation.OperationId, operation);
            order.Enqueue(operation.OperationId);
            active = operation;
            try
            {
                driver.Start(packageId, itemId, result => Complete(operation, result));
                Update();
            }
            catch (Exception ex)
            {
                // A native call can throw after submitting. Preserve the operation and guard:
                // a later callback/poll can establish its outcome; a retry could publish twice.
                MarkUnknown(operation, ex);
            }
            return ApiResult<WorkshopUploadDto>.Ok(operation.Copy());
        }

        public ApiResult<WorkshopUploadDto> GetUpload(string operationId)
        {
            if (!Guid.TryParseExact(operationId, "N", out _))
                return ApiResult<WorkshopUploadDto>.ValidationFail("operation_id must be the 32-character token returned by upload");
            Update();
            return operations.TryGetValue(operationId, out var operation)
                ? ApiResult<WorkshopUploadDto>.Ok(operation.Copy())
                : ApiResult<WorkshopUploadDto>.NotFound("Workshop upload not found; history is process-local and retains the latest 100 operations.");
        }

        public void Update()
        {
            if (active == null) return;
            var operation = active;
            try
            {
                var progress = driver.Poll();
                // Poll can invoke the completion callback (for example a staging failure).
                if (!ReferenceEquals(active, operation) || progress == null) return;
                operation.Stage = progress.Stage;
                operation.BytesProcessed = progress.BytesProcessed;
                operation.BytesTotal = progress.BytesTotal;
                operation.Progress = progress.BytesTotal == 0 ? null
                    : Math.Clamp((double)progress.BytesProcessed / progress.BytesTotal, 0, 1);
                if (operation.Status != "unknown") operation.Status = progress.Submitting ? "uploading" : "preparing";
            }
            catch (Exception ex) { MarkUnknown(operation, ex); }
        }

        private static void MarkUnknown(WorkshopUploadDto operation, Exception error)
        {
            operation.Status = "unknown";
            operation.ErrorCode = "workshop_outcome_unknown";
            operation.Error = "Upload outcome is not established. Do not retry automatically. " + error.Message;
        }

        private void Complete(WorkshopUploadDto operation, WorkshopUploadCompletion result)
        {
            if (!ReferenceEquals(active, operation)) return;
            if (result.OutcomeUnknown)
            {
                operation.Status = "unknown";
                operation.SteamResult = result.SteamResult;
                operation.ErrorCode = result.ErrorCode ?? "workshop_outcome_unknown";
                operation.Error = result.Error ?? "Steam did not confirm the upload outcome. Do not retry automatically.";
                return;
            }
            operation.NeedsWorkshopAgreement = result.NeedsWorkshopAgreement;
            operation.SteamResult = result.SteamResult;
            operation.Status = result.NeedsWorkshopAgreement ? "requires_agreement" : result.Succeeded ? "succeeded" : "failed";
            operation.Stage = "finished";
            operation.CompletedAt = DateTime.UtcNow;
            operation.ErrorCode = result.ErrorCode;
            operation.Error = result.Error;
            if (result.Succeeded && !result.NeedsWorkshopAgreement) operation.Progress = 1;
            active = null;
        }
    }
}
