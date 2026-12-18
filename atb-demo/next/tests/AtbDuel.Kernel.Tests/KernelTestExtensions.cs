namespace AtbDuel.Kernel.Tests;

internal static class KernelTestExtensions
{
    /// <summary>Test convenience: submit an empty plan (skip action).</summary>
    public static bool CompletePendingAction(this KernelMatch match)
        => match.SubmitPlan(KernelPlan.Empty).Accepted;
}
