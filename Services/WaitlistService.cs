using System.Data;
using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;

namespace EventBookingManagementSystem.Services
{
    /// <summary>
    /// Intelligent waiting list.
    /// Priority is a single sortable score: earlier registrations rank higher and smaller
    /// parties receive a small boost so freed seats get filled with the fewest wasted seats.
    /// Because notified customers do not hold seats until they claim, the notification pass
    /// subtracts already-offered seats so the same seat is never promised twice.
    /// </summary>
    public class WaitlistService
    {
        public const int ClaimWindowMinutes = 30;

        private readonly DapperContext _context;
        private readonly BookingService _bookings;
        private readonly NotificationService _notifications;

        public WaitlistService(DapperContext context, BookingService bookings, NotificationService notifications)
        {
            _context = context;
            _bookings = bookings;
            _notifications = notifications;
        }

        private const string EntrySelect = @"
            SELECT w.Id, w.EventId, w.UserId, w.SeatsRequested, w.SectionPreference, w.PriorityScore,
                   w.Status, w.JoinedAt, w.NotifiedAt, w.ClaimExpiresAt, w.OfferedBookingId, w.Notes,
                   e.EventName, e.EventDate, u.FullName AS CustomerName, u.Email AS CustomerEmail, u.Phone AS CustomerPhone,
                   ROW_NUMBER() OVER (PARTITION BY w.EventId
                                      ORDER BY CASE WHEN w.Status IN ('Waiting','Notified') THEN 0 ELSE 1 END,
                                               w.PriorityScore DESC, w.JoinedAt ASC) AS Position
            FROM WaitlistEntries w
            INNER JOIN Events e ON e.EventId = w.EventId
            INNER JOIN userinfo u ON u.Id = w.UserId";

        public async Task<WaitlistEntryDto> JoinAsync(int userId, int eventId, WaitlistJoinRequest request)
        {
            if (request.SeatsRequested <= 0)
                throw new ApiException("Please request at least one seat.", 400, "INVALID_SEATS");

            using var connection = await _context.OpenAsync();

            var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                "SELECT * FROM Events WHERE EventId = @EventId AND IsDeleted = 0", new { EventId = eventId })
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");

            if (!eventRow.WaitlistEnabled)
                throw new ApiException("The waiting list is not enabled for this event.", 409, "WAITLIST_DISABLED");
            if (eventRow.Status != "Published" || eventRow.EventDate <= DateTime.Now)
                throw new ApiException("This event is not open for booking.", 409, "BOOKING_CLOSED");
            if (request.SeatsRequested > eventRow.MaxSeatsPerBooking)
                throw new ApiException($"The waiting list accepts at most {eventRow.MaxSeatsPerBooking} seats per request.",
                    400, "SEAT_LIMIT");

            var available = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM Seats WHERE EventId = @EventId AND Status = 'Available'", new { EventId = eventId });
            if (available >= request.SeatsRequested)
                throw new ApiException($"Seats are available right now ({available} remaining). Please book directly.",
                    409, "WAITLIST_NOT_NEEDED");

            var active = await connection.ExecuteScalarAsync<int?>(@"
                SELECT TOP 1 Id FROM WaitlistEntries
                WHERE EventId = @EventId AND UserId = @UserId AND Status IN ('Waiting','Notified');",
                new { EventId = eventId, UserId = userId });
            if (active.HasValue)
                throw new ApiException("You are already on the waiting list for this event.", 409, "ALREADY_WAITING");

            var waitSeconds = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
            var score = (decimal)(2_000_000_000 - waitSeconds) + (100 - Math.Min(request.SeatsRequested, 20) * 3);

            var id = await connection.ExecuteScalarAsync<int>(@"
                INSERT INTO WaitlistEntries
                    (EventId, UserId, SeatsRequested, SectionPreference, PriorityScore, Status, JoinedAt)
                VALUES (@EventId, @UserId, @Seats, @Section, @Score, 'Waiting', GETDATE());
                SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new
                {
                    EventId = eventId, UserId = userId, Seats = request.SeatsRequested,
                    Section = string.IsNullOrWhiteSpace(request.SectionPreference) ? null : request.SectionPreference.Trim(),
                    Score = score
                });

            await BookingService.AuditAsync(connection, null, userId, "WAITLIST_JOINED", "Event",
                eventId.ToString(), $"{request.SeatsRequested} seat(s) requested.");

            var entry = (await GetEntriesAsync(eventId, null)).First(e => e.Id == id);

