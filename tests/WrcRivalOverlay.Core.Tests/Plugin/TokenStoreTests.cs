using System.Text;
using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public sealed class TokenStoreTests : IDisposable
{
    private static readonly DateTimeOffset Saved = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-token-store-" + Guid.NewGuid().ToString("N"));
    private readonly FakeProtector _protector = new();
    private readonly TokenStore _store;

    public TokenStoreTests()
    {
        _store = new TokenStore(new PluginPaths(_folder).SignInFile, _protector);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    [Fact]
    public void A_saved_token_loads_back_with_the_time_it_was_saved()
    {
        _store.Save("fake-refresh-1", Saved);

        var loaded = _store.Load();

        Assert.Equal("fake-refresh-1", loaded.RefreshToken);
        Assert.Equal(Saved, loaded.SavedAt);
        Assert.Null(loaded.Problem);
    }

    [Fact]
    public void The_file_holds_only_what_the_protector_made()
    {
        _store.Save("fake-refresh-1", Saved);

        var bytes = File.ReadAllBytes(_store.FilePath);
        Assert.DoesNotContain("fake-refresh-1", Encoding.UTF8.GetString(bytes));
        Assert.Equal("""{"version":1,"refreshToken":"fake-refresh-1","savedAt":"2026-11-29T12:00:00.0000000+00:00"}""",
            Encoding.UTF8.GetString(_protector.Unprotect(bytes)));
    }

    [Fact]
    public void A_new_token_replaces_the_old_one_and_leaves_no_temporary_file()
    {
        _store.Save("fake-refresh-1", Saved);
        _store.Save("fake-refresh-2", Saved.AddHours(3));

        Assert.Equal("fake-refresh-2", _store.Load().RefreshToken);
        Assert.Equal(new[] { "signin.dat" }, Directory.GetFiles(Path.GetDirectoryName(_store.FilePath)!).Select(Path.GetFileName));
    }

    [Fact]
    public void It_lives_in_the_plugin_folder_under_local_app_data()
    {
        var paths = new PluginPaths(_folder);
        Assert.Equal(Path.Combine(_folder, "WrcRivalOverlay", "signin.dat"), paths.SignInFile);
        Assert.Equal(Path.Combine(_folder, "WrcRivalOverlay", "browser"), paths.BrowserProfileFolder);
        Assert.Equal(Path.Combine(_folder, "WrcRivalOverlay", "splits"), paths.SplitsFolder);
    }

    [Fact]
    public void No_file_is_no_sign_in_and_no_problem()
    {
        var loaded = _store.Load();
        Assert.Null(loaded.RefreshToken);
        Assert.Null(loaded.Problem);
        Assert.False(_store.Delete());
    }

    [Fact]
    public void Delete_removes_the_file()
    {
        _store.Save("fake-refresh-1", Saved);
        Assert.True(_store.Delete());
        Assert.False(File.Exists(_store.FilePath));
        Assert.Null(_store.Load().RefreshToken);
    }

    [Fact]
    public void A_file_the_protector_cannot_open_is_a_problem_not_an_exception()
    {
        _store.Save("fake-refresh-1", Saved);
        _protector.Fail = true;

        var loaded = _store.Load();

        Assert.Null(loaded.RefreshToken);
        Assert.StartsWith("the stored sign-in could not be decrypted", loaded.Problem);
        Assert.DoesNotContain("fake-refresh", loaded.Problem);
    }

    [Theory]
    [InlineData("not json", "the stored sign-in does not read")]
    [InlineData("""{"version":2,"refreshToken":"fake-refresh-1"}""", "the stored sign-in has an unknown format")]
    [InlineData("""{"refreshToken":"fake-refresh-1"}""", "the stored sign-in has an unknown format")]
    [InlineData("""{"version":1,"refreshToken":"two words"}""", "the stored sign-in holds no token")]
    [InlineData("""{"version":1}""", "the stored sign-in holds no token")]
    public void A_file_that_does_not_read_is_a_problem(string json, string problem)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_store.FilePath)!);
        File.WriteAllBytes(_store.FilePath, _protector.Protect(Encoding.UTF8.GetBytes(json)));

        var loaded = _store.Load();

        Assert.Null(loaded.RefreshToken);
        Assert.Equal(problem, loaded.Problem);
    }

    /// <summary>Stands in for Windows data protection: a header and every byte flipped, so plain text never shows.</summary>
    internal sealed class FakeProtector : ITokenProtector
    {
        private static readonly byte[] Header = Encoding.ASCII.GetBytes("FAKE");

        public bool Fail { get; set; }

        public byte[] Protect(byte[] plain) => Header.Concat(plain.Select(b => (byte)~b)).ToArray();

        public byte[] Unprotect(byte[] data)
        {
            if (Fail || !data.Take(Header.Length).SequenceEqual(Header))
                throw new System.Security.Cryptography.CryptographicException("not ours");
            return data.Skip(Header.Length).Select(b => (byte)~b).ToArray();
        }
    }
}
