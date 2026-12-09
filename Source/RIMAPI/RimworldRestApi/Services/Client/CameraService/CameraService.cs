using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using RIMAPI.CameraStreamer;
using RIMAPI.Core;
using RIMAPI.Models;
using RIMAPI.Models.Camera;
using UnityEngine;
using UnityStubs.Rendering;
using EngineApplication = Waylith.EngineApplication;
using Verse;

namespace RIMAPI.Services
{
    public class CameraService : ICameraService
    {
        public CameraService() { }

        public ApiResult ChangeZoom(int zoom)
        {
            try
            {
                Find.CameraDriver.SetRootPosAndSize(
                    Find.CameraDriver.MapPosition.ToVector3(),
                    zoom
                );
            }
            catch (Exception ex)
            {
                return ApiResult.Fail(ex.Message);
            }
            return ApiResult.Ok();
        }

        // Services are transient; captures still share the game's camera and render state.
        private const string CaptureUnavailableCode = "capture_unavailable";
        private static bool captureInProgress;
        internal static bool HideCaptureUI { get; private set; }

        private static MonoBehaviour CaptureHost => GameObject.Find("RimApi_ServerProcess").GetComponent<RimApiServerProcess>();

        private sealed class FrameUnavailableException : InvalidOperationException
        {
            public FrameUnavailableException() : base("No readable rendered frame is available. Restore the game window and wake the host display, then retry.") { }
        }

        private static string CaptureUnavailable()
        {
            if (Find.CurrentMap == null || Find.CameraDriver == null || Find.Camera == null)
                return "Cannot take a screenshot. No map is currently loaded.";
            if (!IsWindowPresenting() || ScreenCaptureBackend.Current == null)
                return "No rendered frame is available. Restore the game window and wake the host display, then retry.";
            return null;
        }

        private static bool IsWindowPresenting()
        {
            // Later 1.7 builds changed Window from GlfwWindow to IWindow. Avoid binding
            // to the old getter signature in the reference assembly; older builds are
            // checked again by the screen backend when the coroutine reads the frame.
            object app = EngineApplication.Instance;
            object window = app?.GetType().GetProperty("Window")?.GetValue(app);
            return window?.GetType().GetProperty("ShouldPresent")?.GetValue(window) is not false;
        }