            await _notifications.SendAsync(userId, eventId, null, new[] { "InApp", "Email" },
                "You joined the waiting list",
                $"You are number {entry.Position} on the waiting list for {eventRow.EventName} " +
                $"({request.SeatsRequested} seat(s)). We will email/SMS you as soon as seats are released.");

            return entry;
        }

        public async Task<List<WaitlistEntryDto>> GetMineAsync(int userId)
        {
            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<WaitlistRow>($"{EntrySelect} WHERE w.UserId = @UserId ORDER BY w.Id DESC",
                new { UserId = userId });
            return rows.Select(Map).ToList();
        }

        public async Task<List<WaitlistEntryDto>> GetForEventAsync(int eventId, CurrentUser viewer)
        {
            using var connection = await _context.OpenAsync();
            var organizer = await connection.ExecuteScalarAsync<int?>(
                "SELECT OrganizerId FROM Events WHERE EventId = @EventId", new { EventId = eventId });
            if (organizer is null) throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
            if (!viewer.IsAdmin && organizer != viewer.Id)
                throw new ApiException("You can only manage the waiting list for your own events.", 403, "FORBIDDEN");

            return await GetEntriesAsync(eventId, null);
        }

        private async Task<List<WaitlistEntryDto>> GetEntriesAsync(int eventId, IDbConnection? connection)
        {
            var own = connection is null;
            connection ??= await _context.OpenAsync();
            try
            {
                var rows = await connection.QueryAsync<WaitlistRow>(
                    $"{EntrySelect} WHERE w.EventId = @EventId ORDER BY w.PriorityScore DESC, w.JoinedAt ASC",
                    new { EventId = eventId });
                return rows.Select(Map).ToList();
            }
            finally
            {
                if (own) connection.Dispose();
            }
        }

        private static WaitlistEntryDto Map(WaitlistRow w) => new(
            w.Id, w.EventId, w.EventName ?? "", w.EventDate ?? DateTime.Now, w.UserId, w.CustomerName ?? "",
            w.CustomerEmail ?? "", w.CustomerPhone, w.SeatsRequested, w.SectionPreference, w.PriorityScore,
            w.Status, w.JoinedAt, w.NotifiedAt, w.ClaimExpiresAt, w.OfferedBookingId, w.Position);

