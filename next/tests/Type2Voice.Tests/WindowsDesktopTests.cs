using Type2Voice.Windows;

namespace Type2Voice.Tests;

public sealed class WindowsDesktopTests
{
    [Fact]
    public void CredentialRoundtripUsesIsolatedTargetAndCanBeRemoved()
    {
        var store = new WindowsCredentialStore("Type2Voice/Test/" + Guid.NewGuid());
        try
        {
            Assert.Null(store.Read()); store.Save("isolated-test-value");
            Assert.Equal("isolated-test-value", store.Read()); store.Delete(); Assert.Null(store.Read());
        }
        finally { store.Delete(); }
    }
}
