using System.Security.Cryptography;
using System.Text;

namespace Remotely.Shared.Models;

/// <summary>
/// Describes an agent update.  It's signed when the update is built, with a key that isn't on
/// the server, so agents can tell if someone who got into the server changed the update.
/// </summary>
public record UpdateManifest(string Platform, string Version, string Sha256, string Signature)
{
    public static UpdateManifest Create(string platform, string version, Stream package, ECDsa privateKey)
    {
        var hash = Convert.ToHexString(SHA256.HashData(package));
        var signature = privateKey.SignData(GetSignedData(platform, version, hash), HashAlgorithmName.SHA256);
        return new UpdateManifest(platform, version, hash, Convert.ToBase64String(signature));
    }

    /// <summary>
    /// Checks that the manifest was signed with the private key that matches the public key.
    /// </summary>
    public bool IsSignatureValid(string publicKey)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return key.VerifyData(
                GetSignedData(Platform, Version, Sha256),
                Convert.FromBase64String(Signature),
                HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    public bool IsPackageValid(Stream package)
    {
        return Convert.ToHexString(SHA256.HashData(package)) == Sha256;
    }

    private static byte[] GetSignedData(string platform, string version, string sha256)
    {
        return Encoding.UTF8.GetBytes($"Remotely update\n{platform}\n{version}\n{sha256}");
    }
}
