using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using RIMAPI.Http;

namespace RIMAPI.Core
{
    public class Router
    {
        private readonly List<Route> _routes;
        private readonly HashSet<string> _allowedOrigins;

        // Store route parameters per request
        private readonly Dictionary<
            RimApiContext,
            Dictionary<string, string>
        > _routeParameters;

        public Router() : this(null) { }

        public Router(ISet<string> allowedOrigins)
        {
            _routes = new List<Route>();
            _allowedOrigins = allowedOrigins == null
                ? null
                : new HashSet<string>(allowedOrigins, StringComparer.OrdinalIgnoreCase);
            _routeParameters = new Dictionary<RimApiContext, Dictionary<string, string>>();
        }

        public void AddRoute(string method, string path, Func<RimApiContext, Task> handler)
        {
            _routes.Add(new Route(method, path, handler));
            LogApi.Message($"Add route: {path}", LoggingLevels.DEBUG);
        }

        public void ClearRoutes()
        {
            _routes.Clear();
            LogApi.Message("All routes cleared");
        }

        public IEnumerable<(string Method, string Path)> GetRegisteredRoutes()
        {
            return _routes.Select(r => (r.Method, r.PathPattern));
        }

        public async Task RouteRequest(RimApiContext context)
        {
            var request = context.Request;
            var response = context.Response;

            var path = NormalizePath(request.Url.AbsolutePath);
            var method = request.HttpMethod?.ToUpperInvariant() ?? "GET";

            // Polling the log history must not itself generate a new log entry.
            if (!IsLogRead(method, path)) LogApi.Info($"Routing {method} {path}");

            CorsUtil.WriteCors(request, response, _allowedOrigins);
            if (!CorsUtil.IsOriginAllowed(request, _allowedOrigins))
            {
                await ResponseBuilder.SendError(response, HttpStatusCode.Forbidden, "Browser origin is not allowed.");
                return;
            }

            // Handle CORS preflight request (OPTIONS)
            if (method == "OPTIONS")
            {
                CorsUtil.WritePreflight(context, null, null, _allowedOrigins);
                return;
            }

            // 1) HEAD -> treat as GET but don't send a body
            var matchMethod = method == "HEAD" ? "GET" : method;

            // Try to find matching route
            var routeMatch = FindMatchingRoute(matchMethod, path);

            if (routeMatch != null)
            {
                await ExecuteRouteHandler(routeMatch, context);
                return;
            }

            // No route found
            await HandleNoRouteFound(context, method, path); // Fixed: added await
        }

        private RouteMatch FindMatchingRoute(string method, string path)
        {
            foreach (var route in _routes)
            {
                if (route.Method != method)
                    continue;

                var match = route.Pattern.Match(path);
                if (match.Success)
                {
                    // Extract route parameters
                    var parameters = new Dictionary<string, string>();
                    foreach (var groupName in route.Pattern.GetGroupNames())
                    {
                        if (groupName.StartsWith("param_") && match.Groups[groupName].Success)
                        {
                            var paramName = groupName.Substring(6); // Remove "param_" prefix
                            parameters[paramName] = match.Groups[groupName].Value;
                        }
                    }

                    return new RouteMatch(route, parameters);
                }
            }

            return null;
        }

        /// <summary>
        /// Detects if an exception was caused by the client closing the connection.
        /// </summary>
        private bool IsClientDisconnect(Exception ex)
        {
            if (ex == null) return false;

            // Common exceptions when client kills connection
            if (ex is ObjectDisposedException) return true;
            if (ex is System.Net.Sockets.SocketException || ex is OperationCanceledException) return true;

            // IO Exceptions often happen during stream writing
            if (ex is System.IO.IOException) return true;

            // Check inner exceptions recursively
            return IsClientDisconnect(ex.InnerException);
        }

        private async Task ExecuteRouteHandler(RouteMatch routeMatch, RimApiContext context)
        {
            var route = routeMatch.Route;
            if (!IsLogRead(route.Method, route.PathPattern)) LogApi.Info($"Route matched: {route.Method} {route.PathPattern}");

            try
            {
                // Store route parameters for this request
                lock (_routeParameters)
                {
                    _routeParameters[context] = routeMatch.Parameters;
                }

                await route.Handler(context);
            }
            catch (Exception ex)
            {
                // 1. Check for normal client disconnections (don't log as Error)
                if (IsClientDisconnect(ex))
                {
                    LogApi.Info($"Client disconnected from {route.PathPattern}");
                    return; // Stop here, don't try to write to a closed stream
                }

                // 2. Log the actual error
                LogApi.Error($"Error in route handler {route.Method} {route.PathPattern}: {ex}");

                // 3. SAFE ERROR RESPONDING
                // If this is an SSE stream, headers are already sent. 
                // Writing JSON now will throw "Cannot be changed after headers are sent".
                bool isSse = context.Response.ContentType == "text/event-stream";

                if (isSse)
                {
                    LogApi.Warning("Skipping 500 Error Response because SSE stream is active.");
                    return;
                }

                try
                {
                    // Only try to send JSON error if we haven't started responding yet
                    CorsUtil.WriteCors(context.Request, context.Response, _allowedOrigins);
                    await ResponseBuilder.SendError(
                        context.Response,
                        ApiErrorCodes.FromException(ex),
                        $"Handler error: {ex.Message}"
                    );
                }
                catch (Exception writeEx)
                {
                    // If writing the error fails (e.g. headers sent), just log warning and stop.
                    LogApi.Warning($"Could not send error response: {writeEx.Message}");
                }
            }
            finally
            {
                // Clean up route parameters
                lock (_routeParameters)
                {
                    _routeParameters.Remove(context);
                }
            }
        }

