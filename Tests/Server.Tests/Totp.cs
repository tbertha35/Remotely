using System;
using System.Buffers.Binary;
using System.Linq;
using System.Security.Cryptography;

namespace Remotely.Server.Tests;

/// <summary>
/// Creates codes the same way that authenticator apps do (RFC 6238).
/// </summary>
public static class Totp
{
    public static string GetCode(string base32Key)
    {
        var bits = string.Concat(base32Key.Select(x =>
            Convert.ToString("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(x), 2).PadLeft(5, '0')));
        var key = Enumerable.Range(0, bits.Length / 8)
            .Select(x => Convert.ToByte(bits.Substring(x * 8, 8), 2))
            .ToArray();

        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var hash = HMACSHA1.HashData(key, counter);
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xF)) & 0x7FFFFFFF;
        return $"{number % 1_000_000:D6}";
    }

    /// <summary>
    /// Gets a code that isn't valid now, or for the times around it.
    /// </summary>
    public static string GetWrongCode(string base32Key) =>
        $"{(int.Parse(GetCode(base32Key)) + 500_000) % 1_000_000:D6}";
}
