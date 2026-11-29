using System.Net;
using System.Net.Sockets;

namespace SorteFederation.Builders.Services;

/// <summary>Connects public HTTPS integrations to a validated IP address to prevent DNS rebinding SSRF.</summary>
public static class PublicOutboundSockets
{
    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        IPAddress[] addresses = IPAddress.TryParse(endpoint.Host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(endpoint.Host, token);
        var publicAddresses = addresses.Where(IsPublicAddress).ToArray();
        if (publicAddresses.Length == 0)
            throw new HttpRequestException("The outbound host did not resolve to a public IP address.");

        Exception? lastError = null;
        foreach (var address in publicAddresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, endpoint.Port), token);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                socket.Dispose();
                throw;
            }
            catch (SocketException exception)
            {
                lastError = exception;
                socket.Dispose();
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw new HttpRequestException("Could not connect to any validated public address for the outbound host.", lastError);
    }

    public static async Task<bool> HasPublicAddressAsync(string host, CancellationToken token)
    {
        try
        {
            IPAddress[] addresses = IPAddress.TryParse(host, out var literal)
                ? [literal]
                : await Dns.GetHostAddressesAsync(host, token);
            return addresses.Any(IsPublicAddress);
        }
        catch (SocketException)
        {
            return false;
        }
    }

    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) ||
            address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.IPv6None) ||
            address.Equals(IPAddress.IPv6Loopback)) return false;

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var first = bytes[0];
            var second = bytes[1];
            return first != 0 && first != 10 && first != 127 && first < 224 &&
                !(first == 100 && second is >= 64 and <= 127) &&
                !(first == 169 && second == 254) &&
                !(first == 172 && second is >= 16 and <= 31) &&
                !(first == 192 && second == 0 && (bytes[2] is 0 or 1 or 2)) &&
                !(first == 192 && second == 88 && bytes[2] == 99) &&
                !(first == 192 && second == 168) &&
                !(first == 198 && second is 18 or 19) &&
                !(first == 198 && second == 51 && bytes[2] == 100) &&
                !(first == 203 && second == 0 && bytes[2] == 113);
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6 || (bytes[0] & 0xe0) != 0x20) return false;
        var documentationRange = bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8;
        var protocolAssignmentRange = bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0 && bytes[3] < 2;
        var orchidRange = bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0 && (bytes[3] & 0xf0) == 0x20;
        var sixToFourRange = bytes[0] == 0x20 && bytes[1] == 0x02;
        return !documentationRange && !protocolAssignmentRange && !orchidRange && !sixToFourRange &&
            !address.IsIPv6LinkLocal && !address.IsIPv6Multicast;
    }
}
