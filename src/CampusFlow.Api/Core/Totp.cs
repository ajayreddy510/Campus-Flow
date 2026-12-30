using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CampusFlow.Api.Core;

/// <summary>The six-digit codes authenticator apps show (RFC 6238: SHA-1, 30 seconds).</summary>
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string NewSecret() => RandomNumberGenerator.GetString(Alphabet, 32);

    public static long StepAt(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds() / 30;

    public static string Code(string secret, long step)
    {
        Span<byte> message = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(message, step);
        var hash = HMACSHA1.HashData(Decode(secret), message);
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xf, 4)) & 0x7fffffff;
        return (number % 1_000_000).ToString("000000");
    }

    /// <summary>The time step a code belongs to, allowing for a phone clock up to 30 seconds off, or null when it is wrong.</summary>
    public static long? Match(string secret, string code, DateTime utc)
    {
        var now = StepAt(utc);
        long? found = null;
        for (var step = now - 1; step <= now + 1; step++)
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, step)), Encoding.ASCII.GetBytes(code))) found = step;
        return found;
    }

    public static string Address(string secret, string email) =>
        $"otpauth://totp/{Uri.EscapeDataString("CampusFlow:" + email)}?secret={secret}&issuer=CampusFlow";

    private static byte[] Decode(string secret)
    {
        var (bytes, buffer, bits) = (new List<byte>(), 0, 0);
        foreach (var c in secret)
        {
            buffer = buffer << 5 | Alphabet.IndexOf(c);
            if ((bits += 5) < 8) continue;
            bytes.Add((byte)(buffer >> (bits -= 8)));
            buffer &= (1 << bits) - 1;
        }
        return [.. bytes];
    }
}
