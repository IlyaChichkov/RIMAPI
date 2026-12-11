using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Verse;
using RIMAPI.Http;

namespace RIMAPI.Core
{
    public class DocumentationController
    {
        private readonly IDocumentationService _docService;
        private readonly string _modFolderPath;

        public DocumentationController(IDocumentationService docService)
        {
            _docService = docService;
            _modFolderPath = GetModFolderPath();
        }

        [Get("/api/v1/core/docs/export")]
        public async Task ExportCoreDocumentation(RimApiContext context)
        {
            await ExportDocumentation(context, true);
        }

        [Get("/api/v1/docs")]
        public async Task GetDocumentation(RimApiContext context)
        {
            var format = context.Request.QueryString["format"] ?? "html";

            try
            {
                switch (format.ToLowerInvariant())
                {
                    case "json":
                        var docs = _docService.GenerateDocumentation();
                        await ResponseBuilder.SendSuccess(context.Response, docs);
                        break;

                    case "markdown":
                        var markdown = _docService.GenerateMarkdown();
                        await SendRawResponse(context.Response, markdown, "text/markdown");
                        break;

                    default:
                        var html = GenerateHtmlDocumentation();
                        await SendRawResponse(context.Response, html, "text/html");
                        break;
                }
            }
            catch (Exception ex)
            {
                LogApi.Error($"Error generating documentation: {ex}");
                await ResponseBuilder.SendError(
                    context.Response,
                    HttpStatusCode.InternalServerError,
                    "Failed to generate documentation"
                );
            }
        }

        private async Task SendRawResponse(
            RimApiResponse response,
            string content,
            string contentType
        )
        {
            try
            {
                response.StatusCode = 200;
                response.ContentType = contentType.Contains("charset=")
                    ? contentType
                    : contentType + "; charset=utf-8";

                var buffer = Encoding.UTF8.GetBytes(content);
                await response.SendAsync(buffer);
            }
            catch (Exception ex)
            {
                LogApi.Error($"Error sending raw response: {ex}");
                throw;
            }
        }

