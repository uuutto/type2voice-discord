using System.Security.Cryptography;
using System.Text;
namespace Type2Voice.Presentation;
public static class AppIdentity
{
    public static string NormalizeDirectory(string directory) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    public static string InstanceKey(string directory) => "Local\\Type2Voice.Desktop." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(NormalizeDirectory(directory).ToUpperInvariant())))[..16];
}
