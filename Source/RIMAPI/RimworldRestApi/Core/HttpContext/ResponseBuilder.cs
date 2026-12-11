using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using RIMAPI.Http;

namespace RIMAPI.Core
{
    public class SnakeCaseContractResolver : DefaultContractResolver
    {
        protected override string ResolvePropertyName(string propertyName)
        {
            return ConvertToSnakeCase(propertyName);
        }

        private string ConvertToSnakeCase(string input)
        {
            if (string.IsNullOrEmpty(input))
                return input;

            var result = new StringBuilder();
            result.Append(char.ToLowerInvariant(input[0]));

            for (int i = 1; i < input.Length; i++)
            {
                if (char.IsUpper(input[i]))
                {
                    result.Append('_');
                    result.Append(char.ToLowerInvariant(input[i]));
                }
                else
                {
                    result.Append(input[i]);
                }
            }

            return result.ToString();
        }
    }

    // ApiResult classes for standardized responses
    public class ApiResult<T>
    {
        public bool Success { get; set; }
        [JsonIgnore]
        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.InternalServerError;
        private string _errorCode;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string ErrorCode
        {
            get => Success ? null : _errorCode ?? ApiErrorCodes.FromStatus(StatusCode);
            set => _errorCode = value;
        }
        public T Data { get; set; }
        public List<string> Errors { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        public static ApiResult<T> Ok(T data) =>
            new ApiResult<T> { Success = true, Data = data, StatusCode = HttpStatusCode.OK };

        public static ApiResult<T> Fail(string error) =>
            Fail(error, HttpStatusCode.InternalServerError);

        public static ApiResult<T> Fail(string error, HttpStatusCode statusCode, string errorCode = null) =>
            new ApiResult<T> { Success = false, StatusCode = statusCode, ErrorCode = errorCode, Errors = { error } };

        public static ApiResult<T> NotFound(string reason) => Fail(reason, HttpStatusCode.NotFound);

        /// <summary>Fail with an explicit HTTP 400 and validation_error code.</summary>
        public static ApiResult<T> ValidationFail(string reason) =>
            Fail($"Request validation failed: {reason}", HttpStatusCode.BadRequest);

        public static ApiResult<T> Partial(T data, IEnumerable<string> warnings) =>
            new ApiResult<T>
            {
                Success = true,
                StatusCode = HttpStatusCode.OK,
                Data = data,
                Warnings = warnings.ToList(),
            };
    }

    public class ApiResult
    {
        public bool Success { get; set; }
        [JsonIgnore]
        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.InternalServerError;
        private string _errorCode;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string ErrorCode
        {
            get => Success ? null : _errorCode ?? ApiErrorCodes.FromStatus(StatusCode);
            set => _errorCode = value;
        }
        public List<string> Errors { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        public static ApiResult Ok() => new ApiResult { Success = true, StatusCode = HttpStatusCode.OK };

        public static ApiResult Fail(string error) =>
            Fail(error, HttpStatusCode.InternalServerError);

        public static ApiResult Fail(string error, HttpStatusCode statusCode, string errorCode = null) =>
            new ApiResult { Success = false, StatusCode = statusCode, ErrorCode = errorCode, Errors = { error } };

        public static ApiResult NotFound(string reason) => Fail(reason, HttpStatusCode.NotFound);

        /// <summary>Fail with an explicit HTTP 400 and validation_error code.</summary>
        public static ApiResult ValidationFail(string reason) =>
            Fail($"Request validation failed: {reason}", HttpStatusCode.BadRequest);

        public static ApiResult Unimplemented() =>
            Fail("Not implemented", HttpStatusCode.NotImplemented);

        public static ApiResult Partial(IEnumerable<string> warnings) =>
            new ApiResult { Success = true, StatusCode = HttpStatusCode.OK, Warnings = warnings.ToList() };
    }

    public static class ResponseBuilder
    {
        private static readonly JsonSerializerSettings _jsonSettings = new JsonSerializerSettings
        {
            ContractResolver = new SnakeCaseContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.None,
        };

        // Legacy methods for backward compatibility
        public static async Task Success(RimApiResponse response, object data)
        {
            await WriteResponse(response, HttpStatusCode.OK, data);
        }

        public static async Task Error(
            RimApiResponse response,
            HttpStatusCode statusCode,
            string message
        )
        {
            LogApi.Warning($"API Error {statusCode}: {message}");
            await WriteResponse(response, statusCode, new { error = message });
        }

        // New methods with ApiResult
        public static async Task SendApiResult<T>(
            RimApiResponse response,
            ApiResult<T> result
        )
        {
            var statusCode = DetermineStatusCode(result);
            await WriteResponse(response, statusCode, result);
        }

        public static async Task SendApiResult(RimApiResponse response, ApiResult result)
        {
            var statusCode = DetermineStatusCode(result);
            await WriteResponse(response, statusCode, result);
        }

        // Preserve the existing overloads for extensions. Log polling uses this
        // overload so neither response payloads nor success traces feed the log.
        public static Task SendApiResult<T>(RimApiResponse response, ApiResult<T> result, bool logResponse) =>
            WriteResponse(response, DetermineStatusCode(result), result, logResponse);

        // Convenience methods for common scenarios
        public static async Task SendSuccess<T>(RimApiResponse response, T data)
        {
            await SendApiResult(response, ApiResult<T>.Ok(data));
        }

        public static async Task SendSuccess(RimApiResponse response)
        {
            await SendApiResult(response, ApiResult.Ok());
        }

        public static async Task SendError(
            RimApiResponse response,
            HttpStatusCode statusCode,
            string errorMessage
        )
        {
            var result = ApiResult.Fail(errorMessage, statusCode);
            await SendApiResult(response, result);
        }