        private string GenerateHtmlDocumentation()
        {
            var markdown = _docService.GenerateMarkdown();

            // Simple markdown to HTML conversion
            var html = markdown
                .Replace("# ", "<h1>")
                .Replace("\n#", "</h1>\n<h1>")
                .Replace("## ", "<h2>")
                .Replace("\n##", "</h2>\n<h2>")
                .Replace("### ", "<h3>")
                .Replace("\n###", "</h3>\n<h3>")
                .Replace("```json", "<pre><code class=\"language-json\">")
                .Replace("```", "</code></pre>")
                .Replace("**", "<strong>")
                .Replace("**", "</strong>")
                .Replace("\n\n", "</p><p>")
                .Replace("\n", "<br/>");

            return $@"
<!DOCTYPE html>
<html>
<head>
    <title>RimWorld REST API Documentation</title>
    <style>
        body {{ font-family: Arial, sans-serif; margin: 40px; line-height: 1.6; }}
        pre {{ background: #f4f4f4; padding: 15px; border-radius: 5px; overflow-x: auto; }}
        code {{ background: #f4f4f4; padding: 2px 5px; border-radius: 3px; }}
        table {{ border-collapse: collapse; width: 100%; margin: 15px 0; }}
        th, td {{ border: 1px solid #ddd; padding: 12px; text-align: left; }}
        th {{ background-color: #f2f2f2; font-weight: bold; }}
        .endpoint {{ background: #e8f4fd; padding: 10px; border-radius: 5px; margin: 10px 0; }}
        .method-get {{ color: #00a000; }}
        .method-post {{ color: #ffa500; }}
        .method-put {{ color: #007bff; }}
        .method-delete {{ color: #dc3545; }}
    </style>
</head>
<body>
    {html}
</body>
</html>";
        }

        // Additional endpoint for specific extension documentation
        [Get("/api/v1/docs/extensions/{extensionId}")]
        public Task GetExtensionDocumentation(RimApiContext context)
        {
            // Auto-routing accepts Task Handler(RimApiContext) only. Keep the
            // two-argument overload callable for extensions, without a route attribute.
            var extensionId = Uri.UnescapeDataString(context.Request.Url.AbsolutePath.TrimEnd('/').Split('/').Last());
            return GetExtensionDocumentation(context, extensionId);
        }

        public async Task GetExtensionDocumentation(RimApiContext context, string extensionId)
        {
            try
            {
                var docs = _docService.GenerateDocumentation();
                var extensionSection = docs.Sections.FirstOrDefault(s =>
                    string.Equals(s.ExtensionId, extensionId, StringComparison.OrdinalIgnoreCase)
                    || (s.ExtensionId == null && s.Name.Replace(" ", "").Equals(extensionId, StringComparison.OrdinalIgnoreCase))
                );

                if (extensionSection == null)
                {
                    await ResponseBuilder.SendError(
                        context.Response,
                        HttpStatusCode.NotFound,
                        $"Extension '{extensionId}' not found"
                    );
                    return;
                }

                await ResponseBuilder.SendSuccess(context.Response, extensionSection);
            }
            catch (Exception ex)
            {
                LogApi.Error($"Error generating extension documentation: {ex}");
                await ResponseBuilder.SendError(
                    context.Response,
                    HttpStatusCode.InternalServerError,
                    "Failed to generate extension documentation"
                );
            }
        }

        // Health check endpoint for documentation service
        [Get("/api/v1/docs/health")]
        public async Task GetHealth(RimApiContext context)
        {
            try
            {
                var docs = _docService.GenerateDocumentation();
                var healthInfo = new
                {
                    status = "healthy",
                    generated_at = DateTime.UtcNow,
                    total_endpoints = docs.Sections.Sum(s => s.Endpoints.Count),
                    total_extensions = docs.Sections.Count - 1, // minus core
                    sections = docs.Sections.Select(s => s.Name),
                };

                await ResponseBuilder.SendSuccess(context.Response, healthInfo);
            }
            catch (Exception ex)
            {
                await ResponseBuilder.SendError(
                    context.Response,
                    HttpStatusCode.InternalServerError,
                    $"Documentation service unhealthy: {ex.Message}"
                );
            }
        }

        [Get("/api/v1/docs/export")]
        public Task ExportDocumentation(RimApiContext context) => ExportDocumentation(context, false);

        public async Task ExportDocumentation(RimApiContext context, bool saveFile = false)
        {
            try
            {
                var format = context.Request.QueryString["format"] ?? "markdown";
                string content;
                string fileName;
                string contentType;

                switch (format.ToLowerInvariant())
                {
                    case "json":
                        var docs = _docService.GenerateDocumentation();
                        content = JsonConvert.SerializeObject(docs, Formatting.Indented);
                        fileName = "api.json";
                        contentType = "application/json";
                        break;

                    case "markdown":
                    default:
                        content = _docService.GenerateMarkdown();
                        fileName = "api.md";
                        contentType = "text/markdown";
                        break;
                }

                if (saveFile)
                {
                    // Save to mod docs folder
                    var filePath = Path.Combine(_modFolderPath, "docs", fileName);
                    SaveToFile(filePath, content);
                    LogApi.Info($"Documentation exported to: {filePath}");
                }

                // Also return the content in response
                await SendRawResponse(context.Response, content, contentType);
            }
            catch (Exception ex)
            {
                LogApi.Error($"Error exporting documentation: {ex}");
                await ResponseBuilder.SendError(
                    context.Response,
                    HttpStatusCode.InternalServerError,
                    $"Failed to export documentation: {ex.Message}"
                );
            }
        }

        private string GetModFolderPath()
        {
            try
            {
                // Get the path to the mods folder
                var modsFolder = GenFilePaths.ModsFolderPath;

                // Try to find current mod folder by looking for our assembly
                var currentAssembly = Assembly.GetExecutingAssembly();
                var currentMod = LoadedModManager.RunningMods.FirstOrDefault(mod =>
                {
                    try
                    {
                        return mod.assemblies.loadedAssemblies.Contains(currentAssembly);
                    }
                    catch
                    {
                        return false;
                    }
                });

                if (currentMod != null)
                {
                    return currentMod.RootDir;
                }

                // Fallback: use RIMAPI folder name
                var rimapiFolder = Path.Combine(modsFolder, "RIMAPI");
                if (Directory.Exists(rimapiFolder))
                {
                    return rimapiFolder;
                }

                // Last resort: use mods folder
                return modsFolder;
            }
            catch (Exception ex)
            {
                LogApi.Error($"Error getting mod folder path: {ex}");
                return GenFilePaths.ModsFolderPath;
            }
        }

        private void SaveToFile(string filePath, string content)
        {
            try
            {
                var directory = Path.GetDirectoryName(filePath);
                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(filePath, content, Encoding.UTF8);
                LogApi.Info($"Successfully saved documentation to: {filePath}");
            }
            catch (Exception ex)
            {
                LogApi.Error($"Error saving documentation to file {filePath}: {ex}");
                throw;
            }
        }
    }
}
