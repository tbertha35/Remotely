using Remotely.Shared.Models;
using System.Security.Cryptography;
using System.Text;

namespace Remotely.Shared.Tests;

[TestClass]
public class UpdateManifestTests
{
    private readonly byte[] _package = Encoding.UTF8.GetBytes("the update");
    private ECDsa _key = null!;
    private UpdateManifest _manifest = null!;
    private string _publicKey = null!;

    [TestInitialize]
    public void Init()
    {
        _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        _publicKey = Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());
        _manifest = UpdateManifest.Create("win-x64", "2026.12.24.0930", new MemoryStream(_package), _key);
    }

    [TestMethod]
    public void SignedUpdate_IsAccepted()
    {
        Assert.IsTrue(_manifest.IsSignatureValid(_publicKey));
        Assert.IsTrue(_manifest.IsPackageValid(new MemoryStream(_package)));
    }

    [TestMethod]
    public void ChangedUpdate_IsRejected()
    {
        Assert.IsFalse(_manifest.IsPackageValid(new MemoryStream(Encoding.UTF8.GetBytes("something else"))));
        Assert.IsFalse((_manifest with { Version = "2099.1.1.1" }).IsSignatureValid(_publicKey));
        Assert.IsFalse((_manifest with { Platform = "linux" }).IsSignatureValid(_publicKey));
        Assert.IsFalse((_manifest with { Sha256 = new string('0', 64) }).IsSignatureValid(_publicKey));
        foreach (var signature in new[] { null!, "", "not base64", "AAAA" })
        {
            Assert.IsFalse((_manifest with { Signature = signature }).IsSignatureValid(_publicKey));
        }
    }

    [TestMethod]
    public void UpdateSignedWithAnotherKey_IsRejected()
    {
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var manifest = UpdateManifest.Create("win-x64", "2026.12.24.0930", new MemoryStream(_package), otherKey);
        Assert.IsFalse(manifest.IsSignatureValid(_publicKey));
        Assert.IsFalse(manifest.IsSignatureValid(""));
    }
}
