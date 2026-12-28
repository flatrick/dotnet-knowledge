using System.Collections.Concurrent;
using System.Diagnostics;

namespace DotNetKnowledge.Mcp.Sources;

public sealed class SourceSynchronizer
{
    internal const string IntegrityFailureMessage = "The synchronized checkout failed integrity validation.";

    private const string ClaimedGenerationSuffix = ".resume";

    private static readonly TimeSpan RepositoryReadinessPollInterval = TimeSpan.FromMilliseconds(50);

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> SourceLocks =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Applied to every staging repository before the checkout that populates it, because these
    /// caches are large: <c>dotnet-api-docs</c> indexes 42,531 paths. <c>feature.manyFiles</c> is
    /// the umbrella (<c>index.version=4</c>, <c>index.skipHash=true</c>, and the untracked cache);
    /// <c>core.untrackedCache</c> is then stated outright because it is the one that bears on
    /// <c>status --untracked-files=all</c>, and an umbrella's contents vary by git version.
    /// <para>
    /// <c>core.fsmonitor</c> is deliberately absent. It would help more than either of these, and
    /// it starts a long-lived <c>git fsmonitor--daemon</c> per repository that this server neither
    /// spawns nor supervises — the shape of the inherited-handle hang recorded in
    /// <c>docs/gotchas.md</c>, and a process that outlives the server that caused it.
    /// </para>
    /// </summary>
    private static readonly (string Key, string Value)[] LargeCheckoutSettings =
    [
        ("feature.manyFiles", "true"),
        ("core.untrackedCache", "true"),
    ];

    private readonly SourceCatalog _catalog;
    private readonly SourceCache _cache;
    private readonly IReadOnlyList<ISourceGenerationContributor> _contributors;
    private readonly GitTimeouts _timeouts;

    public SourceSynchronizer(SourceCatalog catalog, SourceCache cache)
        : this(catalog, cache, [], GitTimeouts.Default)
    {
    }

    public SourceSynchronizer(
        SourceCatalog catalog,
        SourceCache cache,
        IEnumerable<ISourceGenerationContributor> contributors)
        : this(catalog, cache, contributors, GitTimeouts.Default)
    {
    }

    /// <summary>Exists so tests can pin a tier to a ceiling that proves which one a command uses.</summary>
    internal SourceSynchronizer(SourceCatalog catalog, SourceCache cache, GitTimeouts timeouts)
        : this(catalog, cache, [], timeouts)
    {
    }

    internal SourceSynchronizer(
        SourceCatalog catalog,
        SourceCache cache,
        IEnumerable<ISourceGenerationContributor> contributors,
        GitTimeouts timeouts)
    {
        _catalog = catalog;
        _cache = cache;
        _contributors = contributors.ToList();
        _timeouts = timeouts;
    }

    public async Task<SourceSyncResult> SyncAsync(
        string name,
        string? requestedRef,
        CancellationToken cancellationToken,
        IProgress<string>? progress = null)
    {
        if (!_catalog.TryGet(name, out var definition))
            throw new ArgumentException($"Unknown source '{name}'. Call list_sources to see valid names.", nameof(name));

        if (requestedRef is not null && !string.Equals(requestedRef, "head", StringComparison.Ordinal))
            throw new ArgumentException("ref must be omitted or \"head\".", nameof(requestedRef));
        if (requestedRef is not null && !definition.Checkout)
        {
            throw new ArgumentException(
                $"Source '{name}' is checkout-less and has no head; ref must be omitted.",
                nameof(requestedRef));
        }

        await using var sourceLock = await AcquireLockAsync(name, cancellationToken).ConfigureAwait(false);
        return await SyncCoreAsync(name, definition, requestedRef, progress, cancellationToken).ConfigureAwait(false);
    }

    public int GetStageCount(string name)
    {
        if (!_catalog.TryGet(name, out var definition))
            throw new ArgumentException($"Unknown source '{name}'. Call list_sources to see valid names.", nameof(name));

        if (!definition.Checkout)
            return 3;

        return ApiPackageGenerationContributor.AppliesToSource(definition) ? 8 : 5;
    }

    public async Task<SourceSyncState?> TryGetCurrentStateAsync(
        string name,
        CancellationToken cancellationToken) =>
        (await TryGetCurrentSnapshotAsync(name, cancellationToken).ConfigureAwait(false))?.State;

