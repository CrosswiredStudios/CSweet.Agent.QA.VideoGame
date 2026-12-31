using CSweet.Agent.SDK;

namespace CSweet.Agent.QA.VideoGame;

public sealed partial class SpecialistAgent : IAgentActivationHandler
{
    internal Func<CancellationToken, Task<bool>> CheckBrowserRoute { get; init; } = LocalQaBrowser.CheckLoopbackAsync;

    async Task IAgentActivationHandler.OnActivatedAsync(AgentActivationContext activation,
        AgentRuntimeContext context, CancellationToken cancellationToken)
    {
        bool available;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try { available = await CheckBrowserRoute(deadline.Token); }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is InvalidOperationException or IOException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or OperationCanceledException or InvalidDataException)
        {
            available = false;
        }
        cancellationToken.ThrowIfCancellationRequested();
        await RuntimeChecks.PublishAsync(activation, [new("vite-clean-checkout-v2", available)], context, cancellationToken);
    }
}
