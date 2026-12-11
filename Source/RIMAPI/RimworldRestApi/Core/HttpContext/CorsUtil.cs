using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using RIMAPI.Http;

namespace RIMAPI.Core
{
    public static class CorsUtil
    {
        /// <summary>Null is unrestricted; an empty set permits no browser origins.</summary>
        public static ISet<string> ParseAllowedOrigins(string value)
        {
            var entries = (value ?? string.Empty).Split(
                new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (entries.Length == 1 && entries[0] == "*") return null;
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                if (!TryNormalizeOrigin(entry, out var origin))
                    throw new ArgumentException("Invalid browser origin. Use * alone or HTTP(S) origins without credentials, paths, query strings or fragments.");
                result.Add(origin);
            }
            return result;
        }

        public static bool IsOriginAllowed(RimApiRequest request, ISet<string> allowedOrigins)
        {
            var origin = request.Headers["Origin"];
            // Non-browser clients need no CORS permission. This setting is not authentication.
            return string.IsNullOrEmpty(origin) || allowedOrigins == null || allowedOrigins.Contains("*") ||
                (TryNormalizeOrigin(origin, out var normalized) && allowedOrigins.Contains(normalized));
        }

        private static bool TryNormalizeOrigin(string value, out string origin)
        {
            origin = null;
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo) ||
                uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                return false;
            origin = uri.GetLeftPart(UriPartial.Authority);
            return true;
        }

        public static void WriteCors(
            RimApiRequest req,
            RimApiResponse res,
            ISet<string> allowedOrigins = null
        )
        {
            res.Headers.Remove("Access-Control-Allow-Origin");
            res.Headers.Remove("Access-Control-Allow-Credentials");
            var vary = res.Headers["Vary"];
            if (string.IsNullOrEmpty(vary)) res.Headers.Set("Vary", "Origin");
            else if (!vary.Split(',').Any(v => v.Trim().Equals("Origin", StringComparison.OrdinalIgnoreCase)))
                res.Headers.Set("Vary", vary + ", Origin");
            if (!IsOriginAllowed(req, allowedOrigins)) return;

            var origin = req.Headers["Origin"];
            if (!string.IsNullOrEmpty(origin))
            {
                res.Headers.Set("Access-Control-Allow-Origin", origin);
                res.Headers.Set("Access-Control-Allow-Credentials", "true");
            }
            else if (allowedOrigins == null || allowedOrigins.Contains("*"))
                res.Headers.Set("Access-Control-Allow-Origin", "*");

            res.Headers.Set(
                "Access-Control-Allow-Methods",
                "GET, POST, PUT, PATCH, DELETE, OPTIONS"
            );
            res.Headers.Set(
                "Access-Control-Allow-Headers",
                "Content-Type, Accept, Authorization, ETag, If-None-Match"
            );
        }

        public static void WritePreflight(
            RimApiContext ctx,
            IEnumerable<string> methods = null,
            IEnumerable<string> extraHeaders = null
        )
            => WritePreflight(ctx, methods, extraHeaders, null);

        public static void WritePreflight(
            RimApiContext ctx,
            IEnumerable<string> methods,
            IEnumerable<string> extraHeaders,
            ISet<string> allowedOrigins
        )
        {
            LogApi.Info($"WritePreflight");
            var req = ctx.Request;
            var res = ctx.Response;
            WriteCors(req, res, allowedOrigins);
            if (!IsOriginAllowed(req, allowedOrigins))
            {
                res.StatusCode = (int)HttpStatusCode.Forbidden;
                res.Close();
                return;
            }

            res.Headers.Set(
                "Access-Control-Allow-Methods",
                methods != null
                    ? string.Join(", ", methods)
                    : "GET, POST, PUT, PATCH, DELETE, OPTIONS"
            );

            var requested = req.Headers["Access-Control-Request-Headers"];
            res.Headers.Set(
                "Access-Control-Allow-Headers",
                !string.IsNullOrEmpty(requested)
                    ? requested
                    : (
                        extraHeaders != null
                            ? string.Join(", ", extraHeaders)
                            : "Content-Type, Accept, Authorization, ETag, If-None-Match"
                    )
            );

            res.Headers.Set("Access-Control-Max-Age", "86400"); // Cache preflight for 24 hours
            res.StatusCode = (int)HttpStatusCode.NoContent; // 204 No Content
            res.StatusDescription = "No Content";
            res.Close();
        }
    }
}
