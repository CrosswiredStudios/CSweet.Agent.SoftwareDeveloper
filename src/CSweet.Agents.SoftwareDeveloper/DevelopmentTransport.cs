using System.Net;
using CSweet.Agent.SDK;

namespace CSweet.Agents.SoftwareDeveloper;

internal static class DevelopmentTransport
{
    private const string BusyInference = "The MCP service rejected the request: The inference queue is full or this work already has an active request.";

    internal static bool IsTransient(Exception error)
    {
        // Never reinterpret a grant rejection, failed checkpoint or invalid local data as transport loss.
        for (Exception? current = error; current is not null; current = current.InnerException)
            if (current is WorkspaceCheckpointException or UnauthorizedAccessException or InvalidDataException ||
                current is PlatformCapabilityException { Code: not PlatformCapabilityErrorCode.Unavailable })
                return false;
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is PlatformCapabilityException platform) return platform.Retryable == true;
            if ((current is InvalidOperationException || current is HttpRequestException
                { StatusCode: null or HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable }) &&
                current.Message.Equals(BusyInference, StringComparison.Ordinal)) return true;
            if (current is HttpRequestException http)
                return http.StatusCode == HttpStatusCode.InternalServerError &&
                    http.Message.Equals("The MCP service rejected the request: Internal Server Error", StringComparison.OrdinalIgnoreCase) ||
                    http.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or
                    HttpStatusCode.GatewayTimeout or HttpStatusCode.RequestTimeout ||
                    http.StatusCode is null && (http.InnerException is IOException ||
                        http.Message.Contains("connection", StringComparison.OrdinalIgnoreCase) ||
                        http.Message.Contains("copying content to a stream", StringComparison.OrdinalIgnoreCase) ||
                        http.Message.Contains("response ended prematurely", StringComparison.OrdinalIgnoreCase));
            // MCP hides the HTTP status inside its typed transport exception on non-success responses.
            if (current is InvalidOperationException && new[] { "The MCP service rejected the request: Internal Server Error",
                    "The MCP service rejected the request: Bad Gateway",
                    "The MCP service rejected the request: Service Unavailable",
                    "The MCP service rejected the request: Gateway Timeout" }
                .Any(message => current.Message.Equals(message, StringComparison.OrdinalIgnoreCase))) return true;
            if (current is IOException or TimeoutException) return true;
        }
        return false;
    }
}
