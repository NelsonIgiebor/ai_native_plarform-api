using System.Buffers.Binary; 

namespace SorteFederation.Identity.Api.Security;
 
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    public static string NewSecret() => Encode(RandomNumberGenerator.GetBytes(20));
    public static string Code(string secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(Decode(secret), counter);
        var offset = hash[^1] & 15;
        var binary = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset, 4)) & 0x7fff_ffff;
        return (binary % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    public static long? Verify(string secret, string code, DateTimeOffset now, long lastAcceptedStep)
    {
        if (code.Length != 6 || code.Any(c => c is < '0' or > '9')) return null;
        var input = Encoding.ASCII.GetBytes(code);
        var step = now.ToUnixTimeSeconds() / 30;
        for (var delta = -1; delta <= 1; delta++)
        {
            var candidate = step + delta;
            if (candidate > lastAcceptedStep && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, candidate)), input)) return candidate;
        }
        return null;
    }

    private static string Encode(byte[] bytes)
    {
        var output = new StringBuilder(); var buffer = 0; var bits = 0;
        foreach (var value in bytes)
        {
            buffer = (buffer << 8) | value; bits += 8;
            while (bits >= 5) { bits -= 5; output.Append(Alphabet[(buffer >> bits) & 31]); }
        }
        if (bits > 0) output.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return output.ToString();
    }

    private static byte[] Decode(string text)
    {
        var bytes = new List<byte>(); var buffer = 0; var bits = 0;
        foreach (var c in text)
        {
            var value = Alphabet.IndexOf(c);
            if (value < 0) throw new FormatException("Invalid Base32 secret.");
            buffer = (buffer << 5) | value; bits += 5;
            if (bits >= 8) { bits -= 8; bytes.Add((byte)(buffer >> bits)); }
        }
        return bytes.ToArray();
    }
}
