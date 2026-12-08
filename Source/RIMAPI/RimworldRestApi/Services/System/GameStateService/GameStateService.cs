using System;
using System.IO;
using System.Threading.Tasks;
using RIMAPI.Core;
using RIMAPI.Helpers;
using RIMAPI.Models;
using RimWorld;
using Verse;

namespace RIMAPI.Services
{
    public class GameStateService : IGameStateService
    {
        private static readonly TimeSpan SaveWaitTimeout = TimeSpan.FromSeconds(120);

        public ApiResult<GameStateDto> GetGameState()
        {
            try
            {
                return ApiResult<GameStateDto>.Ok(GamePlayHelper.GetGameStateDto());
            }
            catch (Exception ex)
            {
                LogApi.Error($"Error getting game state: {ex}");
                return ApiResult<GameStateDto>.Fail($"Failed to get game state: {ex.Message}");
            }
        }

        public ApiResult SetGameSpeed(int speed)
        {
            try
            {
                Find.TickManager.CurTimeSpeed = (TimeSpeed)speed;
                return ApiResult.Ok();
            }
            catch (Exception ex)
            {
                return ApiResult.Fail($"Failed to set game speed: {ex.Message}");
            }
        }

        public ApiResult GoToMainMenu()
        {
            LongEventHandler.ExecuteWhenFinished(() => GenScene.GoToMainMenu());
            return ApiResult.Ok();
        }

        public ApiResult QuitGame()
        {
            LongEventHandler.ExecuteWhenFinished(() => Root.Shutdown());
            return ApiResult.Ok();
        }

        public ApiResult GameSave(GameSaveRequestDto body)
        {
            try
            {
                var invalid = ValidateSave(body, out string saveName);
                if (invalid != null) return invalid;

                LongEventHandler.ExecuteWhenFinished(() =>
                {
                    LongEventHandler.QueueLongEvent(() => GameDataSaveLoader.SaveGame(saveName), "SavingLongEvent", false, null);
                    Messages.Message("Game saved as: " + saveName, MessageTypeDefOf.SilentInput);
                });

                return ApiResult.Ok();
            }
            catch (Exception ex)
            {
                return ApiResult.Fail($"Failed to initialize game save: {ex.Message}");
            }
        }

        public Task<ApiResult<GameSaveResultDto>> GameSaveAndWait(GameSaveRequestDto body)
        {
            var completion = new TaskCompletionSource<ApiResult<GameSaveResultDto>>();
            try
            {
                var invalid = ValidateSave(body, out string saveName);
                if (invalid != null)
                {
                    completion.SetResult(ApiResult<GameSaveResultDto>.Fail(invalid.Errors[0], invalid.StatusCode, invalid.ErrorCode));
                    return completion.Task;
                }

                string path = GenFilePaths.FilePathForSavedGame(saveName);
                // The queued event waits behind any earlier long event and never runs if one is stuck;
                // whichever result comes first answers the request, and the save itself is not cancelled.
                Task.Delay(SaveWaitTimeout).ContinueWith(_ => completion.TrySetResult(
                    ApiResult<GameSaveResultDto>.Fail(
                        $"Timed out after {SaveWaitTimeout.TotalSeconds:0} s waiting for the save to run; it may still complete.")));
                LongEventHandler.ExecuteWhenFinished(() =>
                {
                    LongEventHandler.QueueLongEvent(() =>
                    {
                        try
                        {
                            var before = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                            // Vanilla logs and swallows save exceptions, so the rewritten file is the only evidence.
                            GameDataSaveLoader.SaveGame(saveName);
                            var file = new FileInfo(path);
                            completion.TrySetResult(file.Exists && file.Length > 0 && file.LastWriteTimeUtc != before
                                ? ApiResult<GameSaveResultDto>.Ok(new GameSaveResultDto
                                {
                                    FileName = saveName,
                                    Path = path,
                                    Bytes = file.Length,
                                    Tick = Find.TickManager.TicksGame,
                                })
                                : ApiResult<GameSaveResultDto>.Fail("The game did not write the save; see the game log."));
                        }
                        catch (Exception ex)
                        {
                            completion.TrySetResult(ApiResult<GameSaveResultDto>.Fail($"Failed to save game: {ex.Message}"));
                        }
                    }, "SavingLongEvent", false, null);
                    Messages.Message("Game saved as: " + saveName, MessageTypeDefOf.SilentInput);
                });
            }
            catch (Exception ex)
            {
                completion.TrySetResult(ApiResult<GameSaveResultDto>.Fail($"Failed to initialize game save: {ex.Message}"));
            }
            return completion.Task;
        }