    public async Task<SourceSnapshot?> TryGetCurrentSnapshotAsync(
        string name,
        CancellationToken cancellationToken)
    {
        if (!_catalog.TryGet(name, out var definition))
            throw new ArgumentException($"Unknown source '{name}'. Call list_sources to see valid names.", nameof(name));

        await using var sourceLock = await AcquireLockAsync(name, cancellationToken).ConfigureAwait(false);
        return await TryGetCurrentSnapshotCoreAsync(name, definition, cancellationToken).ConfigureAwait(false);
    }

    public async Task<T> ReadCurrentSourceAsync<T>(
        string name,
        Func<SourceSnapshot, T> reader,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (!_catalog.TryGet(name, out var definition))
            throw new ArgumentException($"Unknown source '{name}'. Call list_sources to see valid names.", nameof(name));

        await using var sourceLock = await AcquireLockAsync(name, cancellationToken).ConfigureAwait(false);
        var snapshot = await TryGetCurrentSnapshotCoreAsync(name, definition, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Source '{name}' is not in a valid synchronized state.");
        return reader(snapshot);
    }

    private async Task<SourceSnapshot?> TryGetCurrentSnapshotCoreAsync(
        string name,
        SourceDefinition definition,
        CancellationToken cancellationToken)
    {
        var state = _cache.TryReadState(name);
        if (state is null
            || state.SchemaVersion != SourceSyncState.CurrentSchemaVersion
            || !string.Equals(state.Name, name, StringComparison.Ordinal)
            || !string.Equals(state.Repository, definition.Repository, StringComparison.Ordinal))
        {
            return null;
        }

        if (!definition.Checkout)
            return TryGetCurrentPackageOnlySnapshot(name, definition, state);

        if (!string.Equals(state.Url, definition.Url, StringComparison.Ordinal)
            || !state.SparsePaths.SequenceEqual(definition.Sparse, StringComparer.Ordinal)
            || !IsConfiguredRef(state, definition))
        {
            return null;
        }

        var generationDirectory = _cache.GenerationDirectoryFor(name, state.Generation);
        var repositoryDirectory = _cache.RepositoryDirectoryFor(name, state.Generation);
        var supplementsDirectory = _cache.SupplementsDirectoryFor(name, state.Generation);
        if ((!Directory.Exists(Path.Combine(repositoryDirectory, ".git"))
             && !File.Exists(Path.Combine(repositoryDirectory, ".git")))
            || !Directory.Exists(supplementsDirectory))
        {
            return null;
        }

        try
        {
            var actualCommit = (await GitCommandRunner.RunAsync(
                repositoryDirectory,
                ["rev-parse", "HEAD"],
                GitCommandKind.Quick,
                cancellationToken,
                _timeouts).ConfigureAwait(false)).Trim();
            var origin = (await GitCommandRunner.RunAsync(
                repositoryDirectory,
                ["config", "--get", "remote.origin.url"],
                GitCommandKind.Quick,
                cancellationToken,
                _timeouts).ConfigureAwait(false)).Trim();
            var status = await GitCommandRunner.RunAsync(
                repositoryDirectory,
                ["--no-optional-locks", "status", "--porcelain", "--untracked-files=all"],
                GitCommandKind.Walk,
                cancellationToken,
                _timeouts).ConfigureAwait(false);
            var sparseRootsExist = definition.Sparse.All(path =>
                Directory.Exists(Path.Combine(repositoryDirectory, path))
                || File.Exists(Path.Combine(repositoryDirectory, path)));
            return string.Equals(actualCommit, state.Commit, StringComparison.OrdinalIgnoreCase)
                && OriginsMatch(origin, definition.Url)
                && string.IsNullOrWhiteSpace(status)
                && sparseRootsExist
                    ? new SourceSnapshot(
                        definition,
                        state,
                        generationDirectory,
                        repositoryDirectory,
                        supplementsDirectory)
                    : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// A checkout-less source (<see cref="SourceDefinition.Checkout"/> is <c>false</c>) has no ref,
    /// commit, or sparse tree to revalidate against Git -- its packages are its only content, so a
    /// synchronized state is current whenever its supplements directory still exists.
    /// </summary>
    private SourceSnapshot? TryGetCurrentPackageOnlySnapshot(
        string name,
        SourceDefinition definition,
        SourceSyncState state)
    {
        if (!string.IsNullOrEmpty(state.Url)
            || !string.Equals(state.Ref, "pinned", StringComparison.Ordinal))
        {
            return null;
        }

        var generationDirectory = _cache.GenerationDirectoryFor(name, state.Generation);
        var repositoryDirectory = _cache.RepositoryDirectoryFor(name, state.Generation);
        var supplementsDirectory = _cache.SupplementsDirectoryFor(name, state.Generation);
        if (!Directory.Exists(supplementsDirectory))
            return null;

        return new SourceSnapshot(definition, state, generationDirectory, repositoryDirectory, supplementsDirectory);
    }

    private async Task<SourceSyncResult> SyncCoreAsync(
        string name,
        SourceDefinition definition,
        string? requestedRef,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        if (!definition.Checkout)
            return await SyncPackageOnlyCoreAsync(name, definition, progress, cancellationToken).ConfigureAwait(false);

        var refLabel = requestedRef is null ? "pinned" : $"head:{definition.Head}";
        var target = requestedRef is null ? definition.Pin : definition.Head;
        Directory.CreateDirectory(_cache.Root);

        // An unpublished generation left behind by a failed attempt already holds the object store, so
        // resuming costs a fetch and a checkout instead of another full clone — 773 MB and about a
        // minute for dotnet-api-docs. Validation runs again either way, so a resumed tree is held
        // to exactly the same standard as a freshly cloned one. The atomic rename that claims it is
        // also the repository-readiness predicate on Windows: no cleanup move races a terminated
        // Git process, and no Git command enters the tree until the rename succeeds.
        var currentGeneration = _cache.TryReadState(name)?.Generation;
        var claimed = await TryClaimResumableGenerationAsync(
                name,
                definition,
                currentGeneration,
                cancellationToken)
            .ConfigureAwait(false);
        var resumed = claimed is not null;
        var generation = claimed?.Generation ?? Guid.NewGuid().ToString("N");
        var generationsDirectory = _cache.GenerationsDirectoryFor(name);
        var normalGenerationStaging = Path.Combine(generationsDirectory, $".{generation}.tmp");
        var generationStaging = claimed?.Directory ?? normalGenerationStaging;
        var generationDirectory = _cache.GenerationDirectoryFor(name, generation);
        var stagedRepositoryDirectory = Path.Combine(generationStaging, "repository");
        var stagedSupplementsDirectory = Path.Combine(generationStaging, "supplements");
        var repositoryValidated = false;
        var published = false;
        Exception? primaryException = null;

        try
        {
            Directory.CreateDirectory(generationStaging);
            if (resumed && Directory.Exists(stagedSupplementsDirectory))
                DeleteDirectory(stagedSupplementsDirectory);
            Directory.CreateDirectory(stagedSupplementsDirectory);
            if (!resumed)
            {
                progress?.Report("clone");
                try
                {
                    await GitPathLimits.EnsureRepositoryPathIsUsableAsync(
                        stagedRepositoryDirectory,
                        _timeouts,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (SourcePathTooLongException)
                {
                    // Nothing was downloaded, so there is nothing here for a later sync to resume.
                    TryDeleteDirectory(generationStaging);
                    throw;
                }

                await GitCommandRunner.RunAsync(
                    null,
                    ["clone", "--filter=blob:none", "--no-checkout", "--sparse", "--quiet", "--", definition.Url, stagedRepositoryDirectory],
                    GitCommandKind.Bulk,
                    cancellationToken,
                    _timeouts).ConfigureAwait(false);
            }
            else
            {
                progress?.Report("resume");
            }

            await ConfigureLargeCheckoutAsync(stagedRepositoryDirectory, cancellationToken).ConfigureAwait(false);

            var commit = await SynchronizeRepositoryAsync(
                stagedRepositoryDirectory,
                definition,
                target,
                progress,
                _timeouts,
                cancellationToken).ConfigureAwait(false);

            // Keep a claimed tree logically discarded by its .resume name until the entire Git
            // synchronization has passed validation. If any earlier command or cancellation
            // fails, even a failed cleanup cannot make the suspect tree eligible next time.
            if (resumed)
            {
                await MoveDirectoryWhenReadyAsync(
                        generationStaging,
                        normalGenerationStaging,
                        _timeouts.Quick,
                        cancellationToken)
                    .ConfigureAwait(false);
                generationStaging = normalGenerationStaging;
                stagedRepositoryDirectory = Path.Combine(generationStaging, "repository");
                stagedSupplementsDirectory = Path.Combine(generationStaging, "supplements");
            }

            repositoryValidated = true;
            var fetchedAt = DateTimeOffset.UtcNow;

            var apiPackages = new List<ApiPackageSyncState>();
            var applicableContributors = _contributors.Where(contributor => contributor.AppliesTo(definition)).ToArray();
            if (ApiPackageGenerationContributor.AppliesToSource(definition)
                && applicableContributors.Length == 0)
            {
                throw new InvalidOperationException(
                    $"Source '{name}' requires an API-package generation contributor.");
            }

            foreach (var contributor in applicableContributors)
            {
                apiPackages.AddRange(await contributor.BuildAsync(
                    definition,
                    refLabel,
                    stagedRepositoryDirectory,
                    stagedSupplementsDirectory,
                    progress,
                    cancellationToken).ConfigureAwait(false));
            }

            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(generationStaging, generationDirectory);
            _cache.WriteState(
                name,
                new SourceSyncState(
                    SchemaVersion: SourceSyncState.CurrentSchemaVersion,
                    Name: name,
                    Repository: definition.Repository,
                    Url: definition.Url,
                    Ref: refLabel,
                    Commit: commit,
                    FetchedAt: fetchedAt,
                    SparsePaths: definition.Sparse,
                    Generation: generation,
                    ApiPackages: apiPackages));
            published = true;

            PruneGenerationDirectories(name, generation);
            ReclaimLegacySourceDirectory(name);

            var repositoryDirectory = _cache.RepositoryDirectoryFor(name, generation);

            return new SourceSyncResult(
                Name: name,
                Repository: definition.Repository,
                Ref: refLabel,
                Commit: commit,
                FetchedAt: fetchedAt,
                CacheDir: repositoryDirectory,
                ConfiguredApiPackages: definition.ApiPackages ?? [],
                ApiPackages: apiPackages);
        }
        catch (Exception exception)
        {
            primaryException = exception;
            throw;
        }
        finally
        {
            if (primaryException is not null && !published)
                CleanupFailedPublication(
                    generationStaging,
                    generationDirectory,
                    generationsDirectory,
                    resumed,
                    repositoryValidated,
                    DeleteDirectory);
        }
    }

    /// <summary>
    /// Synchronizes a checkout-less source (<see cref="SourceDefinition.Checkout"/> is
    /// <c>false</c>): no clone, no resume, no fetch -- its packages are downloaded fresh into a new
    /// generation and published the same atomic way a Git-backed source's generation is.
    /// </summary>
    private async Task<SourceSyncResult> SyncPackageOnlyCoreAsync(
        string name,
        SourceDefinition definition,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_cache.Root);
        var generation = Guid.NewGuid().ToString("N");
        var generationsDirectory = _cache.GenerationsDirectoryFor(name);
        var generationStaging = Path.Combine(generationsDirectory, $".{generation}.tmp");
        var generationDirectory = _cache.GenerationDirectoryFor(name, generation);
        var stagedRepositoryDirectory = Path.Combine(generationStaging, "repository");
        var stagedSupplementsDirectory = Path.Combine(generationStaging, "supplements");
        var published = false;

        try
        {
            Directory.CreateDirectory(generationStaging);
            Directory.CreateDirectory(stagedSupplementsDirectory);

            var apiPackages = new List<ApiPackageSyncState>();
            var applicableContributors = _contributors.Where(contributor => contributor.AppliesTo(definition)).ToArray();
            if (ApiPackageGenerationContributor.AppliesToSource(definition) && applicableContributors.Length == 0)
            {
                throw new InvalidOperationException(
                    $"Source '{name}' requires an API-package generation contributor.");
            }

            foreach (var contributor in applicableContributors)
            {
                apiPackages.AddRange(await contributor.BuildAsync(
                    definition,
                    "pinned",
                    stagedRepositoryDirectory,
                    stagedSupplementsDirectory,
                    progress,
                    cancellationToken).ConfigureAwait(false));
            }

            cancellationToken.ThrowIfCancellationRequested();
            var fetchedAt = DateTimeOffset.UtcNow;
            Directory.Move(generationStaging, generationDirectory);
            _cache.WriteState(
                name,
                new SourceSyncState(
                    SchemaVersion: SourceSyncState.CurrentSchemaVersion,
                    Name: name,
                    Repository: definition.Repository,
                    Url: string.Empty,
                    Ref: "pinned",
                    Commit: string.Empty,
                    FetchedAt: fetchedAt,
                    SparsePaths: [],
                    Generation: generation,
                    ApiPackages: apiPackages));
            published = true;

            PruneGenerationDirectories(name, generation);
            ReclaimLegacySourceDirectory(name);

            return new SourceSyncResult(
                Name: name,
                Repository: definition.Repository,
                Ref: "pinned",
                Commit: string.Empty,
                FetchedAt: fetchedAt,
                CacheDir: _cache.SupplementsDirectoryFor(name, generation),
                ConfiguredApiPackages: definition.ApiPackages ?? [],
                ApiPackages: apiPackages);
        }
        finally
        {
            if (!published)
                TryDeleteDirectory(generationStaging);
        }
    }

    internal static void CleanupFailedPublication(
        string generationStaging,
        string generationDirectory,
        string generationsDirectory,
        bool resumed,
        bool repositoryValidated,
        Action<string> deleteDirectory)
    {
        // A failed resume before Git validation makes the retained tree suspect. A contributor
        // failure happens after validation, so its repository remains resumable just like a
        // failed fresh synchronization. Fresh failures stay in place: the next sync claims them
        // only after an atomic rename proves that the terminated Git process released the tree.
        if (!resumed || repositoryValidated)
            return;

        var unpublishedDirectory = Directory.Exists(generationStaging)
            ? generationStaging
            : Directory.Exists(generationDirectory)
                ? generationDirectory
                : null;
        if (unpublishedDirectory is null)
            return;

        try
        {
            deleteDirectory(unpublishedDirectory);
            if (Directory.Exists(generationsDirectory)
                && !Directory.EnumerateFileSystemEntries(generationsDirectory).Any())
            {
                Directory.Delete(generationsDirectory);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Preserve the synchronization or cancellation failure that caused cleanup. A resumed
            // tree keeps its .resume name until validation, so failed deletion cannot make it
            // eligible for another resume.
        }
    }

    internal static async Task MoveDirectoryWhenReadyAsync(
        string source,
        string destination,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        Action<string, string>? moveDirectory = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);

        moveDirectory ??= Directory.Move;
        delay ??= static (duration, token) => Task.Delay(duration, token);
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Exception moveFailure;
            try
            {
                moveDirectory(source, destination);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                moveFailure = exception;
            }

            var remaining = timeout - elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                throw new TimeoutException(
                    $"The repository did not become movable within {timeout.TotalSeconds:0.##}s.",
                    moveFailure);
            }

            await delay(
                    remaining < RepositoryReadinessPollInterval
                        ? remaining
                        : RepositoryReadinessPollInterval,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private void ReclaimLegacySourceDirectory(string name) =>
        ReclaimLegacySourceDirectory(_cache.DirectoryFor(name), DeleteDirectory);

    /// <summary>
    /// Removes the pre-generation <c>&lt;cacheRoot&gt;/&lt;source&gt;</c> tree once a generation is
    /// published. Publication is what proves the old tree unreferenced: the new one is complete and
    /// nothing reads the old path again. Reclaiming here rather than leaving it is deliberate — the
    /// cache sits outside any repository, so nothing else on the machine would ever collect it.
    /// </summary>
    internal static void ReclaimLegacySourceDirectory(
        string legacyDirectory,
        Action<string> deleteDirectory)
    {
        if (!Directory.Exists(legacyDirectory))
            return;

        try
        {
            deleteDirectory(legacyDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort, exactly like generation pruning: a locked file leaves the space in use
            // rather than failing a synchronization that has already succeeded.
        }
    }

    private void PruneGenerationDirectories(string name, string? currentGeneration) =>
        PruneGenerationDirectories(
            _cache.GenerationsDirectoryFor(name),
            currentGeneration,
            Directory.EnumerateDirectories);

    internal static void PruneGenerationDirectories(
        string generationsDirectory,
        string? currentGeneration,
        Func<string, IEnumerable<string>> enumerateDirectories)
    {
        if (!Directory.Exists(generationsDirectory))
            return;

        IReadOnlyList<string> candidates;
        try
        {
            candidates = enumerateDirectories(generationsDirectory).ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return;
        }

        var currentDirectory = currentGeneration is null
            ? null
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(
                Path.Combine(generationsDirectory, currentGeneration)));
        foreach (var candidate in candidates)
        {
            var candidateDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
            if (currentDirectory is not null
                && string.Equals(
                    candidateDirectory,
                    currentDirectory,
                    OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase
                        : StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                DeleteDirectory(candidate);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Generation pruning is best-effort and never invalidates the current pointer.
            }
        }
    }

    /// <summary>
    /// Writes <see cref="LargeCheckoutSettings"/> into the staging repository. Runs before the
    /// checkout rather than after it, so the index that checkout writes is already the cheaper
    /// format. Idempotent, which is what lets it serve a fresh clone and a resumed tree alike.
    /// </summary>
    private async Task ConfigureLargeCheckoutAsync(
        string repositoryDirectory,
        CancellationToken cancellationToken)
    {
        foreach (var (key, value) in LargeCheckoutSettings)
        {
            await GitCommandRunner.RunAsync(
                repositoryDirectory,
                ["config", key, value],
                GitCommandKind.Quick,
                cancellationToken,
                _timeouts).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Claims the newest valid unpublished generation under the per-source lock. Renaming before
    /// validation is deliberate: on Windows it succeeds only after a terminated Git process has
    /// released every non-shareable handle that would also make immediate reuse unsafe.
    /// </summary>
    private async Task<ClaimedGeneration?> TryClaimResumableGenerationAsync(
        string name,
        SourceDefinition definition,
        string? currentGeneration,
        CancellationToken cancellationToken)
    {
        var generationsDirectory = _cache.GenerationsDirectoryFor(name);
        if (!Directory.Exists(generationsDirectory))
            return null;

        var currentDirectory = currentGeneration is null
            ? null
            : _cache.GenerationDirectoryFor(name, currentGeneration);
        foreach (var candidate in Directory
                     .EnumerateDirectories(generationsDirectory, ".*.tmp")
                     .Where(candidate => currentDirectory is null || !PathsEqual(candidate, currentDirectory))
                     .OrderByDescending(Directory.GetLastWriteTimeUtc)
                     .ToList())
        {
            var generation = Guid.NewGuid().ToString("N");
            var claimedDirectory = Path.Combine(
                generationsDirectory,
                $".{generation}{ClaimedGenerationSuffix}");
            await MoveDirectoryWhenReadyAsync(
                    candidate,
                    claimedDirectory,
                    _timeouts.Quick,
                    cancellationToken)
                .ConfigureAwait(false);

            var repositoryDirectory = Path.Combine(claimedDirectory, "repository");
            if (await IsResumableAsync(repositoryDirectory, definition, cancellationToken)
                    .ConfigureAwait(false))
            {
                return new ClaimedGeneration(generation, claimedDirectory);
            }

            TryDeleteDirectory(claimedDirectory);
        }

        return null;
    }

    /// <summary>
    /// A candidate is resumable only when it is a git repository whose origin is still the
    /// configured URL. A tree cloned from somewhere else would fail validation at the end of a long
    /// pipeline; rejecting it here costs one metadata read.
    /// </summary>
    private async Task<bool> IsResumableAsync(
        string candidate,
        SourceDefinition definition,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(Path.Combine(candidate, ".git")))
            return false;

        try
        {
            var origin = (await GitCommandRunner.RunAsync(
                candidate,
                ["config", "--get", "remote.origin.url"],
                GitCommandKind.Quick,
                cancellationToken,
                _timeouts).ConfigureAwait(false)).Trim();
            return OriginsMatch(origin, definition.Url);
        }
        catch (Exception exception) when (exception is InvalidOperationException or TimeoutException)
        {
            return false;
        }
    }

    internal static void TryDeleteDirectory(string path)
    {
        try
        {
            DeleteDirectory(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Abandoned and explicitly discarded generations are best-effort cache cleanup.
        }
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private sealed record ClaimedGeneration(string Generation, string Directory);

    private static async Task<string> SynchronizeRepositoryAsync(
        string repositoryDirectory,
        SourceDefinition definition,
        string target,
        IProgress<string>? progress,
        GitTimeouts timeouts,
        CancellationToken cancellationToken)
    {
        progress?.Report("sparse-checkout");
        await GitCommandRunner.RunAsync(
            repositoryDirectory,
            ["sparse-checkout", "set", .. definition.Sparse],
            GitCommandKind.Bulk,
            cancellationToken,
            timeouts).ConfigureAwait(false);
        progress?.Report("fetch");
        await GitCommandRunner.RunAsync(
            repositoryDirectory,
            ["fetch", "--depth", "1", "--quiet", "origin", target],
            GitCommandKind.Bulk,
            cancellationToken,
            timeouts).ConfigureAwait(false);
        progress?.Report("checkout");

        // Forced, because a resumed tree can lack files that an earlier checkout failed to create.
        // Git otherwise takes their absence for a local deletion and preserves it. The cache is
        // this server's own, so there are no local changes to lose.
        try
        {
            await GitCommandRunner.RunAsync(
                repositoryDirectory,
                ["checkout", "--force", "--detach", "--quiet", "FETCH_HEAD"],
                GitCommandKind.Bulk,
                cancellationToken,
                timeouts).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            if (await GitPathLimits.FindMissingLongPathsAsync(
                    repositoryDirectory,
                    definition.Sparse,
                    timeouts,
                    cancellationToken).ConfigureAwait(false) is SourcePathTooLongException tooLong)
            {
                throw tooLong;
            }

            throw;
        }

        progress?.Report("validate");
        var commit = (await GitCommandRunner.RunAsync(
            repositoryDirectory,
            ["rev-parse", "HEAD"],
            GitCommandKind.Quick,
            cancellationToken,
            timeouts).ConfigureAwait(false)).Trim();
        var origin = (await GitCommandRunner.RunAsync(
            repositoryDirectory,
            ["config", "--get", "remote.origin.url"],
            GitCommandKind.Quick,
            cancellationToken,
            timeouts).ConfigureAwait(false)).Trim();
        var status = await GitCommandRunner.RunAsync(
            repositoryDirectory,
            ["--no-optional-locks", "status", "--porcelain", "--untracked-files=all"],
            GitCommandKind.Walk,
            cancellationToken,
            timeouts).ConfigureAwait(false);
        if (await GitPathLimits.FindMissingLongPathsAsync(
                repositoryDirectory,
                definition.Sparse,
                timeouts,
                cancellationToken).ConfigureAwait(false) is { } missingFiles)
        {
            throw missingFiles;
        }

        if (!OriginsMatch(origin, definition.Url)
            || !string.IsNullOrWhiteSpace(status)
            || definition.Sparse.Any(path =>
                !Directory.Exists(Path.Combine(repositoryDirectory, path))
                && !File.Exists(Path.Combine(repositoryDirectory, path))))
        {
            throw new InvalidOperationException(IntegrityFailureMessage);
        }

        return commit;
    }

    private static bool IsConfiguredRef(SourceSyncState state, SourceDefinition definition) =>
        string.Equals(state.Ref, "pinned", StringComparison.Ordinal)
            ? string.Equals(state.Commit, definition.Pin, StringComparison.OrdinalIgnoreCase)
            : string.Equals(state.Ref, $"head:{definition.Head}", StringComparison.Ordinal);

    private async Task<SourceLock> AcquireLockAsync(string name, CancellationToken cancellationToken)
    {
        var key = Path.Combine(_cache.Root, name);
        var semaphore = SourceLocks.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var lockDirectory = Path.Combine(_cache.Root, ".locks");
            Directory.CreateDirectory(lockDirectory);
            var lockPath = Path.Combine(lockDirectory, name + ".lock");
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var stream = new FileStream(
                        lockPath,
                        FileMode.OpenOrCreate,
                        FileAccess.ReadWrite,
                        FileShare.None,
                        bufferSize: 1,
                        FileOptions.Asynchronous);
                    return new SourceLock(stream, semaphore);
                }
                catch (IOException)
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            semaphore.Release();
            throw;
        }
    }

    private sealed class SourceLock(FileStream stream, SemaphoreSlim semaphore) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            stream.Dispose();
            semaphore.Release();
            return ValueTask.CompletedTask;
        }
    }

    private static bool OriginsMatch(string actual, string configured)
    {
        if (Uri.TryCreate(actual, UriKind.Absolute, out var actualUri)
            && Uri.TryCreate(configured, UriKind.Absolute, out var configuredUri)
            && !actualUri.IsFile
            && !configuredUri.IsFile)
        {
            return string.Equals(
                actualUri.AbsoluteUri.TrimEnd('/'),
                configuredUri.AbsoluteUri.TrimEnd('/'),
                StringComparison.OrdinalIgnoreCase);
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(actual),
                Path.GetFullPath(configured),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return string.Equals(actual.TrimEnd('/'), configured.TrimEnd('/'), StringComparison.Ordinal);
        }
    }

    private static void DeleteDirectory(string path)
    {
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);

        Directory.Delete(path, recursive: true);
    }
}
