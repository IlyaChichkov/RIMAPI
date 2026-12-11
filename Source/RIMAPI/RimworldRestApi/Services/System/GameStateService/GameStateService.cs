using System;
using System.IO;
using System.Net;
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
        private static readonly TimeSpan GameCompletionTimeout = TimeSpan.FromSeconds(300);
        private static volatile GameCompletionWaiter _pendingCompletion;
        private static readonly GameStepService TimeStepper = new GameStepService(new RimWorldGameStepDriver());

        private static bool IsWaiting => _pendingCompletion != null && !_pendingCompletion.Task.IsCompleted;

        private static GameCompletionWaiter BeginWait(string operation, string fileName = null)
        {
            if (IsWaiting || TimeStepper.IsStepping) return null;
            return _pendingCompletion = new GameCompletionWaiter(operation, fileName, Current.Game, GameCompletionTimeout);
        }

        private static ApiResult TransitionConflict() => ApiResult.Fail(
            "Another start/load or time-step request is in progress. Wait for its result before changing games.",
            HttpStatusCode.Conflict);

        private static ApiResult<GameStateDto> TypedFailure(ApiResult result) =>
            ApiResult<GameStateDto>.Fail(result.Errors[0], result.StatusCode, result.ErrorCode);

        // Lifecycle hooks may run inside the game's loading worker. They only record
        // identity/completion; all readiness and game-state reads happen on the main thread.
        internal static void NotifyGameInitialized(Game game, bool loaded) =>
            _pendingCompletion?.GameInitialized(game, loaded);

        internal static void NotifyGameInitializationFailed(Game game, Exception error) =>
            _pendingCompletion?.GameInitializationFailed(game, error);

        internal static void NotifyLoadFinished(string fileName, Exception error) =>
            _pendingCompletion?.LoadFinished(fileName, Current.Game, error);

        public static void ProcessPendingCompletion()
        {
            TimeStepper.ProcessPending();
            var pending = _pendingCompletion;
            if (pending == null) return;
            if (pending.Task.IsCompleted)
            {
                _pendingCompletion = null;
                return;
            }
            // Do not inspect objects while an asynchronous long event is mutating them.
            if (LongEventHandler.AnyEventNowOrWaiting) return;
            try
            {
                pending.CheckReady(Current.Game, false, Current.ProgramState == ProgramState.Playing,
                    Find.Maps?.Count ?? 0, GamePlayHelper.GetGameStateDto);
            }
            catch (Exception ex) { pending.Fail(ex.Message); }
        }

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

        public Task<ApiResult<GameStepResultDto>> StepGame(GameStepRequestDto request)
        {
            if (IsWaiting)
                return Task.FromResult(ApiResult<GameStepResultDto>.Fail(
                    "A start/load request is waiting for completion.", HttpStatusCode.Conflict));
            return TimeStepper.Step(request);
        }

        internal static void CancelPendingStep() => TimeStepper.Cancel();

        public ApiResult SetGameSpeed(int speed)
        {
            if (TimeStepper.IsStepping) return TransitionConflict();
            if (speed < 0 || speed > 4)
                return ApiResult.ValidationFail("speed must be a defined time speed (0..4).");
            if (Current.Game == null || Current.ProgramState != ProgramState.Playing)
                return ApiResult.Fail("Changing speed requires an active Playing game.", HttpStatusCode.Conflict);
            if (!Current.Game.PlayerHasControl)
                return ApiResult.Fail("Wait for the game to hand control to the player before changing speed.", HttpStatusCode.Conflict);
            try
            {
                Find.TickManager.CurTimeSpeed = (TimeSpeed)speed;
                if (Find.TickManager.CurTimeSpeed != (TimeSpeed)speed)
                    return ApiResult.Fail("The game rejected the requested time speed.", HttpStatusCode.Conflict);
                return ApiResult.Ok();
            }
            catch (Exception ex)
            {
                return ApiResult.Fail($"Failed to set game speed: {ex.Message}");
            }
        }

        public ApiResult GoToMainMenu()
        {
            if (TimeStepper.IsStepping) return TransitionConflict();
            LongEventHandler.ExecuteWhenFinished(() => GenScene.GoToMainMenu());
            return ApiResult.Ok();
        }

        public ApiResult QuitGame()
        {
            if (TimeStepper.IsStepping) return TransitionConflict();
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
                    // A labelled synchronous event waits for its progress UI to render.
                    // Keep confirmed saves on the game thread without that display gate.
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
                    }, null, false, null);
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
            if (TimeStepper.IsStepping) return TransitionConflict();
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
            if (IsWaiting || TimeStepper.IsStepping) return TransitionConflict();
            try
            {
                var invalid = ValidateLoad(body);
                if (invalid != null) return invalid;
                QueueLoad(body, null);
                return ApiResult.Ok();
            }
            catch (Exception ex)
            {
                return ApiResult.Fail($"Failed to load game: {ex.Message}");
            }
        }

        public Task<ApiResult<GameStateDto>> GameLoadAndWait(GameLoadRequestDto body)
        {
            try
            {
                var invalid = ValidateLoad(body);
                if (invalid != null) return Task.FromResult(TypedFailure(invalid));
                var pending = BeginWait("load", body.FileName);
                if (pending == null) return Task.FromResult(TypedFailure(TransitionConflict()));
                try { QueueLoad(body, pending); }
                catch (Exception ex) { pending.Fail(ex.Message); }
                return pending.Task;
            }
            catch (Exception ex)
            {
                return Task.FromResult(ApiResult<GameStateDto>.Fail($"Failed to load game: {ex.Message}"));
            }
        }

        private static ApiResult ValidateLoad(GameLoadRequestDto body)
        {
            if (body == null || string.IsNullOrWhiteSpace(body.FileName))
                return ApiResult.ValidationFail("file_name is required");
            return File.Exists(GenFilePaths.FilePathForSavedGame(body.FileName)) ? null :
                ApiResult.NotFound($"Save file not found: {body.FileName}.rws");
        }

        private static void QueueLoad(GameLoadRequestDto body, GameCompletionWaiter pending)
        {
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                try
                {
                    Action load = () =>
                    {
                        pending?.MarkStarted();
                        GameDataSaveLoader.LoadGame(body.FileName);
                    };
                    if (body.CheckVersion)
                        PreLoadUtility.CheckVersionAndLoad(GenFilePaths.FilePathForSavedGame(body.FileName),
                            ScribeMetaHeaderUtility.ScribeHeaderMode.Map, load, skipOnMismatch: body.SkipModMismatch);
                    else load();
                }
                catch (Exception ex)
                {
                    if (pending == null) throw;
                    pending?.Fail(ex.Message);
                    LogApi.Error($"Failed to load game: {ex}");
                }
            });
        }

        public ApiResult GameDevQuickStart()
        {
            if (IsWaiting || TimeStepper.IsStepping) return TransitionConflict();
            try
            {
                QueueStart(Root_Play.SetupForQuickTestPlay, null);
                return ApiResult.Ok();
            }
            catch (Exception ex) { return ApiResult.Fail(ex.Message); }
        }

        public ApiResult GameStart(NewGameStartRequestDto request)
        {
            if (IsWaiting || TimeStepper.IsStepping) return TransitionConflict();
            try
            {
                QueueStart(() => GamePlayHelper.InitGameFromConfiguration(request), null);
                return ApiResult.Ok();
            }
            catch (Exception ex) { return ApiResult.Fail(ex.Message); }
        }

        public Task<ApiResult<GameStateDto>> GameDevQuickStartAndWait() =>
            StartAndWait("devquick", Root_Play.SetupForQuickTestPlay);

        public Task<ApiResult<GameStateDto>> GameStartAndWait(NewGameStartRequestDto request)
        {
            if (request == null) return Task.FromResult(ApiResult<GameStateDto>.ValidationFail("request body is required"));
            return StartAndWait("start", () => GamePlayHelper.InitGameFromConfiguration(request));
        }

        private static Task<ApiResult<GameStateDto>> StartAndWait(string operation, Action initialize)
        {
            var pending = BeginWait(operation);
            if (pending == null) return Task.FromResult(TypedFailure(TransitionConflict()));
            try { QueueStart(initialize, pending); }
            catch (Exception ex) { pending.Fail(ex.Message); }
            return pending.Task;
        }

        private static void QueueStart(Action initialize, GameCompletionWaiter pending)
        {
            LongEventHandler.QueueLongEvent(() =>
            {
                pending?.MarkStarted();
                initialize();
                pending?.ExpectGame(Current.Game);
                PageUtility.InitGameStart();
            }, "GeneratingMap", true, ex =>
            {
                pending?.Fail(ex.Message);
                GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap(ex);
            });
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
