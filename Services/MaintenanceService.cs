using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Models;

namespace EventBookingManagementSystem.Services
{
    /// <summary>
    /// Periodic housekeeping: releases expired seat holds, expires stale manual-booking requests,
    /// closes expired waiting-list offers, re-offers released seats and completes past events.
    /// Runs every 30 seconds in-process; safe to run concurrently because every step is idempotent.
    /// </summary>
    public class MaintenanceService
    {
        private readonly DapperContext _context;
        private readonly WaitlistService _waitlist;
        private readonly ILogger<MaintenanceService> _logger;

        public MaintenanceService(DapperContext context, WaitlistService waitlist, ILogger<MaintenanceService> logger)
        {
            _context = context;
            _waitlist = waitlist;
            _logger = logger;
        }

        public async Task RunOnceAsync(CancellationToken cancellationToken = default)
        {
            await ExpireSeatHoldsAsync(cancellationToken);
            await ExpireManualRequestsAsync(cancellationToken);
            await ExpireWaitlistClaimsAsync(cancellationToken);
            await CompletePastEventsAsync(cancellationToken);
            await PurgeSessionsAsync(cancellationToken);
        }

        private async Task ExpireSeatHoldsAsync(CancellationToken cancellationToken)
        {
            using var connection = await _context.OpenAsync(cancellationToken);

            var expired = (await connection.QueryAsync<BookingRow>(@"
                SELECT Id, EventId FROM EventBooking
                WHERE Status = 'PendingPayment' AND HoldExpiresAt IS NOT NULL AND HoldExpiresAt < GETDATE();")).ToList();
            if (expired.Count == 0) return;

            foreach (var booking in expired)
            {
                await connection.ExecuteAsync(@"
                    UPDATE EventBooking SET Status = 'Expired', CancelledAt = GETDATE(), AmountDue = 0,
                           PaymentStatus = 'Cancelled',
                           CancellationReason = 'Seat hold expired before payment.'
                    WHERE Id = @Id AND Status = 'PendingPayment';", new { booking.Id });

                await connection.ExecuteAsync(@"
                    UPDATE Seats SET Status = 'Available', BookingId = NULL, HeldUntil = NULL, UpdatedAt = GETDATE()
                    WHERE BookingId = @BookingId AND Status = 'Held';", new { BookingId = booking.Id });

                await connection.ExecuteAsync(@"
                    UPDATE WaitlistEntries SET Status = 'Expired'
                    WHERE OfferedBookingId = @BookingId AND Status = 'Converted';",
                    new { BookingId = booking.Id });
            }

            _logger.LogInformation("Released {Count} expired seat hold(s).", expired.Count);

            foreach (var eventId in expired.Select(b => b.EventId).Distinct())
            {
                await _waitlist.NotifyAvailableSeatsAsync(eventId);
            }
        }

        private async Task ExpireManualRequestsAsync(CancellationToken cancellationToken)
        {
            using var connection = await _context.OpenAsync(cancellationToken);

            var stale = (await connection.QueryAsync<BookingRow>(@"
                SELECT Id, EventId FROM EventBooking
                WHERE Status = 'PendingApproval'
                  AND HoldExpiresAt IS NOT NULL
                  AND HoldExpiresAt < DATEADD(HOUR, -12, GETDATE());")).ToList();
            if (stale.Count == 0) return;

            foreach (var booking in stale)
            {
                await connection.ExecuteAsync(@"
                    UPDATE EventBooking SET Status = 'Cancelled', CancelledAt = GETDATE(), AmountDue = 0,
                           PaymentStatus = 'Cancelled',
                           CancellationReason = 'Manual booking request expired before approval.'
                    WHERE Id = @Id AND Status = 'PendingApproval';", new { booking.Id });

                await connection.ExecuteAsync(@"
                    UPDATE Seats SET Status = 'Available', BookingId = NULL, HeldUntil = NULL, UpdatedAt = GETDATE()
                    WHERE BookingId = @BookingId AND Status = 'Held';", new { BookingId = booking.Id });

                await connection.ExecuteAsync(@"
                    UPDATE WaitlistEntries SET Status = 'Expired'
                    WHERE OfferedBookingId = @BookingId AND Status = 'Converted';",
                    new { BookingId = booking.Id });
            }

            foreach (var eventId in stale.Select(b => b.EventId).Distinct())
            {
                await _waitlist.NotifyAvailableSeatsAsync(eventId);
            }
        }

        private async Task ExpireWaitlistClaimsAsync(CancellationToken cancellationToken)
        {
            var affected = await _waitlist.ExpireClaimsAsync();
            if (affected > 0) _logger.LogInformation("Expired waiting-list claims for {Count} event(s).", affected);
        }

        private async Task CompletePastEventsAsync(CancellationToken cancellationToken)
        {
            using var connection = await _context.OpenAsync(cancellationToken);
            await connection.ExecuteAsync(@"
                UPDATE Events SET Status = 'Completed', UpdatedAt = GETDATE()
                WHERE Status IN ('Published','Unpublished')
                  AND EventDate < DATEADD(HOUR, -6, GETDATE())
                  AND IsDeleted = 0;");
        }

        private async Task PurgeSessionsAsync(CancellationToken cancellationToken)
        {
            using var connection = await _context.OpenAsync(cancellationToken);
            await connection.ExecuteAsync(
                "DELETE FROM UserSessions WHERE ExpiresAt < DATEADD(DAY, -2, GETDATE());");
        }
    }

    public class MaintenanceWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<MaintenanceWorker> _logger;
        private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

        public MaintenanceWorker(IServiceScopeFactory scopeFactory, ILogger<MaintenanceWorker> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Give the web host a moment to finish startup before the first pass.
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var maintenance = scope.ServiceProvider.GetRequiredService<MaintenanceService>();
                    await maintenance.RunOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Background maintenance pass failed.");
                }

                try
                {
                    await Task.Delay(Interval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}
