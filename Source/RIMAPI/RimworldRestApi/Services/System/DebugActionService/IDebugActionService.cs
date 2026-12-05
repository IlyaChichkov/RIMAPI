using RIMAPI.Core;
using RIMAPI.Models;

namespace RIMAPI.Services
{
    public interface IDebugActionService
    {
        ApiResult<DebugActionListDto> GetDebugActions(string filter);
        ApiResult<DebugActionDto> RunDebugAction(string id);
    }
}
