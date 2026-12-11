using System.Net;
using System.Text;
using System.Text.Json;
using RIMAPI.Controllers;
using RIMAPI.Core;
using RIMAPI.Models;
using RIMAPI.Services;

internal static class WorkshopUploadChecks
{
    private static readonly Driver HttpDriver = new Driver();
    private static readonly WorkshopUploadService HttpService = new WorkshopUploadService(HttpDriver);
    public static Router CreateRouter()
    {
        var controller = new WorkshopController(HttpService);
        var router = new Router();
        router.AddRoute("POST", "/api/v1/mods/workshop/upload", controller.Upload);
        router.AddRoute("GET", "/api/v1/mods/workshop/uploads/{operation_id}", controller.GetUpload);
        return router;
    }

    public static async Task Run(HttpClient client)
    {
        var driver = new Driver();
        var service = new WorkshopUploadService(driver, capacity: 2);
        var request = new WorkshopUploadRequestDto { PackageId = "author.mod", PublishedFileId = "18446744073709551615" };
        foreach (var id in new[] { null, "", "0", "-1", "+1", "1.5", " 1", "18446744073709551616" })
            Require(service.Upload(new WorkshopUploadRequestDto { PackageId = request.PackageId, PublishedFileId = id }).StatusCode == HttpStatusCode.BadRequest, "invalid item IDs are rejected before native calls");
        Require(driver.Starts == 0 && driver.Validations == 0, "bad input cannot invoke a publisher");
        driver.Validation = ApiResult.Fail("Steam unavailable", HttpStatusCode.ServiceUnavailable, "steam_unavailable");
        var unavailable = service.Upload(request);
        Require(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable && unavailable.ErrorCode == "steam_unavailable" && driver.Starts == 0, "native preconditions preserve status/code and do not start");
        driver.Validation = ApiResult.Ok();
        var accepted = service.Upload(request);
        var token = accepted.Data.OperationId;
        Require(accepted.Success && accepted.Data.Status == "preparing" && accepted.Data.CompletedAt == null, "acceptance does not claim publication");
        accepted.Data.Status = "mutated";
        Require(service.GetUpload(token).Data.Status == "preparing", "responses do not mutate operation history");
        var conflict = service.Upload(request);
        Require(conflict.StatusCode == HttpStatusCode.Conflict && conflict.Data.OperationId == token && driver.Starts == 1, "overlap returns recoverable operation ID without republishing");
        driver.Progress = new WorkshopUploadProgress { Submitting = true, Stage = "uploading_content", BytesProcessed = 150, BytesTotal = 100 };
        Require(service.GetUpload(token).Data.Progress == 1, "progress ratio is finite and bounded");
        driver.Progress.BytesTotal = 0;
        Require(service.GetUpload(token).Data.Progress == null, "unknown byte total is not NaN or false completion");
        driver.Done(new WorkshopUploadCompletion { Succeeded = true, SteamResult = "k_EResultOK" });
        var done = service.GetUpload(token).Data;
        Require(done.Status == "succeeded" && done.CompletedAt != null && done.Progress == 1, "Steam completion confirms success");
        var second = service.Upload(request).Data.OperationId;
        driver.Done(new WorkshopUploadCompletion { NeedsWorkshopAgreement = true, ErrorCode = "workshop_agreement_required" });
        Require(service.GetUpload(second).Data.Status == "requires_agreement", "legal agreement is not reported as successful publication");
        var third = service.Upload(request).Data.OperationId;
        Require(service.GetUpload(token).StatusCode == HttpStatusCode.NotFound && service.GetUpload(second).Success, "bounded history evicts oldest completed operations");
        driver.Done(new WorkshopUploadCompletion { ErrorCode = "steam_upload_failed", Error = "Denied" });
        Require(service.GetUpload(third).Data.Status == "failed" && service.GetUpload(third).Data.Error == "Denied", "failed uploads remain inspectable");

        driver.ThrowOnStart = true;
        var unknown = service.Upload(request).Data;
        Require(unknown.Status == "unknown" && service.Upload(request).StatusCode == HttpStatusCode.Conflict, "exception after possible submission blocks unsafe retry");
        driver.Done(new WorkshopUploadCompletion { Succeeded = true });
        Require(service.GetUpload(unknown.OperationId).Data.Status == "succeeded", "late Steam callback resolves an unknown outcome");
        driver.ThrowOnStart = false;
        var io = service.Upload(request).Data;
        driver.Done(new WorkshopUploadCompletion { OutcomeUnknown = true, ErrorCode = "steam_io_failure" });
        Require(service.GetUpload(io.OperationId).Data.Status == "unknown" && service.Upload(request).StatusCode == HttpStatusCode.Conflict, "unconfirmed I/O outcome retains the publication guard");

        var synchronous = new Driver { CompleteDuringStart = true };
        var immediate = new WorkshopUploadService(synchronous).Upload(request);
        Require(immediate.Data.Status == "failed", "synchronous preparation failure is retained");
        var polling = new Driver { CompleteDuringPoll = true };
        var polled = new WorkshopUploadService(polling).Upload(request);
        Require(polled.Data.Status == "failed", "poll cannot overwrite a completed failure with stale progress");

        foreach (string body in new[] { "", "null", "{}", "{", "[]", "{\"package_id\":\"a.mod\",\"published_file_id\":\"1\",\"dry_run\":true}", "{\"package_id\":\"a.mod\",\"published_file_id\":\"0\"}" })
        {
            using var invalid = await client.PostAsync("/api/v1/mods/workshop/upload", new StringContent(body, Encoding.UTF8, "application/json"));
            Require(invalid.StatusCode == HttpStatusCode.BadRequest, "HTTP rejects missing/malformed/unsupported input without publishing");
        }
        Require(HttpDriver.Starts == 0, "invalid HTTP bodies never reached native Start");
        using var response = await client.PostAsync("/api/v1/mods/workshop/upload", new StringContent("{\"package_id\":\"author.mod\",\"published_file_id\":\"12345678901234567890\"}", Encoding.UTF8, "application/json"));
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        string operationId = json.GetProperty("data").GetProperty("operation_id").GetString();
        Require(response.StatusCode == HttpStatusCode.OK && json.GetProperty("data").GetProperty("published_file_id").GetString() == "12345678901234567890", "HTTP preserves full 64-bit item ID as a string");
        using var overlap = await client.PostAsync("/api/v1/mods/workshop/upload", new StringContent("{\"package_id\":\"author.mod\",\"published_file_id\":\"1\"}", Encoding.UTF8, "application/json"));
        Require(overlap.StatusCode == HttpStatusCode.Conflict && HttpDriver.Starts == 1, "HTTP conflict prevents duplicate submission");
        HttpDriver.Done(new WorkshopUploadCompletion { ErrorCode = "steam_upload_failed", SteamResult = "k_EResultAccessDenied", Error = "Access denied" });
        using var result = await client.GetAsync("/api/v1/mods/workshop/uploads/" + operationId + "/");
        var resultJson = JsonDocument.Parse(await result.Content.ReadAsStringAsync()).RootElement;
        Require(result.StatusCode == HttpStatusCode.OK && resultJson.GetProperty("success").GetBoolean()
            && resultJson.GetProperty("data").GetProperty("status").GetString() == "failed", "GET resource success is distinct from Steam outcome");
        using var badToken = await client.GetAsync("/api/v1/mods/workshop/uploads/not-an-id");
        using var missing = await client.GetAsync("/api/v1/mods/workshop/uploads/" + Guid.NewGuid().ToString("N"));
        Require(badToken.StatusCode == HttpStatusCode.BadRequest && missing.StatusCode == HttpStatusCode.NotFound, "HTTP distinguishes malformed and unknown operation IDs");
        Console.WriteLine("PASS Workshop operation lifecycle, history, callbacks, conflicts and HTTP validation");
    }

    private sealed class Driver : IWorkshopUploadDriver
    {
        public int Starts, Validations;
        public bool ThrowOnStart, CompleteDuringStart, CompleteDuringPoll;
        public ApiResult Validation = ApiResult.Ok();
        public WorkshopUploadProgress Progress = new WorkshopUploadProgress { Stage = "preparing" };
        public Action<WorkshopUploadCompletion> Done;
        public ApiResult Validate(string packageId, ulong id) { Validations++; return Validation; }
        public void Start(string packageId, ulong id, Action<WorkshopUploadCompletion> done)
        {
            Starts++; Done = done;
            if (CompleteDuringStart) done(new WorkshopUploadCompletion { ErrorCode = "preparation_failed" });
            if (ThrowOnStart) throw new InvalidOperationException("After possible submission");
        }
        public WorkshopUploadProgress Poll()
        {
            if (CompleteDuringPoll) Done(new WorkshopUploadCompletion { ErrorCode = "preparation_failed" });
            return Progress;
        }
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Workshop regression: " + reason);
    }
}
