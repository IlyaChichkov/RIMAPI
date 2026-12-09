using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RIMAPI.Core;
using RIMAPI.Models.Camera;

internal static class ScreenshotContractChecks
{
    public static void Run()
    {
        var settings = new JsonSerializerSettings { ContractResolver = new SnakeCaseContractResolver() };
        var request = JsonConvert.DeserializeObject<NativeScreenshotRequestDto>(
            "{\"file_name\":\"colony\",\"center_x\":60,\"center_z\":70,\"zoom_level\":20,\"hide_ui\":false}", settings);
        if (request.HideUI || request.FileName != "colony" || request.CenterX != 60 || request.CenterZ != 70 || request.ZoomLevel != 20)
            throw new Exception("Native screenshot must honor the documented JSON fields, including hide_ui=false.");
        var serialized = JObject.Parse(JsonConvert.SerializeObject(request, settings));
        if (serialized["hide_ui"]?.Value<bool>() != false || serialized.Property("hide_u_i") != null)
            throw new Exception("Screenshot UI flags must serialize as hide_ui.");
        if (!JsonConvert.DeserializeObject<NativeScreenshotRequestDto>("{}", settings).HideUI ||
            !JsonConvert.DeserializeObject<CameraScreenshotRequestDto>("{}", settings).HideUI)
            throw new Exception("Screenshot requests hide UI by default.");
        Console.WriteLine("PASS screenshot JSON: native fields, hide_ui=false, wire naming and defaults");
    }
}
