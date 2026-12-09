using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using RIMAPI.Models;

namespace RIMAPI.Core
{
    /// <summary>
    /// Tracks one requested game transition. Lifecycle notifications identify the
    /// initialized game; readiness is checked later on the main thread, after long events.
    /// </summary>
    internal sealed class GameCompletionWaiter
    {
        private readonly object _gate = new object();
        private readonly object _previousGame;
        private readonly TaskCompletionSource<ApiResult<GameStateDto>> _completion =
            new TaskCompletionSource<ApiResult<GameStateDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Timer _timeout;
        private object _expectedGame;
        private object _loadedGame;
        private object _initializedGame;
        private bool _started;

        public string Operation { get; }
        public string FileName { get; }
        public Task<ApiResult<GameStateDto>> Task => _completion.Task;

        public GameCompletionWaiter(string operation, string fileName, object previousGame, TimeSpan timeout)
        {
            Operation = operation;
            FileName = fileName;
            _previousGame = previousGame;
            _timeout = new Timer(_ => _completion.TrySetResult(ApiResult<GameStateDto>.Fail(
                $"Timed out after {timeout.TotalSeconds:0} s waiting for {Operation} to complete. " +
                "The operation is not cancelled and may still complete; do not blindly repeat it.",
                HttpStatusCode.GatewayTimeout, "operation_timeout")), null, timeout, Timeout.InfiniteTimeSpan);
            _ = _completion.Task.ContinueWith(_ => _timeout.Dispose(), TaskScheduler.Default);
        }

        public void MarkStarted()
        {
            lock (_gate) _started = true;
        }

        public void ExpectGame(object game)
        {
            lock (_gate) _expectedGame = game;
        }

        public void GameInitialized(object game, bool loaded)
        {
            lock (_gate)
            {
                if (!_started || game == null || ReferenceEquals(game, _previousGame)) return;
                if (loaded && Operation == "load") _loadedGame = game;
                else if (!loaded && Operation != "load" && ReferenceEquals(game, _expectedGame))
                    _initializedGame = game;
            }
        }

        public void LoadFinished(string fileName, object game, Exception error)
        {
            lock (_gate)
            {
                if (!_started || Operation != "load" || !string.Equals(FileName, fileName, StringComparison.Ordinal)) return;
                if (error != null) Fail(error.Message);
                else if (game != null && ReferenceEquals(game, _loadedGame)) _initializedGame = game;
                else Fail("the requested save did not initialize a game; see the game log");
            }
        }

        public void GameInitializationFailed(object game, Exception error)
        {
            lock (_gate)
            {
                if (Operation != "load" && ReferenceEquals(game, _expectedGame)) Fail(error.Message);
            }
        }

        public void Fail(string reason) =>
            _completion.TrySetResult(ApiResult<GameStateDto>.Fail($"Failed to complete {Operation}: {reason}"));

        public void CheckReady(object game, bool eventsPending, bool playing, int mapCount, Func<GameStateDto> getState)
        {
            lock (_gate)
            {
                if (_completion.Task.IsCompleted || !_started || eventsPending) return;
                if (_initializedGame == null || !ReferenceEquals(game, _initializedGame) ||
                    !playing || (Operation != "load" && mapCount == 0))
                {
                    Fail("initialization ended without the requested game becoming ready; see the game log");
                    return;
                }
                // Called only on the game thread after all initialization/finalization events.
                var state = getState();
                if (state.ProgramState != "Playing") Fail("the game state could not be read after initialization");
                else _completion.TrySetResult(ApiResult<GameStateDto>.Ok(state));
            }
        }
    }
}
