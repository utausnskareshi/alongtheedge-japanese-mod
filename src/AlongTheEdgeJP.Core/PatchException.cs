namespace AlongTheEdgeJP.Core;

/// <summary>An expected failure whose message can be shown to the user as is (Japanese).</summary>
public sealed class PatchException : Exception
{
    public PatchException(string message)
        : base(message)
    {
    }

    public PatchException(string message, Exception inner)
        : base(message, inner)
    {
    }

    /// <summary>True when the failure was a permission problem (the UI then offers to restart as administrator).</summary>
    public bool AccessDenied { get; init; }
}
