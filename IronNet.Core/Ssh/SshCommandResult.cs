namespace IronNet.Core.Ssh;

/// <summary>
/// Represents the result of an SSH command execution.
/// </summary>
public record SshCommandResult(string Output, string Error, int? ExitCode)
{
    public bool IsSuccess => ExitCode == 0;
}