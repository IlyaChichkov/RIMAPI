using System;
using System.Threading.Tasks;
using RIMAPI.Core;
using RIMAPI.Http;
using RIMAPI.Models;
using RIMAPI.Services;

namespace RIMAPI.Controllers
{
    public class WorkshopController
    {
        private readonly IWorkshopUploadService service;
        public WorkshopController(IWorkshopUploadService service) { this.service = service; }

        [Post("/api/v1/mods/workshop/upload")]
        [EndpointMetadata("Update an existing Steam Workshop mod", Category = "Workshop",
            Notes = "JSON package_id and published_file_id (decimal string) are required. Uses the native uploader, including asset preparation and metadata updates. HTTP success acknowledges an operation, not a completed publication. Poll operation_id. Requires a local non-official mod, matching existing PublishedFileId, Steam online and native upload eligibility. No new Workshop items are created.",
            ExampleRequest = "{\"package_id\":\"author.mod\",\"published_file_id\":\"1234567890\"}")]
        [ResponseExample(typeof(ApiResponse<WorkshopUploadDto>))]
        public async Task Upload(RimApiContext context)
        {
            var request = await context.Request.ReadBodyAsync<WorkshopUploadRequestDto>();
            await context.SendJsonResponse(service.Upload(request));
        }

        [Get("/api/v1/mods/workshop/uploads/{operation_id}")]
        [EndpointMetadata("Get Steam Workshop upload progress and result", Category = "Workshop",
            Notes = "Returns preparing/uploading/succeeded/failed/requires_agreement/unknown. HTTP 200 means the operation exists; inspect data.status and data.error_code for its outcome. An unknown outcome blocks new uploads. History survives API restart, not game-process restart; the latest 100 operations are retained. Polling does not retry or cancel Steam uploads.")]
        [ResponseExample(typeof(ApiResponse<WorkshopUploadDto>))]
        public async Task GetUpload(RimApiContext context)
        {
            string path = context.Request.Url.AbsolutePath.TrimEnd('/');
            string id = Uri.UnescapeDataString(path.Substring(path.LastIndexOf('/') + 1));
            await context.SendJsonResponse(service.GetUpload(id));
        }
    }
}
