using System.Diagnostics;
using System.Text;

namespace DotNetKnowledge.Mcp.Sources;

internal sealed class GitCommandRunner
{
    public static async Task<string> RunAsync(
        string? workingDirectory,
        IReadOnlyList<string> arguments,
        GitCommandKind kind,
        CancellationToken cancellationToken,
        GitTimeouts? timeouts = null)
    {
        var ceiling = (timeouts ?? GitTimeouts.Default).For(kind);
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "git",
                WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,

                // Git writes paths as UTF-8. The default is the console code page, which on Windows
                // turns a non-ASCII file name into one that does not exist.
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,

                // Git blocks during process startup when it inherits a piped stdin handle from a
                // parent whose own streams are pipes — which is what an MCP client creates. Even
                // `git --version` hangs. Redirecting is what fixes it; the stream is closed below
                // so no future invocation can block on a handle that never reaches end of file.
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };

        // Git for Windows refuses any path of 260 characters or more unless core.longpaths is set,
        // whatever the Windows LongPathsEnabled setting says, and the cache reaches that length in
        // an ordinary user profile. `-c` applies to this process and to the git processes it
        // starts, and writes no configuration file.
        if (OperatingSystem.IsWindows())
        {
            process.StartInfo.ArgumentList.Add("-c");
            process.StartInfo.ArgumentList.Add("core.longpaths=true");
        }

        foreach (var argument in arguments)
            process.StartInfo.ArgumentList.Add(argument);

        process.StartInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        process.StartInfo.Environment["GCM_INTERACTIVE"] = "Never";

        try
        {
            process.Start();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new InvalidOperationException("Could not start git. Install Git and ensure it is on PATH.", exception);
        }

        process.StandardInput.Close();

        using var expiry = new CancellationTokenSource(ceiling);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, expiry.Token);
        var stdoutTask = process.StandardOutput.ReadToEndAsync(linked.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(linked.Token);

        // The caller's cancellation and an expired tier both surface as OperationCanceledException.
        // Only the second is a fault worth naming; the first is the caller getting what it asked
        // for. Both outcomes must kill the tree, so the decision is factored rather than repeated.
        void KillIfRunning()
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }

        bool TierExpired() =>
            expiry.IsCancellationRequested && !cancellationToken.IsCancellationRequested;

        TimeoutException Expired() =>
            new($"git {string.Join(' ', arguments)} exceeded its {ceiling.TotalSeconds:0.##}s "
                + $"{kind} timeout and was terminated.");

        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            KillIfRunning();
            if (TierExpired())
                throw Expired();
            throw;
        }

        string stdout;
        string stderr;
        try
        {
            stdout = await stdoutTask.ConfigureAwait(false);
            stderr = await stderrTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // git itself exited inside its ceiling, but a descendant inherited the redirected pipes
            // and kept them open, so the reads outlived the process.
            KillIfRunning();
            if (TierExpired())
                throw Expired();
            throw;
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"git {string.Join(' ', arguments)} exited with {process.ExitCode}: {stderr.Trim()}");
        }

        return stdout;
    }
}
