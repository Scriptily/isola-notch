using System.Net.Http;
using System.Net.Sockets;

namespace Isola.Services;

/// <summary>
/// What went wrong on the way to a service, for the person looking: offline, the weather tab said "No such host is
/// known. (geocoding-api.open-meteo.com:443)". The log keeps the real words.
/// </summary>
public static class NetError
{
    public static string InWords(Exception ex, string who)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is SocketException { SocketErrorCode: SocketError.ConnectionRefused }) return $"{who} refused the connection. Is it running?";
            if (e is HttpRequestException { StatusCode: { } code }) return $"{who} had a problem ({(int)code})";
            if (e is OperationCanceledException or TimeoutException or SocketException { SocketErrorCode: SocketError.TimedOut }) return $"{who} took too long to answer";
            if (e is SocketException or HttpRequestException { InnerException: null }) return $"Couldn't reach {who}. Check your connection";
        }
        return ex is HttpRequestException or IOException ? $"Couldn't reach {who}. Check your connection" : $"{who} sent something Isola couldn't read";
    }
}
