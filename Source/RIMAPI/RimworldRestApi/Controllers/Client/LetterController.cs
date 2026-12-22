using System.Collections.Generic;
using System.Threading.Tasks;
using RIMAPI.Core;
using RIMAPI.Http;
using RIMAPI.Models;
using RIMAPI.Services;

namespace RIMAPI.Controllers
{
    public class LetterController
    {
        private readonly ILetterService _letterService;

        public LetterController(ILetterService letterService)
        {
            _letterService = letterService;
        }

        [Get("/api/v1/ui/letters")]
        [EndpointMetadata("Read pending letters without opening or dismissing them.",
            Notes = "Returns the current game's letters in stack order. No parameters. " +
                "An empty stack returns an empty list. Returns 409 outside a playing game or while loading.")]
        [ResponseExample(typeof(List<LetterDto>))]
        public async Task GetLetters(RimApiContext context)
        {
            var result = _letterService.GetLetters();
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/ui/letter/dismiss")]
        [EndpointMetadata("Dismiss one standard notification by letter_id.",
            Notes = "Pass an integer letter_id from GET /api/v1/ui/letters. Only dismissible, untimed standard letters " +
                "without a quest are eligible. Success confirms removal from the pending stack. No quest decision or time change. " +
                "400 for missing or invalid letter_id, 404 for a missing letter, 409 if the game or letter disallows dismissal.")]
        public async Task DismissLetter(RimApiContext context)
        {
            var letterId = RequestParser.GetIntParameter(context, "letter_id");
            var result = _letterService.DismissLetter(letterId);
            await context.SendJsonResponse(result);
        }
    }
}
