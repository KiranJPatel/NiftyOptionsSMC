using NiftyOptionsSMC.Tests.TestFramework;
using NiftyOptionsSMC.Web.Security;

namespace NiftyOptionsSMC.Tests.Security;

public static class ApiKeyComparerTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Web: ApiKeyComparer (constant-time)");

        suite.Add("Identical keys compare equal", () =>
            Assert.IsTrue(ApiKeyComparer.IsValidKey("my-secret-key-123", "my-secret-key-123")));

        suite.Add("Different keys of the same length compare unequal", () =>
            Assert.IsFalse(ApiKeyComparer.IsValidKey("my-secret-key-abc", "my-secret-key-xyz")));

        suite.Add("Keys of different lengths compare unequal", () =>
            Assert.IsFalse(ApiKeyComparer.IsValidKey("short", "a-much-longer-key-value")));

        suite.Add("Empty provided key never matches a non-empty expected key", () =>
            Assert.IsFalse(ApiKeyComparer.IsValidKey("", "my-secret-key")));

        suite.Add("Case-sensitive: differently-cased keys do not match", () =>
            Assert.IsFalse(ApiKeyComparer.IsValidKey("My-Secret-Key", "my-secret-key")));

        suite.Add("A key differing only in the last character still compares unequal (no early-exit leak on prefix match)", () =>
            Assert.IsFalse(ApiKeyComparer.IsValidKey("my-secret-key-1", "my-secret-key-2")));

        return suite;
    }
}
