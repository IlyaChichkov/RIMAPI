using System;
using System.Net;
using Newtonsoft.Json;
using RIMAPI.Http;

namespace RIMAPI.Core
{
    /// <summary>Stable machine-readable codes. Error messages are for people, not HTTP routing.</summary>
    public static class ApiErrorCodes
    {
        public const string ValidationError = "validation_error";
        public const string Unauthorized = "unauthorized";
        public const string Forbidden = "forbidden";
        public const string NotFound = "not_found";
        public const string Conflict = "conflict";
        public const string InternalError = "internal_error";
        public const string NotImplemented = "not_implemented";
        public const string RequestFailed = "request_failed";

        public static string FromStatus(HttpStatusCode status) => status switch
        {
            HttpStatusCode.BadRequest => ValidationError,
            HttpStatusCode.Unauthorized => Unauthorized,
            HttpStatusCode.Forbidden => Forbidden,
            HttpStatusCode.NotFound => NotFound,
            HttpStatusCode.Conflict => Conflict,
            HttpStatusCode.NotImplemented => NotImplemented,
            _ => (int)status >= 500 ? InternalError : RequestFailed,
        };

        internal static HttpStatusCode FromException(Exception error) => error switch
        {
            ParameterNotFoundException => HttpStatusCode.BadRequest,
            ParameterFormatException => HttpStatusCode.BadRequest,
            JsonReaderException => HttpStatusCode.BadRequest,
            JsonSerializationException => HttpStatusCode.BadRequest,
            _ => HttpStatusCode.InternalServerError,
        };
    }
}
