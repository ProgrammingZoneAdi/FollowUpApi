using System.Threading.Channels;

namespace FollowUpApi.Domain.Managers;

// A bounded, best-effort dispatch queue keeps public response timing independent of account existence.
// A restart can discard pending requests; the generic UI permits requesting a fresh link.
public sealed class RecoveryQueue : BackgroundService
{
    private readonly Channel<string> _requests = Channel.CreateBounded<string>(100);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<RecoveryQueue> _logger;
    public RecoveryQueue(IServiceScopeFactory scopes, ILogger<RecoveryQueue> logger) { _scopes = scopes; _logger = logger; }
    public bool Enqueue(string email) => _requests.Writer.TryWrite(email);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var email in _requests.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AccountRecoveryManager>().IssueResetAsync(email, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { _logger.LogError("Recovery dispatch failed. Check delivery configuration and database availability; no token or identity is logged."); }
        }
    }
}
