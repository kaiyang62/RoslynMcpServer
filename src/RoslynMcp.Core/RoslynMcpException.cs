namespace RoslynMcp.Core;

/// <summary>
/// An expected failure whose message is safe and useful to show to the agent
/// (for example "symbol not found"), as opposed to a bug.
/// </summary>
public class RoslynMcpException : Exception
{
    public RoslynMcpException()
    {
    }

    public RoslynMcpException(string message)
        : base(message)
    {
    }

    public RoslynMcpException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class WorkspaceNotLoadedException : RoslynMcpException
{
    public WorkspaceNotLoadedException()
        : base("No solution is loaded. Call load_solution with a .sln, .slnx, .slnf or .csproj path.")
    {
    }

    public WorkspaceNotLoadedException(string message)
        : base(message)
    {
    }

    public WorkspaceNotLoadedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
