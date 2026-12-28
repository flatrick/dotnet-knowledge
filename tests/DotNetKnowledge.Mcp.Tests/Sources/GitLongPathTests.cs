using System.Diagnostics;
using System.Text.Json;
using DotNetKnowledge.Mcp.Features.Sources;
using DotNetKnowledge.Mcp.Sources;
using ModelContextProtocol;

namespace DotNetKnowledge.Mcp.Tests.Sources;

/// <summary>
/// Every test here runs without the machine's own Git configuration. A developer who has already
/// set <c>core.longpaths</c> would otherwise see these pass whatever the server does.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class GitLongPathTests
{
    private const string LongFileStem = "å-long-";
    private const int LongestOrdinaryPath = 259;

    private static readonly Dictionary<string, string> IsolatedGitEnvironment = new()
    {
        ["GIT_CONFIG_COUNT"] = "0",
        ["GIT_CONFIG_NOSYSTEM"] = "1",
        ["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null",
    };

    private readonly Dictionary<string, string?> _previousEnvironment = [];
    private string _root = null!;

    [TestInitialize]
    public void Initialize()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Only Git for Windows limits the length of a path.");

        foreach (var (name, value) in IsolatedGitEnvironment)
        {
            _previousEnvironment[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        _root = Path.Combine(Path.GetTempPath(), $"dk-{Path.GetRandomFileName()}");
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        foreach (var (name, value) in _previousEnvironment)
            Environment.SetEnvironmentVariable(name, value);

        if (Directory.Exists(_root))
            DeleteDirectory(_root);
    }

    [TestMethod]
    public async Task RunnerEnablesLongPathsForGitAndTheProcessesItStarts()
    {
        var direct = await GitCommandRunner.RunAsync(
            _root, ["config", "--get", "core.longpaths"], GitCommandKind.Quick, CancellationToken.None);
        var inherited = await GitCommandRunner.RunAsync(
            _root,
            ["-c", "alias.child=!git config --get core.longpaths", "child"],
            GitCommandKind.Quick,
            CancellationToken.None);

        Assert.AreEqual("true", direct.Trim());
        Assert.AreEqual("true", inherited.Trim());
    }

    [TestMethod]
    public async Task SyncChecksOutAFileWhoseFullPathExceedsTheWindowsLimit()
    {
        var (catalog, cache) = await CreateFixtureAsync(repositoryDirectoryLength: 180);
        var synchronizer = new SourceSynchronizer(catalog, cache);

        var first = await synchronizer.SyncAsync("local", null, CancellationToken.None);

        var file = LongFileIn(first.CacheDir);
        Assert.IsGreaterThan(LongestOrdinaryPath, file.Length);
        Assert.AreEqual("long", await File.ReadAllTextAsync(file));
        Assert.IsNotNull(await synchronizer.TryGetCurrentStateAsync("local", CancellationToken.None));

        // The second sync publishes a new generation and prunes the first, so the server's own
        // moves and deletes have to handle the same paths.
        var second = await synchronizer.SyncAsync("local", null, CancellationToken.None);

        Assert.IsTrue(File.Exists(LongFileIn(second.CacheDir)));
        Assert.IsFalse(Directory.Exists(first.CacheDir));
    }

    // 215 is the longest staging directory a clone accepts. The claimed name of a resumed one is
    // three characters longer, so the second row also covers a resume past that length.
    [TestMethod]
    [DataRow(180)]
    [DataRow(215)]
    public async Task SyncRecoversARetainedCheckoutThatLacksItsLongFiles(int repositoryDirectoryLength)
    {
        var (catalog, cache) = await CreateFixtureAsync(repositoryDirectoryLength);
        var source = catalog.Sources["local"];
        var staging = Path.Combine(cache.GenerationsDirectoryFor("local"), $".{Guid.NewGuid():N}.tmp");
        var repository = Path.Combine(staging, "repository");
        Directory.CreateDirectory(Path.Combine(staging, "supplements"));

        // What a checkout without core.longpaths leaves behind: an index that lists every file, and
        // a tree that lacks the long ones. Deleting them gives the same state at a depth where Git
        // could not even open its own objects without the setting.
        const string longPaths = "core.longpaths=true";
        await RunGitAsync(
            null, "-c", longPaths, "clone", "--no-checkout", "--sparse", "--quiet", "--", source.Url, repository);
        await RunGitAsync(repository, "-c", longPaths, "sparse-checkout", "set", "docs");
        await RunGitAsync(repository, "-c", longPaths, "fetch", "--depth", "1", "--quiet", "origin", source.Pin);
        await RunGitAsync(repository, "-c", longPaths, "checkout", "--detach", "--quiet", "FETCH_HEAD");
        File.Delete(LongFileIn(repository));
        var progress = new RecordingProgress();

        var result = await new SourceSynchronizer(catalog, cache)
            .SyncAsync("local", null, CancellationToken.None, progress);

        Assert.AreEqual("resume", progress.Values[0]);
        Assert.IsTrue(File.Exists(LongFileIn(result.CacheDir)));
    }

    [TestMethod]
    public async Task SyncSourceReportsACacheFolderThatIsTooDeepForGit()
    {
        var (catalog, cache) = await CreateFixtureAsync(repositoryDirectoryLength: 216);

        var json = await SourcesTool.SyncSource(
            "local",
            new SourceSynchronizer(catalog, cache),
            new Progress<ProgressNotificationValue>(),
            CancellationToken.None,
            @ref: null);

        using var document = JsonDocument.Parse(json);
        var error = document.RootElement;
        Assert.AreEqual("sync_failed", error.GetProperty("error").GetString());
        Assert.AreEqual("path_too_long", error.GetProperty("cause").GetString());
        Assert.AreEqual("local", error.GetProperty("source").GetString());
        var path = error.GetProperty("path").GetString()!;
        StringAssert.StartsWith(path, cache.Root);
        Assert.AreEqual(221, path.Length);
        Assert.AreEqual(221, error.GetProperty("pathLength").GetInt32());
        var message = error.GetProperty("message").GetString();
        StringAssert.Contains(message, path);
        StringAssert.Contains(message, "221");
        StringAssert.Contains(message, SourceCache.CacheEnvironmentVariable);
        Assert.IsEmpty(
            Directory.EnumerateFileSystemEntries(cache.GenerationsDirectoryFor("local")),
            "Nothing was downloaded, so nothing should be left to resume.");
    }

    [TestMethod]
    public async Task MissingLongFilesAreReportedAsAPathProblem()
    {
        var repository = await SyncFixtureAsync();
        File.Delete(LongFileIn(repository));

        var failure = await GitPathLimits.FindMissingLongPathsAsync(
            repository, ["docs"], GitTimeouts.Default, CancellationToken.None);

        var tooLong = Assert.IsInstanceOfType<SourcePathTooLongException>(failure);
        Assert.AreEqual(LongFileIn(repository), tooLong.Path);
        StringAssert.Contains(tooLong.Message, SourceCache.CacheEnvironmentVariable);
    }

    [TestMethod]
    public async Task MissingShortFilesAreNotReportedAsAPathProblem()
    {
        var repository = await SyncFixtureAsync();
        File.Delete(LongFileIn(repository));
        File.Delete(Path.Combine(repository, "docs", "short.md"));

        var failure = await GitPathLimits.FindMissingLongPathsAsync(
            repository, ["docs"], GitTimeouts.Default, CancellationToken.None);

        Assert.IsNotNull(failure);
        Assert.IsNotInstanceOfType<SourcePathTooLongException>(failure);
        Assert.AreEqual(SourceSynchronizer.IntegrityFailureMessage, failure.Message);
    }

    [TestMethod]
    public async Task AnotherValidationFailureKeepsItsOwnMessage()
    {
        // The long file checks out, and then validation fails for a sparse path that upstream lacks.
        var (catalog, cache) = await CreateFixtureAsync(repositoryDirectoryLength: 180, "docs", "absent");

        var json = await SourcesTool.SyncSource(
            "local",
            new SourceSynchronizer(catalog, cache),
            new Progress<ProgressNotificationValue>(),
            CancellationToken.None,
            @ref: null);

        using var document = JsonDocument.Parse(json);
        Assert.AreEqual("sync_failed", document.RootElement.GetProperty("error").GetString());
        Assert.AreEqual(
            SourceSynchronizer.IntegrityFailureMessage,
            document.RootElement.GetProperty("message").GetString());
        Assert.IsFalse(document.RootElement.TryGetProperty("cause", out _));
    }

    private async Task<string> SyncFixtureAsync()
    {
        var (catalog, cache) = await CreateFixtureAsync(repositoryDirectoryLength: 180);
        var result = await new SourceSynchronizer(catalog, cache)
            .SyncAsync("local", null, CancellationToken.None);
        return result.CacheDir;
    }

    /// <summary>
    /// Creates an origin with one short and one long file name, and a cache whose staged repository
    /// directory has exactly <paramref name="repositoryDirectoryLength"/> characters. The exact
    /// length keeps the tests independent of how long the machine's temp path is.
    /// </summary>
    private async Task<(SourceCatalog Catalog, SourceCache Cache)> CreateFixtureAsync(
        int repositoryDirectoryLength,
        params string[] sparse)
    {
        var origin = Path.Combine(_root, "o");
        Directory.CreateDirectory(Path.Combine(origin, "docs"));
        await RunGitAsync(null, "init", "--quiet", "--initial-branch=main", origin);
        await RunGitAsync(origin, "config", "user.email", "tests@example.invalid");
        await RunGitAsync(origin, "config", "user.name", "Tests");
        await File.WriteAllTextAsync(Path.Combine(origin, "docs", "short.md"), "short");
        await File.WriteAllTextAsync(LongFileIn(origin), "long");
        await RunGitAsync(origin, "add", ".");
        await RunGitAsync(origin, "commit", "--quiet", "-m", "initial");
        var pin = (await RunGitAsync(origin, "rev-parse", "HEAD")).Trim();

        var catalogPath = Path.Combine(_root, "sources.json");
        await File.WriteAllTextAsync(catalogPath, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            sources = new Dictionary<string, object>
            {
                ["local"] = new
                {
                    repository = "test/local",
                    url = origin,
                    pin,
                    head = "main",
                    sparse = sparse.Length == 0 ? ["docs"] : sparse,
                    purpose = "Test source.",
                },
            },
        }));

        var belowCacheRoot = Path.Combine(".generations", "local", $".{Guid.Empty:N}.tmp", "repository").Length + 1;
        var padding = repositoryDirectoryLength - belowCacheRoot - _root.Length - 1;
        Assert.IsGreaterThan(0, padding, "The temp path leaves no room for this fixture.");
        return (
            new SourceCatalog(catalogPath),
            new SourceCache(Path.Combine(_root, new string('c', padding))));
    }

    /// <summary>
    /// 110 characters: over the limit in a cache of at least 150, and short enough for the origin.
    /// The first one is not ASCII, because Git's output has to survive decoding for the file to be found.
    /// </summary>
    private static string LongFileIn(string repository) =>
        Path.Combine(repository, "docs", LongFileStem + new string('n', 100) + ".md");

    private static async Task<string> RunGitAsync(string? workingDirectory, params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "git",
                WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            },
        };
        foreach (var argument in arguments)
            process.StartInfo.ArgumentList.Add(argument);

        process.Start();
        var stderrTask = process.StandardError.ReadToEndAsync();
        var stdout = await process.StandardOutput.ReadToEndAsync();
        var stderr = await stderrTask;
        await process.WaitForExitAsync();
        Assert.AreEqual(0, process.ExitCode, $"git {string.Join(' ', arguments)} failed: {stderr}");
        return stdout;
    }

    private static void DeleteDirectory(string path)
    {
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);

        Directory.Delete(path, recursive: true);
    }

    private sealed class RecordingProgress : IProgress<string>
    {
        public List<string> Values { get; } = [];

        public void Report(string value) => Values.Add(value);
    }
}
