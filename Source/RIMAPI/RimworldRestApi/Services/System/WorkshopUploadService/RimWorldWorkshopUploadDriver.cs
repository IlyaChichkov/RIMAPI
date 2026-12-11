using System;
using System.Linq;
using System.Net;
using System.Reflection;
using HarmonyLib;
using RIMAPI.Core;
using Steamworks;
using Verse;
using Verse.Steam;

namespace RIMAPI.Services
{
    internal static class WorkshopUploadRuntime
    {
        internal static readonly RimWorldWorkshopUploadDriver Driver = new RimWorldWorkshopUploadDriver();
        internal static readonly WorkshopUploadService Service = new WorkshopUploadService(Driver);
    }

    /// <summary>Uses the game's own preparation, staging, metadata and Steam callback path.</summary>
    internal sealed class RimWorldWorkshopUploadDriver : IWorkshopUploadDriver
    {
        private ModMetaData mod;
        private ulong expectedId;
        private Action<WorkshopUploadCompletion> completed;

        public ApiResult Validate(string packageId, ulong publishedFileId)
        {
            var matches = ModLister.AllInstalledMods.Where(m =>
                string.Equals(m.PackageId, packageId, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0) return ApiResult.NotFound("Installed mod not found: " + packageId);
            if (matches.Count != 1) return ApiResult.Fail("The package_id is ambiguous.", HttpStatusCode.Conflict);
            var candidate = matches[0];
            if (candidate.Source != ContentSource.ModsFolder || candidate.Official)
                return ApiResult.Fail("Only local, non-official mods can be uploaded; Workshop subscriptions cannot be published.", HttpStatusCode.Forbidden);
            candidate.RootDir.Refresh();
            if (!candidate.RootDir.Exists)
                return ApiResult.NotFound("The local mod directory no longer exists.");
            if (candidate.GetPublishedFileId().m_PublishedFileId != publishedFileId)
                return ApiResult.Fail("published_file_id does not match the mod's existing PublishedFileId. New items are not created.", HttpStatusCode.Conflict, "workshop_item_mismatch");
            if (!SteamManager.Initialized || !SteamUser.BLoggedOn())
                return ApiResult.Fail("Steam must be initialized and online.", HttpStatusCode.ServiceUnavailable, "steam_unavailable");
            if (SteamUtils.GetAppID().m_AppId != 294100)
                return ApiResult.Fail("The Steam session is not running under the RimWorld App ID.", HttpStatusCode.ServiceUnavailable, "steam_unavailable");
            var hook = candidate.GetWorkshopItemHook();
            var authorField = AccessTools.Field(typeof(WorkshopItemHook), "steamAuthor");
            if (authorField != null && (CSteamID)authorField.GetValue(hook) == CSteamID.Nil)
                return ApiResult.Fail("Steam has not established ownership of this item. Retry validation after the native details query completes.", HttpStatusCode.ServiceUnavailable, "workshop_ownership_pending");
            if (!candidate.CanToUploadToWorkshop())
                return ApiResult.Fail("The game does not allow this Steam user to upload the selected mod.", HttpStatusCode.Forbidden);
            if (Workshop.CurStage != WorkshopInteractStage.None || LongEventHandler.AnyEventNowOrWaiting)
                return ApiResult.Fail("A native Workshop operation or long event is already in progress.", HttpStatusCode.Conflict);
            var submit = AccessTools.Method(typeof(Workshop), "OnItemSubmitted");
            var patches = submit == null ? null : Harmony.GetPatchInfo(submit);
            var upload = AccessTools.Method(typeof(Workshop), "Upload");
            var uploadPatches = upload == null ? null : Harmony.GetPatchInfo(upload);
            if (patches == null || !patches.Prefixes.Any(p => p.PatchMethod.DeclaringType == typeof(WorkshopUploadHooks))
                || uploadPatches == null || !uploadPatches.Prefixes.Any(p => p.PatchMethod.DeclaringType == typeof(WorkshopUploadSubmitHook)))
                return ApiResult.Fail("The native Workshop completion hook is unavailable.", HttpStatusCode.ServiceUnavailable, "workshop_hook_unavailable");
            return ApiResult.Ok();
        }

        public void Start(string packageId, ulong publishedFileId, Action<WorkshopUploadCompletion> onCompleted)
        {
            mod = ModLister.AllInstalledMods.Single(m => string.Equals(m.PackageId, packageId, StringComparison.OrdinalIgnoreCase));
            expectedId = publishedFileId;
            completed = onCompleted;
            // Later 1.7 builds bake asset packs and flatten links before submitting.
            // Older builds expose only Upload; use their native path rather than a copy.
            var method = AccessTools.Method(typeof(Workshop), "BakeAndUpload", new[] { typeof(ModMetaData) })
                ?? AccessTools.Method(typeof(Workshop), "Upload", new[] { typeof(WorkshopUploadable) });
            if (method == null)
            {
                FinishFailure("workshop_hook_unavailable", "The native Workshop uploader is unavailable.");
                return;
            }
            try { method.Invoke(null, new object[] { mod }); }
            catch (TargetInvocationException error) { throw error.InnerException ?? error; }
        }

        public WorkshopUploadProgress Poll()
        {
            if (completed == null) return null;
            if (Workshop.CurStage == WorkshopInteractStage.None)
            {
                if (!LongEventHandler.AnyEventNowOrWaiting)
                    FinishFailure("workshop_preparation_failed", "Native Workshop preparation ended without submission. Inspect game logs and dialogs.");
                return new WorkshopUploadProgress { Stage = "preparing" };
            }
            if (Workshop.CurStage != WorkshopInteractStage.SubmittingItem)
                return new WorkshopUploadProgress { Stage = "waiting_for_native_uploader" };

            var field = AccessTools.Field(typeof(Workshop), "curUpdateHandle")
                ?? throw new InvalidOperationException("Native Workshop update handle is unavailable.");
            var handle = (UGCUpdateHandle_t)field.GetValue(null);
            var stage = SteamUGC.GetItemUpdateProgress(handle, out ulong processed, out ulong total);
            return new WorkshopUploadProgress
            {
                Submitting = true, Stage = stage.ToString(), BytesProcessed = processed, BytesTotal = total,
            };
        }

        internal void OnSubmitted(WorkshopItemHook hook, SubmitItemUpdateResult_t result, bool ioFailure)
        {
            // The handle was submitted for expectedId. A later metadata edit must not
            // discard its callback or reattribute the operation to another item ID.
            if (completed == null || hook == null || !ReferenceEquals(hook, mod.GetWorkshopItemHook())) return;
            bool agreement = !ioFailure && result.m_bUserNeedsToAcceptWorkshopLegalAgreement;
            bool success = !ioFailure && result.m_eResult == EResult.k_EResultOK;
            var callback = completed;
            completed = null;
            mod = null;
            callback(new WorkshopUploadCompletion
            {
                Succeeded = success, OutcomeUnknown = ioFailure, NeedsWorkshopAgreement = agreement,
                SteamResult = result.m_eResult.ToString(),
                ErrorCode = ioFailure ? "steam_io_failure" : agreement ? "workshop_agreement_required" : success ? null : "steam_upload_failed",
                Error = ioFailure ? "Steam reported an I/O failure; the upload was not confirmed."
                    : agreement ? "Accept the Steam Workshop legal agreement in Steam before treating the publication as available."
                    : success ? null : "Steam rejected the upload: " + result.m_eResult,
            });
        }

        internal bool BeforeSubmit(WorkshopUploadable item)
        {
            if (completed == null || !ReferenceEquals(item, mod)) return true;
            if (item.GetPublishedFileId().m_PublishedFileId == expectedId
                && SteamManager.Initialized && SteamUser.BLoggedOn()
                && SteamUtils.GetAppID().m_AppId == 294100 && mod.CanToUploadToWorkshop()
                && Workshop.CurStage == WorkshopInteractStage.None) return true;

            // Recheck after asynchronous baking so a changed ID cannot create a new item.
            // Only clear staging owned by this mod; other native UI uploads are untouched.
            if (ReferenceEquals(AccessTools.Field(typeof(Workshop), "stagedMod")?.GetValue(null), mod))
                AccessTools.Method(typeof(Workshop), "ClearStaging")?.Invoke(null, null);
            FinishFailure("workshop_submission_rejected", "Steam availability, native uploader state or the mod's PublishedFileId changed during preparation.");
            return false;
        }

        private void FinishFailure(string code, string message)
        {
            var callback = completed;
            completed = null;
            mod = null;
            callback?.Invoke(new WorkshopUploadCompletion { ErrorCode = code, Error = message });
        }
    }

    [HarmonyPatch(typeof(Workshop), "OnItemSubmitted")]
    internal static class WorkshopUploadHooks
    {
        // Capture the result before the game's callback clears its hook/staging state.
        private static void Prefix(SubmitItemUpdateResult_t result, bool IOFailure, WorkshopItemHook ___uploadingHook)
        {
            WorkshopUploadRuntime.Driver.OnSubmitted(___uploadingHook, result, IOFailure);
        }
    }

    [HarmonyPatch(typeof(Workshop), "Upload")]
    internal static class WorkshopUploadSubmitHook
    {
        private static bool Prefix(WorkshopUploadable item) => WorkshopUploadRuntime.Driver.BeforeSubmit(item);
    }
}
