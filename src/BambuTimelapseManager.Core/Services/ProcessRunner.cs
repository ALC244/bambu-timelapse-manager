using System.Diagnostics;
using System.Text;
using BambuTimelapseManager.Core.Parsing;

namespace BambuTimelapseManager.Core.Services;

public sealed record ProcessRequest(string FileName, IReadOnlyList<string> Arguments)
{
    public string? Input { get; init; }
    public override string ToString() => $"{FileName} ({Arguments.Count} arguments ; entrée masquée)";
}
public sealed record ProcessResult(int ExitCode, string Output, string Error);

public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken);
    Task<int> StreamAsync(ProcessRequest request, Func<string, Task> onLine, CancellationToken cancellationToken);
}

public sealed class ProcessRunner : IProcessRunner
{
    private static Process Create(ProcessRequest request)
    {
        var info = new ProcessStartInfo(request.FileName)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in request.Arguments) info.ArgumentList.Add(argument);
        return new Process { StartInfo = info };
    }

    private static void Stop(Process process)
    {
        try { process.StandardInput.Close(); } catch (Exception) { /* Already closed. */ }
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Create(request);
        process.Start();
        using var registration = cancellationToken.Register(() => Stop(process));
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            if (request.Input is not null) await process.StandardInput.WriteAsync(request.Input.AsMemory(), cancellationToken).ConfigureAwait(false);
            process.StandardInput.Close();
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return new(process.ExitCode, SecretRedactor.Redact(await stdout.ConfigureAwait(false)),
                SecretRedactor.Redact(await stderr.ConfigureAwait(false)));
        }
        finally { if (!process.HasExited) Stop(process); }
    }

    public async Task<int> StreamAsync(ProcessRequest request, Func<string, Task> onLine, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Create(request);
        process.Start();
        using var registration = cancellationToken.Register(() => Stop(process));
        async Task ReadAsync(StreamReader reader)
        {
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                await onLine(SecretRedactor.Redact(line)).ConfigureAwait(false);
        }
        try
        {
            await Task.WhenAll(ReadAsync(process.StandardOutput), ReadAsync(process.StandardError),
                process.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
            return process.ExitCode;
        }
        finally { Stop(process); }
    }
}