        public ApiResult<string> TakeNativeScreenshot(NativeScreenshotRequestDto request)
        {
            request ??= new NativeScreenshotRequestDto();
            string fileName = string.IsNullOrEmpty(request.FileName) ? $"RIMAPI_{DateTime.Now.Ticks}" : request.FileName;
            if (fileName.Length > 240 || fileName == "." || fileName == ".." ||
                fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                fileName.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
                return ApiResult<string>.ValidationFail("file_name must be a file name without a directory.");

            bool hasPosition = request.CenterX.HasValue || request.CenterZ.HasValue || request.ZoomLevel.HasValue;
            if (hasPosition && (!request.CenterX.HasValue || !request.CenterZ.HasValue || !request.ZoomLevel.HasValue ||
                !float.IsFinite(request.CenterX.Value) || !float.IsFinite(request.CenterZ.Value) ||
                !float.IsFinite(request.ZoomLevel.Value) || request.ZoomLevel.Value <= 0))
                return ApiResult<string>.ValidationFail("center_x, center_z and a positive zoom_level must be supplied together with finite values.");

            string unavailable = CaptureUnavailable();
            if (unavailable != null)
                return ApiResult<string>.Fail(unavailable, HttpStatusCode.ServiceUnavailable, CaptureUnavailableCode);
            if (captureInProgress)
                return ApiResult<string>.Fail("Another screenshot is in progress. Retry when it completes.", HttpStatusCode.Conflict);

            captureInProgress = true;
            try
            {
                CaptureHost.StartCoroutine(NativeScreenshotRoutine(request, fileName));
                return ApiResult<string>.Ok($"Native screenshot '{fileName}' queued successfully.");
            }
            catch (Exception ex)
            {
                captureInProgress = false;
                return ApiResult<string>.Fail(ex.Message);
            }
        }

        private IEnumerator NativeScreenshotRoutine(NativeScreenshotRequestDto request, string fileName)
        {
            try
            {
                try
                {
                    if (request.CenterX.HasValue)
                        Find.CameraDriver.SetRootPosAndSize(new Vector3(request.CenterX.Value, 0, request.CenterZ.Value), request.ZoomLevel.Value);
                }
                catch (Exception ex)
                {
                    Log.Error($"[RIMAPI] Failed to position native screenshot: {ex}");
                    yield break;
                }
                // Let camera updates and map culling catch up with commands processed
                // in this update before capturing the following rendered frame.
                int requestedFrame = Time.frameCount;
                do { yield return null; } while (Time.frameCount == requestedFrame);
                HideCaptureUI = request.HideUI;
                yield return new WaitForEndOfFrame();
                try
                {
                    string unavailable = CaptureUnavailable();
                    if (unavailable != null) throw new InvalidOperationException(unavailable);
                    byte[] bytes = CaptureImage(new CameraScreenshotRequestDto { Format = "png", HideUI = request.HideUI }, out _, out _);
                    string folder = GenFilePaths.ScreenshotFolderPath;
                    Directory.CreateDirectory(folder);
                    File.WriteAllBytes(Path.Combine(folder, fileName + ".png"), bytes);
                }
                catch (Exception ex) { Log.Error($"[RIMAPI] Failed to save native screenshot: {ex}"); }
            }
            finally { HideCaptureUI = false; captureInProgress = false; }
        }

        public ApiResult MoveToPosition(int x, int y)
        {
            try
            {
                IntVec3 position = new IntVec3(x, 0, y);
                Find.CameraDriver.JumpToCurrentMapLoc(position);
            }
            catch (Exception ex)
            {
                return ApiResult.Fail(ex.Message);
            }
            return ApiResult.Ok();
        }

        public ApiResult JumpToPawn(int pawnId)
        {
            try
            {
                var map = Find.CurrentMap;
                if (map == null)
                    return ApiResult.Fail("No map is currently active.");

                var pawn = FindSpawnedPawn(map, pawnId);
                if (pawn == null)
                    return ApiResult.NotFound($"Pawn {pawnId} not found on the current map.");

                Find.CameraDriver.JumpToCurrentMapLoc(pawn.Position);
            }
            catch (Exception ex)
            {
                return ApiResult.Fail(ex.Message);
            }
            return ApiResult.Ok();
        }

        private static Pawn FindSpawnedPawn(Map map, int pawnId)
        {
            foreach (var pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (pawn.thingIDNumber == pawnId)
                    return pawn;
            }
            return null;
        }
        private static byte[] CaptureImage(CameraScreenshotRequestDto request, out int width, out int height, bool directCamera = false)
        {
            width = Mathf.Clamp(request.Width ?? Screen.width, 16, 7680);
            height = Mathf.Clamp(request.Height ?? Screen.height, 16, 4320);
            RenderTexture previous = RenderTexture.active;
            RenderTexture target = null;
            Texture2D texture = null;
            try
            {
                target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
                if (directCamera && request.HideUI)
                {
                    // Retain the synchronous service method for extensions that render directly.
                    var camera = Find.Camera;
                    RenderTexture oldTarget = camera.targetTexture;
                    try { camera.targetTexture = target; camera.Render(); }
                    finally { camera.targetTexture = oldTarget; }
                }
                else if (ScreenCaptureBackend.Current?.TryCopyScreenInto(target) != true)
                {
                    throw new FrameUnavailableException();
                }

                RenderTexture.active = target;
                texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                return string.Equals(request.Format, "png", StringComparison.OrdinalIgnoreCase)
                    ? texture.EncodeToPNG()
                    : texture.EncodeToJPG(Mathf.Clamp(request.Quality, 1, 100));
            }
            finally
            {
                RenderTexture.active = previous;
                if (texture != null) UnityEngine.Object.Destroy(texture);
                if (target != null) RenderTexture.ReleaseTemporary(target);
            }
        }

        private static CameraScreenshotResponseDto CaptureScreenshotAsDto(CameraScreenshotRequestDto request, bool directCamera = false)
        {
            byte[] imageBytes = CaptureImage(request, out int width, out int height, directCamera);
            string format = string.Equals(request.Format, "png", StringComparison.OrdinalIgnoreCase) ? "png" : "jpeg";
            return new CameraScreenshotResponseDto
            {
                Image = new ImageData { DataUri = $"data:image/{format};base64,{Convert.ToBase64String(imageBytes)}" },
                Metadata = new ImageMetadata { Format = format, Width = width, Height = height, SizeBytes = imageBytes.Length },
                GameContext = new GameContext { CurrentTick = Find.TickManager?.TicksGame ?? 0 }
            };
        }

        public ApiResult<CameraScreenshotResponseDto> MakeScreenshot(CameraScreenshotRequestDto request)
        {
            request ??= new CameraScreenshotRequestDto();
            string unavailable = CaptureUnavailable();
            if (unavailable != null)
                return ApiResult<CameraScreenshotResponseDto>.Fail(unavailable, HttpStatusCode.ServiceUnavailable, CaptureUnavailableCode);
            try { return ApiResult<CameraScreenshotResponseDto>.Ok(CaptureScreenshotAsDto(request, directCamera: true)); }
            catch (Exception ex) { return ApiResult<CameraScreenshotResponseDto>.Fail(ex.Message); }
        }

        public ApiResult<StreamStatusDto> GetStreamStatus(ICameraStream stream)
        {
            var result = stream.GetStatus();
            return ApiResult<StreamStatusDto>.Ok(result);
        }

        public ApiResult SetupStream(ICameraStream stream, StreamConfigDto config)
        {
            try
            {
                stream.SetConfig(config);
            }
            catch (Exception ex)
            {
                return ApiResult.Fail(ex.Message);
            }
            return ApiResult.Ok();
        }

        public ApiResult StartStream(ICameraStream stream)
        {
            try
            {
                stream.StartStreaming();
            }
            catch (Exception ex)
            {
                return ApiResult.Fail(ex.Message);
            }
            return ApiResult.Ok();
        }

        public ApiResult StopStream(ICameraStream stream)
        {
            try
            {
                stream.StopStreaming();
            }
            catch (Exception ex)
            {
                return ApiResult.Fail(ex.Message);
            }
            return ApiResult.Ok();
        }

        public Task<ApiResult<CameraScreenshotResponseDto>> MakeScreenshotAsync(CameraScreenshotRequestDto request)
        {
            request ??= new CameraScreenshotRequestDto();
            if (request.Format != null && !string.Equals(request.Format, "png", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(request.Format, "jpeg", StringComparison.OrdinalIgnoreCase) && !string.Equals(request.Format, "jpg", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(ApiResult<CameraScreenshotResponseDto>.ValidationFail("format must be png, jpeg or jpg."));
            string unavailable = CaptureUnavailable();
            if (unavailable != null)
                return Task.FromResult(ApiResult<CameraScreenshotResponseDto>.Fail(unavailable, HttpStatusCode.ServiceUnavailable, CaptureUnavailableCode));
            if (captureInProgress)
                return Task.FromResult(ApiResult<CameraScreenshotResponseDto>.Fail("Another screenshot is in progress. Retry when it completes.", HttpStatusCode.Conflict));

            var tcs = new TaskCompletionSource<ApiResult<CameraScreenshotResponseDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
            captureInProgress = true;
            try { CaptureHost.StartCoroutine(CaptureScreenshotCoroutine(request, tcs)); }
            catch (Exception ex)
            {
                captureInProgress = false;
                tcs.TrySetResult(ApiResult<CameraScreenshotResponseDto>.Fail(ex.Message));
            }
            return tcs.Task;
        }

        private IEnumerator CaptureScreenshotCoroutine(CameraScreenshotRequestDto request, TaskCompletionSource<ApiResult<CameraScreenshotResponseDto>> tcs)
        {
            try
            {
                // Let camera updates and map culling catch up with commands processed
                // in this update before capturing the following rendered frame.
                int requestedFrame = Time.frameCount;
                do { yield return null; } while (Time.frameCount == requestedFrame);
                HideCaptureUI = request.HideUI;
                yield return new WaitForEndOfFrame();
                try
                {
                    string unavailable = CaptureUnavailable();
                    tcs.TrySetResult(unavailable == null
                        ? ApiResult<CameraScreenshotResponseDto>.Ok(CaptureScreenshotAsDto(request))
                        : ApiResult<CameraScreenshotResponseDto>.Fail(unavailable, HttpStatusCode.ServiceUnavailable, CaptureUnavailableCode));
                }
                catch (FrameUnavailableException ex)
                {
                    tcs.TrySetResult(ApiResult<CameraScreenshotResponseDto>.Fail(ex.Message, HttpStatusCode.ServiceUnavailable, CaptureUnavailableCode));
                }
                catch (Exception ex)
                {
                    Log.Error($"[RIMAPI] Failed to capture screenshot: {ex}");
                    tcs.TrySetResult(ApiResult<CameraScreenshotResponseDto>.Fail(ex.Message));
                }
            }
            finally { HideCaptureUI = false; captureInProgress = false; }
        }
    }
}
