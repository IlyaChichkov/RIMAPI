using System.Threading.Tasks;
using RIMAPI.Core;
using RIMAPI.Models;

namespace RIMAPI.Services
{
    public interface IGameStateService
    {
        ApiResult<GameStateDto> GetGameState();
        ApiResult SetGameSpeed(int speed);
        Task<ApiResult<GameStepResultDto>> StepGame(GameStepRequestDto request);
        ApiResult GameSave(GameSaveRequestDto body);
        Task<ApiResult<GameSaveResultDto>> GameSaveAndWait(GameSaveRequestDto body);
        ApiResult GameLoad(GameLoadRequestDto body);
        Task<ApiResult<GameStateDto>> GameLoadAndWait(GameLoadRequestDto body);
        ApiResult GameDevQuickStart();
        Task<ApiResult<GameStateDto>> GameDevQuickStartAndWait();
        ApiResult GoToMainMenu();
        ApiResult QuitGame();
        ApiResult GameStart(NewGameStartRequestDto body);
        Task<ApiResult<GameStateDto>> GameStartAndWait(NewGameStartRequestDto body);
        ApiResult<GameSettingsDto> GetCurrentSettings();
        ApiResult<bool> ToggleRunInBackground();
        ApiResult<bool> GetRunInBackground();
    }
}
