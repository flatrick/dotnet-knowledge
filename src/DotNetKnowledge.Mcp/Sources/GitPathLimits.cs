namespace DotNetKnowledge.Mcp.Sources;

/// <summary>
/// Finds out whether a path length is what stops Git on Windows. Both checks look at what Git did
/// rather than at what it printed, because its messages can be localized and its exit codes do not
/// tell one cause from another.
/// </summary>
internal static class GitPathLimits
{
    /// <summary>The longest full path Git for Windows opens when <c>core.longpaths</c> has no effect.</summary>
    internal const int LongestOrdinaryPath = 259;

    /// <summary>
    /// The longest <c>.git</c> path that needs no probe. Git for Windows rejects a longer one with
    /// or without <c>core.longpaths</c> when it arrives through <c>GIT_DIR</c>, which is how
    /// <c>git clone --sparse</c> hands it to the process that sets up the sparse checkout.
    /// </summary>
    internal const int LongestUnprobedGitDirectory = 220;

    /// <summary>
    /// Throws when Git cannot use a repository at a path as long as
    /// <paramref name="repositoryDirectory"/>. Git itself decides, on an empty repository beside the
    /// real one, so a Git without the limit is not refused, and a caller learns of the problem
    /// before the download rather than after it.
    /// </summary>
    public static async Task EnsureRepositoryPathIsUsableAsync(
        string repositoryDirectory,
        GitTimeouts timeouts,
        CancellationToken cancellationToken)
    {
        var gitDirectory = Path.Combine(repositoryDirectory, ".git");
        if (!OperatingSystem.IsWindows() || gitDirectory.Length <= LongestUnprobedGitDirectory)
            return;

        var probe = Path.Combine(
            Path.GetDirectoryName(repositoryDirectory)!,
            new string('p', Path.GetFileName(repositoryDirectory).Length));
        await GitCommandRunner.RunAsync(
            null,
            ["init", "--quiet", "--", probe],
            GitCommandKind.Quick,
            cancellationToken,
            timeouts).ConfigureAwait(false);
        try
        {
            await GitCommandRunner.RunAsync(
                null,
                [$"--git-dir={Path.Combine(probe, ".git")}", "rev-parse", "--git-dir"],
                GitCommandKind.Quick,
                cancellationToken,
                timeouts).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // The repository was created a moment ago and holds nothing, so its path is the only
            // thing left for Git to object to.
            throw new SourcePathTooLongException(
                "Git cannot use a repository this deep in the cache folder.",
                gitDirectory);
        }
        finally
        {
            SourceSynchronizer.TryDeleteDirectory(probe);
        }
    }

    /// <summary>
    /// Compares the fetched tree with the disk and returns the failure to report when files with an
    /// over-long path are absent, or <see langword="null"/> when none are. Path length is named as
    /// the cause only when every absent file has such a path. <c>git status</c> does not settle
    /// this: when it cannot open an over-long path it can report a clean tree and exit 0.
    /// </summary>
    public static async Task<InvalidOperationException?> FindMissingLongPathsAsync(
        string repositoryDirectory,
        IReadOnlyList<string> sparsePaths,
        GitTimeouts timeouts,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        // The tree rather than the index, which a failed checkout may not have written.
        var names = await GitCommandRunner.RunAsync(
            repositoryDirectory,
            ["ls-tree", "-r", "-z", "--name-only", "FETCH_HEAD", "--", .. sparsePaths],
            GitCommandKind.Walk,
            cancellationToken,
            timeouts).ConfigureAwait(false);
        var expected = names
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(name => Path.GetFullPath(Path.Combine(repositoryDirectory, name)))
            .ToLookup(path => path.Length > LongestOrdinaryPath);

        var absent = expected[true].Where(path => !Path.Exists(path)).ToList();
        if (absent.Count == 0)
            return null;

        // Something other than length also removes short paths, and blaming the length would then
        // send the reader to the wrong remedy.
        if (!expected[false].All(Path.Exists))
            return new InvalidOperationException(SourceSynchronizer.IntegrityFailureMessage);

        return new SourcePathTooLongException(
            $"Git could not create {absent.Count} file(s) whose full path is longer than "
            + $"{LongestOrdinaryPath} characters.",
            absent.MaxBy(path => path.Length)!);
    }
}
