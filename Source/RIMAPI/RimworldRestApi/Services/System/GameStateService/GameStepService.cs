using System;
using System.Diagnostics;
using System.Net;
using System.Threading.Tasks;
using RIMAPI.Core;
using RIMAPI.Models;

namespace RIMAPI.Services
{
    internal interface IGameStepDriver
    {
        object Game { get; }
        int Tick { get; }
        bool IsPaused { get; }
        string UnavailableReason { get; }
        void TickOnce();
        void Pause();
    }

    // All methods run on the game thread. The HTTP continuation only sends the DTO.
    internal sealed class GameStepService
    {
        internal const int MaximumTicks = 60000;
        private readonly IGameStepDriver _driver;
        private readonly TimeSpan _timeout;
        private readonly Stopwatch _elapsed = new Stopwatch();
        private TaskCompletionSource<ApiResult<GameStepResultDto>> _pending;
        private object _game;
        private int _startTick, _lastTick, _requested;

        public bool IsStepping => _pending != null;

        public GameStepService(IGameStepDriver driver, TimeSpan? timeout = null)
        {
            _driver = driver;
            _timeout = timeout ?? TimeSpan.FromSeconds(120);
        }

        public Task<ApiResult<GameStepResultDto>> Step(GameStepRequestDto request)
        {
            if (request?.Ticks == null || request.Ticks < 1 || request.Ticks > MaximumTicks)
                return Task.FromResult(ApiResult<GameStepResultDto>.ValidationFail(
                    $"ticks is required and must be between 1 and {MaximumTicks}."));
            if (IsStepping) return Conflict("Another time step is in progress.");
            var reason = _driver.UnavailableReason;
            if (reason != null) return Conflict(reason);
            if (!_driver.IsPaused) return Conflict("Pause the game before stepping time (speed=0).");
            if (_driver.Tick > int.MaxValue - request.Ticks.Value)
                return Task.FromResult(ApiResult<GameStepResultDto>.ValidationFail("The requested step would overflow the game tick counter."));

            _game = _driver.Game;
            _startTick = _lastTick = _driver.Tick;
            _requested = request.Ticks.Value;
            _elapsed.Restart();
            _pending = new TaskCompletionSource<ApiResult<GameStepResultDto>>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            return _pending.Task;
        }

        private static Task<ApiResult<GameStepResultDto>> Conflict(string reason) =>
            Task.FromResult(ApiResult<GameStepResultDto>.Fail(reason, HttpStatusCode.Conflict));

        public void ProcessPending()
        {
            if (!IsStepping) return;
            var frame = Stopwatch.StartNew();
            try
            {
                // Bound work by both elapsed time and tick count to keep HTTP/UI responsive.
                for (int count = 0; count < 100 && (count == 0 || frame.ElapsedMilliseconds < 5); count++)
                {
                    if (!ReferenceEquals(_driver.Game, _game))
                    {
                        Finish("The active game changed during the step.", HttpStatusCode.Conflict);
                        return;
                    }
                    var reason = _driver.UnavailableReason;
                    if (reason != null || !_driver.IsPaused || _driver.Tick != _lastTick)
                    {
                        Finish(reason ?? "Game speed or tick counter changed during the step.", HttpStatusCode.Conflict);
                        return;
                    }
                    if (_elapsed.Elapsed >= _timeout)
                    {
                        Finish("Time stepping timed out and was stopped. Inspect data.ticks_advanced before retrying.",
                            HttpStatusCode.GatewayTimeout, "operation_timeout");
                        return;
                    }

                    int before = _lastTick;
                    _driver.TickOnce();
                    if (!ReferenceEquals(_driver.Game, _game))
                    {
                        Finish("The active game changed during a tick.", HttpStatusCode.Conflict);
                        return;
                    }
                    _lastTick = _driver.Tick;
                    if (_lastTick != before + 1)
                    {
                        Finish("The game did not advance by exactly one tick; time stepping was stopped.");
                        return;
                    }
                    if (_lastTick - _startTick == _requested)
                    {
                        // Inspect the postcondition too: the final tick can open a dialog,
                        // queue a transition, or change speed through a mod hook.
                        if (!ReferenceEquals(_driver.Game, _game) || _driver.UnavailableReason != null || !_driver.IsPaused)
                            Finish("The game state changed during the final tick.", HttpStatusCode.Conflict);
                        else Finish();
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                if (ReferenceEquals(_driver.Game, _game)) _lastTick = _driver.Tick;
                Finish($"Time stepping failed: {ex.Message}");
            }
        }

        public void Cancel() => Finish("Time stepping stopped because the API server is shutting down.", HttpStatusCode.Conflict);

        private void Finish(string error = null, HttpStatusCode status = HttpStatusCode.InternalServerError, string code = null)
        {
            var pending = _pending;
            if (pending == null) return;
            // Never pause a replacement game. Preserve the explicit pause on our game.
            bool sameGame = ReferenceEquals(_driver.Game, _game);
            bool paused = false;
            try
            {
                if (sameGame)
                {
                    _driver.Pause();
                    paused = _driver.IsPaused;
                }
            }
            catch (Exception ex)
            {
                error = $"Could not preserve the pause after stepping: {ex.Message}";
                status = HttpStatusCode.InternalServerError;
                code = null;
            }
            if (error == null && !paused)
            {
                error = "The game could not remain paused after stepping.";
                status = HttpStatusCode.Conflict;
            }
            var result = error == null ? ApiResult<GameStepResultDto>.Ok(null) :
                ApiResult<GameStepResultDto>.Fail(error, status, code);
            result.Data = new GameStepResultDto
            {
                StartTick = _startTick,
                EndTick = _lastTick,
                TicksAdvanced = _lastTick - _startTick,
                IsPaused = paused,
            };
            _pending = null;
            _game = null;
            _elapsed.Stop();
            pending.TrySetResult(result);
        }
    }
}