        public async Task<BookingDto> ClaimAsync(int entryId, int userId)
        {
            using var connection = await _context.OpenAsync();
            var entry = await connection.QueryFirstOrDefaultAsync<WaitlistRow>(
                "SELECT * FROM WaitlistEntries WHERE Id = @Id", new { Id = entryId })
                ?? throw new ApiException("Waiting list entry not found.", 404, "ENTRY_NOT_FOUND");

            if (entry.UserId != userId) throw new ApiException("This waiting list entry belongs to another customer.", 403, "FORBIDDEN");
            if (entry.Status == "Converted") throw new ApiException("You already claimed this offer.", 409, "ALREADY_CLAIMED");
            if (entry.Status is not ("Waiting" or "Notified"))
                throw new ApiException($"This waiting list entry is {entry.Status.ToLowerInvariant()}.", 409, "ENTRY_CLOSED");
            if (entry.Status == "Notified" && entry.ClaimExpiresAt.HasValue && entry.ClaimExpiresAt < DateTime.Now)
            {
                await connection.ExecuteAsync(
                    "UPDATE WaitlistEntries SET Status = 'Expired' WHERE Id = @Id AND Status = 'Notified'", new { Id = entryId });
                throw new ApiException("Your claim window expired. You have been moved to the end of the queue.",
                    409, "CLAIM_EXPIRED");
            }

            try
            {
                var booking = await _bookings.CreateBookingAsync(userId,
                    new HoldRequest(entry.EventId, entry.SeatsRequested, entry.SectionPreference),
                    "PendingPayment", "Waitlist", null);

                await connection.ExecuteAsync(@"
                    UPDATE WaitlistEntries SET Status = 'Converted', OfferedBookingId = @BookingId
                    WHERE Id = @Id;", new { BookingId = booking.Id, Id = entryId });

                await _notifications.SendAsync(userId, entry.EventId, booking.Id, new[] { "InApp", "Email" },
                    "Seats claimed from the waiting list",
                    $"Your seats are held for {booking.HoldExpiresAt:hh:mm tt}. Complete payment to confirm booking {booking.BookingCode}.");

                return booking;
            }
            catch (ApiException ex) when (ex.Code == "SOLD_OUT")
            {
                await connection.ExecuteAsync(
                    "UPDATE WaitlistEntries SET Status = 'Waiting', NotifiedAt = NULL, ClaimExpiresAt = NULL WHERE Id = @Id AND Status = 'Notified'",
                    new { Id = entryId });
                throw new ApiException("Those seats were taken by another customer. You are still on the waiting list.", 409, "SOLD_OUT");
            }
        }

        public async Task CancelAsync(int entryId, int userId)
        {
            using var connection = await _context.OpenAsync();
            var rows = await connection.ExecuteAsync(@"
                UPDATE WaitlistEntries SET Status = 'Cancelled'
                WHERE Id = @Id AND UserId = @UserId AND Status IN ('Waiting','Notified');",
                new { Id = entryId, UserId = userId });
            if (rows == 0) throw new ApiException("Waiting list entry not found or already closed.", 404, "ENTRY_NOT_FOUND");
        }

        /// <summary>Offers newly available seats to the highest-priority waiting customers.</summary>
        public async Task<int> NotifyAvailableSeatsAsync(int eventId)
        {
            var notified = 0;

            using var connection = await _context.OpenAsync();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            List<WaitlistRow> toNotify;
            EventRow? eventRow;
            try
            {
                eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                    "SELECT * FROM Events WHERE EventId = @EventId", new { EventId = eventId }, transaction);
                if (eventRow is null) { transaction.Rollback(); return 0; }
                if (eventRow.Status is "Cancelled" or "Completed") { transaction.Rollback(); return 0; }

                var available = await connection.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM Seats WHERE EventId = @EventId AND Status = 'Available'",
                    new { EventId = eventId }, transaction);

                var entries = (await connection.QueryAsync<WaitlistRow>(@"
                    SELECT * FROM WaitlistEntries WITH (UPDLOCK, HOLDLOCK)
                    WHERE EventId = @EventId AND Status IN ('Waiting','Notified')
                    ORDER BY PriorityScore DESC, JoinedAt ASC", new { EventId = eventId }, transaction)).ToList();

                var offered = entries.Where(e => e.Status == "Notified" &&
                                                  (!e.ClaimExpiresAt.HasValue || e.ClaimExpiresAt >= DateTime.Now))
                                     .Sum(e => e.SeatsRequested);

                var effective = available - offered;
                toNotify = new List<WaitlistRow>();

                foreach (var entry in entries.Where(e => e.Status == "Waiting"))
                {
                    if (effective < entry.SeatsRequested) continue;

                    await connection.ExecuteAsync(@"
                        UPDATE WaitlistEntries
                        SET Status = 'Notified', NotifiedAt = GETDATE(), ClaimExpiresAt = @ExpiresAt
                        WHERE Id = @Id AND Status = 'Waiting';",
                        new { ExpiresAt = DateTime.Now.AddMinutes(ClaimWindowMinutes), Id = entry.Id }, transaction);

                    entry.Status = "Notified";
                    entry.ClaimExpiresAt = DateTime.Now.AddMinutes(ClaimWindowMinutes);
                    toNotify.Add(entry);
                    effective -= entry.SeatsRequested;
                    notified++;
                }

                transaction.Commit();
            }
            catch
            {
                if (transaction.Connection is not null) transaction.Rollback();
                throw;
            }

            foreach (var entry in toNotify)
            {
                await _notifications.SendAsync(entry.UserId, eventId, null, new[] { "Email", "SMS", "InApp" },
                    $"Seats available - {eventRow!.EventName}",
                    $"Good news! {entry.SeatsRequested} seat(s) are available for {eventRow.EventName}. " +
                    $"Claim them within {ClaimWindowMinutes} minutes from your waiting list page before the offer expires.");
            }

            return notified;
        }

        public async Task<int> ExpireClaimsAsync()
        {
            using var connection = await _context.OpenAsync();
            var eventIds = (await connection.QueryAsync<int>(@"
                SELECT DISTINCT EventId FROM WaitlistEntries
                WHERE Status = 'Notified' AND ClaimExpiresAt IS NOT NULL AND ClaimExpiresAt < GETDATE();")).ToList();

            if (eventIds.Count == 0) return 0;

            await connection.ExecuteAsync(@"
                UPDATE WaitlistEntries SET Status = 'Expired'
                WHERE Status = 'Notified' AND ClaimExpiresAt IS NOT NULL AND ClaimExpiresAt < GETDATE();");

            foreach (var eventId in eventIds)
            {
                await NotifyAvailableSeatsAsync(eventId);
            }

            return eventIds.Count;
        }

        public async Task<WaitlistEntryDto> PrioritizeAsync(int entryId, CurrentUser reviewer)
        {
            using var connection = await _context.OpenAsync();
            var entry = await LoadEntryAsync(connection, entryId);
            EnsureOwner(reviewer, entry.OrganizerId);
            if (entry.Status is not ("Waiting" or "Notified"))
                throw new ApiException("Only active waiting list entries can be prioritised.", 409, "ENTRY_CLOSED");

            var max = await connection.ExecuteScalarAsync<decimal?>(@"
                SELECT MAX(PriorityScore) FROM WaitlistEntries
                WHERE EventId = @EventId AND Status IN ('Waiting','Notified');",
                new { entry.EventId }) ?? 0;

            await connection.ExecuteAsync(
                "UPDATE WaitlistEntries SET PriorityScore = @Score WHERE Id = @Id",
                new { Score = max + 1_000_000m, Id = entryId });

            await BookingService.AuditAsync(connection, null, reviewer.Id, "WAITLIST_PRIORITISED",
                "WaitlistEntry", entryId.ToString(), $"Moved to the front of event {entry.EventId}'s queue.");

            return (await GetEntriesAsync(entry.EventId, null)).First(e => e.Id == entryId);
        }

        public async Task RemoveAsync(int entryId, CurrentUser reviewer, string? reason = null)
        {
            using var connection = await _context.OpenAsync();
            var entry = await LoadEntryAsync(connection, entryId);
            EnsureOwner(reviewer, entry.OrganizerId);
            if (entry.Status is "Converted" or "Cancelled" or "Removed")
                throw new ApiException($"This entry is already {entry.Status.ToLowerInvariant()}.", 409, "ENTRY_CLOSED");

            await connection.ExecuteAsync(
                "UPDATE WaitlistEntries SET Status = 'Removed', Notes = @Notes WHERE Id = @Id",
                new { Notes = reason, Id = entryId });

            await _notifications.SendAsync(entry.UserId, entry.EventId, null, new[] { "InApp", "Email" },
                "Waiting list entry closed",
                $"Your waiting list entry for {entry.EventName} has been closed by the organizer." +
                (string.IsNullOrWhiteSpace(reason) ? "" : $" Reason: {reason}"));
        }

        public async Task<WaitlistEntryDto> NotifySpecificAsync(int entryId, CurrentUser reviewer)
        {
            using var connection = await _context.OpenAsync();
            var entry = await LoadEntryAsync(connection, entryId);
            EnsureOwner(reviewer, entry.OrganizerId);
            if (entry.Status != "Waiting")
                throw new ApiException("Only customers still waiting can be notified.", 409, "ENTRY_NOT_WAITING");

            var available = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM Seats WHERE EventId = @EventId AND Status = 'Available'",
                new { entry.EventId });
            if (available < entry.SeatsRequested)
                throw new ApiException($"Only {available} seat(s) are available; this customer needs {entry.SeatsRequested}.",
                    409, "NOT_ENOUGH_SEATS");

            await connection.ExecuteAsync(@"
                UPDATE WaitlistEntries SET Status = 'Notified', NotifiedAt = GETDATE(),
                       ClaimExpiresAt = @ExpiresAt WHERE Id = @Id;",
                new { ExpiresAt = DateTime.Now.AddMinutes(ClaimWindowMinutes), Id = entryId });

            await _notifications.SendAsync(entry.UserId, entry.EventId, null, new[] { "Email", "SMS", "InApp" },
                $"Seats available - {entry.EventName}",
                $"{entry.SeatsRequested} seat(s) are now available for {entry.EventName}. " +
                $"Claim them within {ClaimWindowMinutes} minutes from your waiting list page.");

            return (await GetEntriesAsync(entry.EventId, null)).First(e => e.Id == entryId);
        }

        private async Task<WaitlistRow> LoadEntryAsync(IDbConnection connection, int entryId)
        {
            return await connection.QueryFirstOrDefaultAsync<WaitlistRow>(@"
                SELECT w.*, e.OrganizerId, e.EventName, e.EventDate
                FROM WaitlistEntries w
                INNER JOIN Events e ON e.EventId = w.EventId
                WHERE w.Id = @Id", new { Id = entryId })
                ?? throw new ApiException("Waiting list entry not found.", 404, "ENTRY_NOT_FOUND");
        }

        private static void EnsureOwner(CurrentUser reviewer, int? organizerId)
        {
            if (reviewer.IsAdmin) return;
            if (organizerId != reviewer.Id)
                throw new ApiException("You can only manage the waiting list for your own events.", 403, "FORBIDDEN");
        }
    }
}
