#:project ../Shared/Shared.csproj
#:property PublishAot=false

// Used by the Build workflow.  The private key comes from the UPDATE_SIGNING_KEY environment variable.
//
//   dotnet run Utilities/SignUpdates.cs -- public-key
//       Prints the public key, which gets built into the agents.
//   dotnet run Utilities/SignUpdates.cs -- sign <Content folder> <version>
//       Creates a signed manifest for each agent package.

using Remotely.Shared.Models;
using System.Security.Cryptography;
using System.Text.Json;

var pem = Environment.GetEnvironmentVariable("UPDATE_SIGNING_KEY");
if (string.IsNullOrWhiteSpace(pem))
{
    Console.Error.WriteLine(
        "The UPDATE_SIGNING_KEY secret is missing.  See \"Signed Updates\" in the README.");
    return 1;
}

using var key = ECDsa.Create();
key.ImportFromPem(pem);
var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

switch (args)
{
    case ["public-key"]:
        Console.WriteLine(publicKey);
        return 0;

    case ["sign", var folder, var version]:
        foreach (var (platform, name) in new[] { ("win-x64", "Remotely-Win-x64"), ("linux", "Remotely-Linux") })
        {
            using var package = File.OpenRead(Path.Combine(folder, $"{name}.zip"));
            var manifest = UpdateManifest.Create(platform, version, package, key);
            File.WriteAllText(Path.Combine(folder, $"{name}.json"), JsonSerializer.Serialize(manifest));
            Console.WriteLine($"Signed {name}.zip.");
        }
        return 0;

    default:
        Console.Error.WriteLine("Unknown command.");
        return 1;
}
