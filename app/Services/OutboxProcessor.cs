using Microsoft.EntityFrameworkCore;
using Unbreakable.Authorization;
using Unbreakable.Data;
using Unbreakable.Models;

namespace Unbreakable.Services;

public class OutboxProcessor
{
    private readonly IServiceScopeFactory _scopes;
    private readonly Pdp _pdp;
    private readonly ILogger<OutboxProcessor> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public OutboxProcessor(IServiceScopeFactory scopes, Pdp pdp, ILogger<OutboxProcessor> logger)
    {
        _scopes = scopes;
        _pdp = pdp;
        _logger = logger;
    }

    public async Task ProcessPendingAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<UnbreakableContext>();

            var pending = await db.Outbox
                .Where(e => e.ProcessedAt == null)
                .OrderBy(e => e.Id)
                .Take(100)
                .ToListAsync(cancellationToken);

            foreach (var entry in pending)
            {
                try
                {
                    if (entry.Operation == OutboxEntry.Write)
                    {
                        await _pdp.WriteAsync(entry.MessageId, entry.Sender, entry.Recipient);
                    }
                    else
                    {
                        await _pdp.DeleteAsync(entry.MessageId, entry.Sender, entry.Recipient);
                    }

                    entry.ProcessedAt = DateTime.UtcNow;
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (Exception ex)
                {
                    entry.Attempts++;
                    await db.SaveChangesAsync(cancellationToken);
                    _logger.LogWarning("Outbox-rij {Id} nog niet verwerkt, poging {Attempts}: {Error}",
                        entry.Id, entry.Attempts, ex.Message);
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Outbox kon niet verwerkt worden: {Error}", ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }
}

public class OutboxWorker : BackgroundService
{
    private readonly OutboxProcessor _processor;

    public OutboxWorker(OutboxProcessor processor)
    {
        _processor = processor;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await _processor.ProcessPendingAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
