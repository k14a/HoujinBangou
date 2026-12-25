namespace HoujinBangou.Tests;

public class RuntimeVersionTests {
    /// <summary>CI で .NET 11 を指定したのに .NET 10 で動いていた、ということがないようにする。</summary>
    [Fact]
    public void Tests_run_on_the_expected_runtime() {
        if (Environment.GetEnvironmentVariable("EXPECTED_DOTNET_MAJOR") is { Length: > 0 } expected) {
            Assert.Equal(expected, Environment.Version.Major.ToString());
        }
    }
}
