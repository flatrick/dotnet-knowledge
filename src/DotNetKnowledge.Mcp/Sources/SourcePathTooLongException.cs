namespace DotNetKnowledge.Mcp.Sources;

/// <summary>
/// A synchronization failed because Git could not use a path of this length. It is an
/// <see cref="InvalidOperationException"/> like every other failed synchronization, so only a caller
/// that wants the path has to know about it.
/// </summary>
internal sealed class SourcePathTooLongException(string problem, string path)
    : InvalidOperationException(
        $"{problem} Example, {path.Length} characters: {path}. "
        + $"Set the {SourceCache.CacheEnvironmentVariable} environment variable to a shorter folder, "
        + "restart the server, and call sync_source again.")
{
    public string Path { get; } = path;
}