        public static async Task SendValidationError(
            RimApiResponse response,
            IEnumerable<string> errors
        )
        {
            var result = new ApiResult
            {
                Success = false,
                StatusCode = HttpStatusCode.BadRequest,
                Errors = errors.ToList(),
            };
            await SendApiResult(response, result);
        }

        public static async Task SendPartialSuccess<T>(
            RimApiResponse response,
            T data,
            IEnumerable<string> warnings
        )
        {
            var result = ApiResult<T>.Partial(data, warnings);
            await SendApiResult(response, result);
        }

        private static HttpStatusCode DetermineStatusCode<T>(ApiResult<T> result) =>
            result.Success ? HttpStatusCode.OK : result.StatusCode;

        private static HttpStatusCode DetermineStatusCode(ApiResult result) =>
            result.Success ? HttpStatusCode.OK : result.StatusCode;

        private static async Task WriteResponse(
            RimApiResponse response,
            HttpStatusCode statusCode,
            object data,
            bool logResponse = true
        )
        {
            try
            {
                // Ensure the response status code is set correctly
                response.StatusCode = (int)statusCode;

                // Set Content-Type header for JSON responses
                response.ContentType = "application/json; charset=utf-8";

                // Serialize the data to a JSON string
                var json = JsonConvert.SerializeObject(data, _jsonSettings);

                // Log the response for debugging (truncate long responses)
                if (logResponse)
                {
                    var logJson = json.Length > 1000 ? json.Substring(0, 1000) + "..." : json;
                    LogApi.Message($"Response [{statusCode}]: {logJson}", LoggingLevels.DEBUG);
                }

                // Convert the JSON string to bytes
                var buffer = Encoding.UTF8.GetBytes(json);

                // Write the JSON data and finish the response
                await response.SendAsync(buffer);

                // Log success for debugging purposes
                if (logResponse) LogApi.Info($"Response sent - Status: {statusCode}, Length: {buffer.Length} bytes");
            }
            catch (Exception ex)
            {
                LogApi.Error($"Error writing response: {ex.Message}");
                try
                {
                    response.Abort();
                }
                catch
                {
                    // Ignore any errors on response abort
                }
            }
        }

        // Helper method for sending raw JSON (for SSE or special cases)
        public static async Task SendRawJson(
            RimApiResponse response,
            string json,
            HttpStatusCode statusCode = HttpStatusCode.OK
        )
        {
            try
            {
                response.StatusCode = (int)statusCode;
                response.ContentType = "application/json; charset=utf-8";

                var buffer = Encoding.UTF8.GetBytes(json);
                await response.SendAsync(buffer);
            }
            catch (Exception ex)
            {
                LogApi.Error($"Error sending raw JSON: {ex.Message}");
                try
                {
                    response.Abort();
                }
                catch { }
            }
        }

        // Helper method for sending plain text
        public static async Task SendPlainText(
            RimApiResponse response,
            string text,
            HttpStatusCode statusCode = HttpStatusCode.OK
        )
        {
            try
            {
                response.StatusCode = (int)statusCode;
                response.ContentType = "text/plain; charset=utf-8";

                var buffer = Encoding.UTF8.GetBytes(text);
                await response.SendAsync(buffer);
            }
            catch (Exception ex)
            {
                LogApi.Error($"Error sending plain text: {ex.Message}");
                try
                {
                    response.Abort();
                }
                catch { }
            }
        }
    }

    // Extension methods for easier response building in controllers
    public static class ResponseBuilderExtensions
    {
        public static async Task SendJsonResponse<T>(
            this RimApiContext context,
            ApiResult<T> result
        )
        {
            // Apply generic filtering if success and query parameters are present
            if (result.Success && result.Data != null && context.Request.QueryString.Count > 0)
            {
                // Cached ApiResult instances are shared by later requests. Keep the
                // filtered data and any filtering warnings local to this response.
                result = new ApiResult<T>
                {
                    Success = result.Success,
                    StatusCode = result.StatusCode,
                    Data = result.Data,
                    Errors = new List<string>(result.Errors),
                    Warnings = new List<string>(result.Warnings),
                    Timestamp = result.Timestamp,
                };
                try
                {
                    var filters = new NameValueCollection(context.Request.QueryString);
                    foreach (var parameter in context.ParsedQueryParameters) filters.Remove(parameter);
                    result.Data = (T)QueryFilter.ApplyToResult(result.Data, filters);
                }
                catch (Exception ex)
                {
                    LogApi.Warning($"Failed to apply query filters: {ex.Message}");
                    result.Warnings.Add($"Filtering failed: {ex.Message}");
                }
            }
            await ResponseBuilder.SendApiResult(context.Response, result);
        }

        public static async Task SendJsonResponse(
            this RimApiContext context,
            ApiResult result
        )
        {
            await ResponseBuilder.SendApiResult(context.Response, result);
        }

        public static async Task SendSuccess<T>(this RimApiContext context, T data)
        {
            await ResponseBuilder.SendSuccess(context.Response, data);
        }

        public static async Task SendSuccess(this RimApiContext context)
        {
            await ResponseBuilder.SendSuccess(context.Response);
        }

        public static async Task SendError(
            this RimApiContext context,
            HttpStatusCode statusCode,
            string errorMessage
        )
        {
            await ResponseBuilder.SendError(context.Response, statusCode, errorMessage);
        }

        public static async Task SendValidationError(
            this RimApiContext context,
            IEnumerable<string> errors
        )
        {
            await ResponseBuilder.SendValidationError(context.Response, errors);
        }

        public static async Task SendPartialSuccess<T>(
            this RimApiContext context,
            T data,
            IEnumerable<string> warnings
        )
        {
            await ResponseBuilder.SendPartialSuccess(context.Response, data, warnings);
        }
    }
}