        private static ApiResult ValidateSave(GameSaveRequestDto body, out string saveName)
        {
            saveName = null;
            if (body == null) return ApiResult.ValidationFail("request body is required");
            if (Current.Game == null) return ApiResult.Fail("No active game is currently running.");
            if (GameDataSaveLoader.SavingIsTemporarilyDisabled) return ApiResult.Fail("Saving is temporarily disabled.");

            bool permadeath = Current.Game.Info.permadeathMode;
            if (!permadeath && string.IsNullOrWhiteSpace(body.FileName))
                return ApiResult.ValidationFail("file_name is required");

            saveName = permadeath
                ? Current.Game.Info.permadeathModeUniqueName
                : GenFile.SanitizedFileName(body.FileName);

            if (string.IsNullOrWhiteSpace(saveName)) return ApiResult.ValidationFail("file_name is required");
            return null;
        }

        public ApiResult GameLoad(GameLoadRequestDto body)
        {
            try
            {
                if (body == null || string.IsNullOrWhiteSpace(body.FileName))
                    return ApiResult.ValidationFail("file_name is required");
                string filePath = GenFilePaths.FilePathForSavedGame(body.FileName);
                if (!System.IO.File.Exists(filePath)) return ApiResult.NotFound($"Save file not found: {body.FileName}.rws");

                LongEventHandler.ExecuteWhenFinished(() =>
                {
                    if (!body.CheckVersion)
                    {
                        GameDataSaveLoader.LoadGame(body.FileName);
                    }
                    else if (body.SkipModMismatch)
                    {
                        PreLoadUtility.CheckVersionAndLoad(filePath, ScribeMetaHeaderUtility.ScribeHeaderMode.Map,
                            () => GameDataSaveLoader.LoadGame(body.FileName), skipOnMismatch: true);
                    }
                    else
                    {
                        GameDataSaveLoader.CheckVersionAndLoadGame(body.FileName);
                    }
                });

                return ApiResult.Ok();
            }
            catch (Exception ex)
            {
                return ApiResult.Fail($"Failed to load game: {ex.Message}");
            }
        }

        public ApiResult GameDevQuickStart()
        {
            try
            {
                LongEventHandler.QueueLongEvent(() =>
                {
                    Root_Play.SetupForQuickTestPlay();
                    PageUtility.InitGameStart();
                }, "GeneratingMap", true, GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap);
                return ApiResult.Ok();
            }
            catch (Exception ex) { return ApiResult.Fail(ex.Message); }
        }

        public ApiResult GameStart(NewGameStartRequestDto request)
        {
            try
            {
                LongEventHandler.QueueLongEvent(() =>
                {
                    GamePlayHelper.InitGameFromConfiguration(request);
                    PageUtility.InitGameStart();
                }, "GeneratingMap", true, GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap);
                return ApiResult.Ok();
            }
            catch (Exception ex) { return ApiResult.Fail(ex.Message); }
        }

        public ApiResult<GameSettingsDto> GetCurrentSettings()
        {
            return ApiResult<GameSettingsDto>.Ok(GamePlayHelper.GetCurrentSettings());
        }

        public ApiResult<bool> ToggleRunInBackground()
        {
            Prefs.RunInBackground = !Prefs.RunInBackground;
            Prefs.Save();
            return ApiResult<bool>.Ok(Prefs.RunInBackground);
        }

        public ApiResult<bool> GetRunInBackground()
        {
            return ApiResult<bool>.Ok(Prefs.RunInBackground);
        }
    }
}