        private async Task HandleNoRouteFound(
            RimApiContext context,
            string method,
            string path
        )
        {
            LogApi.Warning($"No route found for {method} {path}");

            // Log available routes for debugging
            var availableRoutes = _routes
                .Where(r => r.Method == method)
                .Select(r => r.PathPattern)
                .ToHashSet();

            if (availableRoutes.Any())
            {
                LogApi.Info($"Available {method} routes: {string.Join(", ", availableRoutes)}");
            }

            CorsUtil.WriteCors(context.Request, context.Response, _allowedOrigins);
            await ResponseBuilder.SendError(
                context.Response,
                HttpStatusCode.NotFound,
                $"Endpoint not found: {method} {path}"
            );
        }

        private static bool IsLogRead(string method, string path) =>
            (method == "GET" || method == "HEAD") && string.Equals(path, "/api/v1/dev/logs", StringComparison.OrdinalIgnoreCase);

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return "/";

            // Trim trailing slash except for root path
            if (path.Length > 1 && path.EndsWith("/"))
                path = path.TrimEnd('/');

            return path;
        }

        // Get route parameters from context
        public Dictionary<string, string> GetRouteParameters(RimApiContext context)
        {
            lock (_routeParameters)
            {
                return _routeParameters.TryGetValue(context, out var parameters)
                    ? parameters
                    : new Dictionary<string, string>();
            }
        }

        // Get specific route parameter
        public string GetRouteParameter(RimApiContext context, string paramName)
        {
            var parameters = GetRouteParameters(context);
            return parameters.TryGetValue(paramName, out var value) ? value : null;
        }

        private class Route
        {
            public string Method { get; }
            public Regex Pattern { get; }
            public string PathPattern { get; }
            public Func<RimApiContext, Task> Handler { get; }

            public Route(string method, string path, Func<RimApiContext, Task> handler)
            {
                Method = method;
                PathPattern = path;
                Handler = handler;

                // Escape only literal spans. Regex.Escape does not escape '}' or
                // ':', so replacing those escape sequences broke both templates.
                var regexPattern = new StringBuilder("^");
                int offset = 0;
                foreach (Match parameter in Regex.Matches(path,
                    @"\{([A-Za-z_][A-Za-z0-9_]*)\}|(?<=/):([A-Za-z_][A-Za-z0-9_]*)"))
                {
                    regexPattern.Append(Regex.Escape(path.Substring(offset, parameter.Index - offset)));
                    var name = parameter.Groups[1].Success ? parameter.Groups[1].Value : parameter.Groups[2].Value;
                    regexPattern.Append("(?<param_").Append(name).Append(">[^/]+)");
                    offset = parameter.Index + parameter.Length;
                }
                regexPattern.Append(Regex.Escape(path.Substring(offset))).Append('$');

                Pattern = new Regex(regexPattern.ToString(),
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
            }
        }

        private class RouteMatch
        {
            public Route Route { get; }
            public Dictionary<string, string> Parameters { get; }

            public RouteMatch(Route route, Dictionary<string, string> parameters)
            {
                Route = route;
                Parameters = parameters;
            }
        }
    }

    // Extension methods for easier route parameter access
    public static class RouterExtensions
    {
        public static Dictionary<string, string> GetRouteParams(
            this RimApiContext context,
            Router router
        )
        {
            return router.GetRouteParameters(context);
        }

        public static string GetRouteParam(
            this RimApiContext context,
            Router router,
            string paramName
        )
        {
            return router.GetRouteParameter(context, paramName);
        }

        public static string GetRouteParam(
            this RimApiContext context,
            Router router,
            string paramName,
            string defaultValue
        )
        {
            return router.GetRouteParameter(context, paramName) ?? defaultValue;
        }

        public static int GetRouteParamInt(
            this RimApiContext context,
            Router router,
            string paramName,
            int defaultValue = 0
        )
        {
            var value = router.GetRouteParameter(context, paramName);
            return int.TryParse(value, out int result) ? result : defaultValue;
        }

        public static bool GetRouteParamBool(
            this RimApiContext context,
            Router router,
            string paramName,
            bool defaultValue = false
        )
        {
            var value = router.GetRouteParameter(context, paramName);
            return bool.TryParse(value, out bool result) ? result : defaultValue;
        }
    }
}
