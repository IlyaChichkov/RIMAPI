using System.Collections.Generic;
using System.Linq;
using System.Net;
using RIMAPI.Core;
using RIMAPI.Models;
using Verse;

namespace RIMAPI.Services
{
    public class LetterService : ILetterService
    {
        private const string GameRequired = "A playing game is required.";

        private static bool IsPlaying => Current.ProgramState == ProgramState.Playing &&
            Current.Game != null && !LongEventHandler.AnyEventNowOrWaiting && Find.LetterStack != null;

        private static bool CanDismiss(Letter letter)
        {
            // Subclasses can attach decisions or custom behavior to dismissal.
            if (letter.GetType() != typeof(StandardLetter)) return false;
            var standard = (StandardLetter)letter;
            return standard.quest == null && !standard.TimeoutActive && standard.CanDismissWithRightClick &&
                Current.Game.PlayerHasControl && !Find.TickManager.ForcePaused;
        }

        public ApiResult<List<LetterDto>> GetLetters()
        {
            if (!IsPlaying)
                return ApiResult<List<LetterDto>>.Fail(GameRequired, HttpStatusCode.Conflict);

            var letters = Find.LetterStack.LettersListForReading.Select(letter => new LetterDto
            {
                LetterId = letter.ID,
                DefName = letter.def.defName,
                Label = letter.Label.Resolve(),
                Text = (letter as ChoiceLetter)?.Text.Resolve(),
                ArrivalTick = letter.arrivalTick,
                CanDismiss = CanDismiss(letter)
            }).ToList();
            return ApiResult<List<LetterDto>>.Ok(letters);
        }

        public ApiResult DismissLetter(int letterId)
        {
            if (!IsPlaying) return ApiResult.Fail(GameRequired, HttpStatusCode.Conflict);
            var stack = Find.LetterStack;
            var letter = stack.LettersListForReading.FirstOrDefault(l => l.ID == letterId);
            if (letter == null) return ApiResult.NotFound($"No pending letter with ID {letterId}.");
            if (!CanDismiss(letter))
                return ApiResult.Fail("This letter cannot be dismissed now.", HttpStatusCode.Conflict);

            stack.RemoveLetter(letter);
            return stack.LettersListForReading.Contains(letter)
                ? ApiResult.Fail("The letter is still pending.", HttpStatusCode.Conflict)
                : ApiResult.Ok();
        }
    }
}
