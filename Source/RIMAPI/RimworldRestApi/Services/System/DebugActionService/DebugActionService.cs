using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using LudeonTK;
using RIMAPI.Core;
using RIMAPI.Models;

namespace RIMAPI.Services
{
    public class DebugActionService : IDebugActionService
    {
        public ApiResult<DebugActionListDto> GetDebugActions(string filter)
        {
            try
            {
                var normalizedFilter = (filter ?? string.Empty).Trim();
                var actions = Discover()
                    .Where(action => normalizedFilter.Length == 0 || action.Matches(normalizedFilter))
                    .OrderBy(action => action.Dto.Category, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(action => action.Dto.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(action => action.Dto.Id, StringComparer.Ordinal)
                    .Select(action => action.Dto)
                    .ToList();

                return ApiResult<DebugActionListDto>.Ok(new DebugActionListDto
                {
                    Count = actions.Count,
                    Filter = normalizedFilter,
                    Actions = actions,
                });
            }
            catch (Exception ex)
            {
                return ApiResult<DebugActionListDto>.Fail($"Failed to list debug actions: {ex.Message}");
            }
        }

        public ApiResult<DebugActionDto> RunDebugAction(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return ApiResult<DebugActionDto>.ValidationFail("id is required");

            var action = Discover().FirstOrDefault(candidate => candidate.Dto.Id == id);
            if (action == null)
                return ApiResult<DebugActionDto>.NotFound($"Debug action not found: {id}");

            if (!action.Dto.IsRunnable)
                return ApiResult<DebugActionDto>.ValidationFail(
                    "only parameterless, non-generic static void actions that need no map or world target can be run");

            // The same check the debug menu makes before it offers an action: program state, map or world view,
            // and required DLC.
            if (!action.Attribute.IsAllowedInCurrentGameState)
                return ApiResult<DebugActionDto>.ValidationFail(
                    $"debug action is not allowed in the current game state (allowed: {action.Attribute.allowedGameStates}, " +
                    "or a DLC it needs is not active)");

            try
            {
                action.Method.Invoke(null, Array.Empty<object>());
                return ApiResult<DebugActionDto>.Ok(action.Dto);
            }
            catch (TargetInvocationException ex)
            {
                var cause = ex.InnerException ?? ex;
                LogApi.Error($"Debug action '{action.Dto.Signature}' failed: {cause}");
                return ApiResult<DebugActionDto>.Fail($"Debug action failed: {cause.Message}");
            }
            catch (Exception ex)
            {
                LogApi.Error($"Could not run debug action '{action.Dto.Signature}': {ex}");
                return ApiResult<DebugActionDto>.Fail($"Could not run debug action: {ex.Message}");
            }
        }

        // Scans every loaded assembly, not only mod assemblies, so actions declared by
        // libraries and by mods loaded through other means are listed too.
        private static IEnumerable<ActionInfo> Discover()
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.Where(type => type != null).ToArray();
                }
                catch
                {
                    continue;
                }

                foreach (var type in types)
                {
                    MethodInfo[] methods;
                    try
                    {
                        methods = type.GetMethods(flags);
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (var method in methods)
                    {
                        DebugActionAttribute attribute;
                        try
                        {
                            attribute = method.GetCustomAttribute<DebugActionAttribute>(false);
                        }
                        catch
                        {
                            continue;
                        }

                        if (attribute != null)
                            yield return ActionInfo.Create(method, attribute);
                    }
                }
            }
        }

        private sealed class ActionInfo
        {
            public DebugActionDto Dto { get; private set; }
            public MethodInfo Method { get; private set; }
            public DebugActionAttribute Attribute { get; private set; }

            public static ActionInfo Create(MethodInfo method, DebugActionAttribute attribute)
            {
                var assemblyName = method.Module.Assembly.GetName().Name;
                // Generic arity keeps Foo() and Foo<T>() apart.
                var arity = method.IsGenericMethodDefinition ? "`" + method.GetGenericArguments().Length : string.Empty;
                var signature = method.DeclaringType.FullName + "." + method.Name + arity + "(" +
                    string.Join(",", method.GetParameters().Select(parameter => parameter.ParameterType.FullName)) + ")";

                return new ActionInfo
                {
                    Method = method,
                    Attribute = attribute,
                    Dto = new DebugActionDto
                    {
                        Id = EncodeId(assemblyName + "|" + signature),
                        Name = attribute.name ?? method.Name,
                        Category = attribute.category ?? string.Empty,
                        Assembly = assemblyName,
                        DeclaringType = method.DeclaringType.FullName,
                        Signature = signature,
                        // Tools (ToolMap, ToolWorld, ...) run on a clicked cell, pawn or tile, which an HTTP call has not.
                        IsRunnable = method.IsStatic && method.GetParameters().Length == 0 &&
                            method.ReturnType == typeof(void) && !method.ContainsGenericParameters &&
                            attribute.actionType == DebugActionType.Action,
                    },
                };
            }

            public bool Matches(string filter)
            {
                return Contains(Dto.Name, filter) || Contains(Dto.Category, filter) ||
                    Contains(Dto.Assembly, filter) || Contains(Dto.DeclaringType, filter) ||
                    Contains(Dto.Signature, filter) || Contains(Dto.Id, filter);
            }

            private static bool Contains(string value, string filter)
            {
                return value != null && value.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            // URL-safe base64 of "assembly|signature": stable across restarts and usable in a query string.
            private static string EncodeId(string value)
            {
                return Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
                    .TrimEnd('=')
                    .Replace('+', '-')
                    .Replace('/', '_');
            }
        }
    }
}
