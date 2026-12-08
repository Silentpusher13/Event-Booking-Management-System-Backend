using System.Data;
using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;

namespace EventBookingManagementSystem.Services
{
    /// <summary>
    /// Organizer-side event management: create/update, publish/unpublish, postpone, cancel and
    /// delete. Seat maps are generated atomically with the event so an event is never published
    /// without inventory. Deleting an event with live bookings is refused; an administrator may
    /// force it, which first cancels the event and refunds every affected customer.
    /// </summary>
    public class OrganizerEventService
    {
        private readonly DapperContext _context;
        private readonly SeatMapService _seatMap;
        private readonly EventService _events;
        private readonly NotificationService _notifications;
        private readonly CancellationService _cancellations;

        public OrganizerEventService(DapperContext context, SeatMapService seatMap, EventService events,
            NotificationService notifications, CancellationService cancellations)
        {
            _context = context;
            _seatMap = seatMap;
            _events = events;
            _notifications = notifications;
            _cancellations = cancellations;
        }

        public async Task<List<EventSummaryDto>> GetMineAsync(CurrentUser organizer)
        {
            var rows = await _events.GetEventsAsync(organizerId: organizer.IsAdmin ? null : organizer.Id,
                includeUnpublished: true, limit: 300);
            return rows.Select(EventService.MapSummary).ToList();
        }

        public async Task<EventDetailDto> CreateAsync(CurrentUser organizer, EventUpsertRequest request,
            string? bannerPath)
        {
            ValidateEvent(request);
            var eventDate = request.EventDate!.Value;
            if (eventDate <= DateTime.Now && request.TotalSeats > 0)
                throw new ApiException("The event date must be in the future.", 400, "INVALID_DATE");

            using var connection = await _context.OpenAsync();
            using var transaction = connection.BeginTransaction();

            try
            {
                var eventId = await connection.ExecuteScalarAsync<int>(@"
                    INSERT INTO Events
                        (OrganizerId, EventName, Description, Category, EventDate, EndDate, DoorsOpenAt, Location,
                         Venue, Address, TicketPrice, PhotoPath, BannerPath, Status, TotalSeats, SeatsPerRow,
                         MaxSeatsPerBooking, ReservationHoldMinutes, WaitlistEnabled, CancellationDeadlineHours,
                         CreatedAt)
                    VALUES
                        (@OrganizerId, @EventName, @Description, @Category, @EventDate, @EndDate, @DoorsOpenAt, @Location,
                         @Venue, @Address, @TicketPrice, @BannerPath, @BannerPath, 'Draft', @TotalSeats, @SeatsPerRow,
                         @MaxSeatsPerBooking, @ReservationHoldMinutes, @WaitlistEnabled, @CancellationDeadlineHours,
                         GETDATE());
                    SELECT CAST(SCOPE_IDENTITY() AS INT);", new
                {
                    OrganizerId = organizer.Id,
                    request.EventName,
                    request.Description,
                    request.Category,
                    EventDate = eventDate,
                    request.EndDate,
                    DoorsOpenAt = (DateTime?)null,
                    request.Location,
                    request.Venue,
                    request.Address,
                    request.TicketPrice,
                    BannerPath = bannerPath,
                    request.TotalSeats,
                    SeatsPerRow = Math.Max(1, request.SeatsPerRow),
                    MaxSeatsPerBooking = Math.Clamp(request.MaxSeatsPerBooking, 1, 20),
                    ReservationHoldMinutes = Math.Clamp(request.ReservationHoldMinutes, 5, 120),
                    request.WaitlistEnabled,
                    CancellationDeadlineHours = Math.Max(0, request.CancellationDeadlineHours)
                }, transaction);

                await _seatMap.GenerateAsync(connection, transaction, eventId, request.TotalSeats,
                    Math.Max(1, request.SeatsPerRow), request.SectionsJson);

                await BookingService.AuditAsync(connection, transaction, organizer.Id, "EVENT_CREATED",
                    "Event", eventId.ToString(), request.EventName);

                transaction.Commit();

                var detail = await _events.GetEventDetailAsync(eventId)
                    ?? throw new ApiException("Event was created but could not be loaded.", 500, "READ_FAILED");
                return detail;
            }
            catch
            {
                if (transaction.Connection is not null) transaction.Rollback();
                throw;
            }
        }

        public async Task<EventDetailDto> UpdateAsync(int eventId, CurrentUser actor, EventUpsertRequest request,
            string? bannerPath)
        {
            ValidateEvent(request);

            using var connection = await _context.OpenAsync();
            var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                "SELECT * FROM Events WHERE EventId = @EventId AND IsDeleted = 0", new { EventId = eventId })
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
            EnsureOwner(actor, eventRow.OrganizerId);

            if (eventRow.Status == "Cancelled")
                throw new ApiException("A cancelled event can no longer be edited.", 409, "EVENT_CANCELLED");

            var capacityChanged = eventRow.TotalSeats != request.TotalSeats || eventRow.SeatsPerRow != request.SeatsPerRow;
            if (capacityChanged)
            {
                var bookingCount = await connection.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM EventBooking WHERE EventId = @EventId", new { EventId = eventId });
                if (bookingCount > 0)
                    throw new ApiException("Seat capacity cannot be changed after bookings exist. Create a new event instead.",
                        409, "CAPACITY_LOCKED");
            }

            using var transaction = connection.BeginTransaction();
            try
            {
                await connection.ExecuteAsync(@"
                    UPDATE Events SET
                        EventName = @EventName, Description = @Description, Category = @Category,
                        EventDate = @EventDate, EndDate = @EndDate, Location = @Location, Venue = @Venue,
                        Address = @Address, TicketPrice = @TicketPrice,
                        BannerPath = COALESCE(@BannerPath, BannerPath),
                        PhotoPath = COALESCE(@BannerPath, PhotoPath),
                        TotalSeats = @TotalSeats, SeatsPerRow = @SeatsPerRow,
                        MaxSeatsPerBooking = @MaxSeatsPerBooking,
                        ReservationHoldMinutes = @ReservationHoldMinutes,
                        WaitlistEnabled = @WaitlistEnabled,
                        CancellationDeadlineHours = @CancellationDeadlineHours,
                        UpdatedAt = GETDATE()
                    WHERE EventId = @EventId;", new
                {
                    request.EventName,
                    request.Description,
                    request.Category,
                    EventDate = request.EventDate!.Value,
                    request.EndDate,
                    request.Location,
                    request.Venue,
                    request.Address,
                    request.TicketPrice,
                    BannerPath = bannerPath,
                    request.TotalSeats,
                    SeatsPerRow = Math.Max(1, request.SeatsPerRow),
                    MaxSeatsPerBooking = Math.Clamp(request.MaxSeatsPerBooking, 1, 20),
                    ReservationHoldMinutes = Math.Clamp(request.ReservationHoldMinutes, 5, 120),
                    request.WaitlistEnabled,
                    CancellationDeadlineHours = Math.Max(0, request.CancellationDeadlineHours),
                    EventId = eventId
                }, transaction);

                if (capacityChanged)
                {
                    await _seatMap.ClearAsync(connection, transaction, eventId);
                    await _seatMap.GenerateAsync(connection, transaction, eventId, request.TotalSeats,
                        Math.Max(1, request.SeatsPerRow), request.SectionsJson);
                }

                await BookingService.AuditAsync(connection, transaction, actor.Id, "EVENT_UPDATED",
                    "Event", eventId.ToString(), request.EventName);
                transaction.Commit();
            }
            catch
            {
                if (transaction.Connection is not null) transaction.Rollback();
                throw;
            }

            return await _events.GetEventDetailAsync(eventId)
                ?? throw new ApiException("Event was updated but could not be loaded.", 500, "READ_FAILED");
        }

        public async Task<EventDetailDto> PublishAsync(int eventId, CurrentUser actor, bool publish)
        {
            using var connection = await _context.OpenAsync();
            var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                "SELECT * FROM Events WHERE EventId = @EventId AND IsDeleted = 0", new { EventId = eventId })
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
            EnsureOwner(actor, eventRow.OrganizerId);

            if (eventRow.Status == "Cancelled")
                throw new ApiException("A cancelled event cannot be published.", 409, "EVENT_CANCELLED");

            if (publish)
            {
                if (eventRow.EventDate <= DateTime.Now)
                    throw new ApiException("Set a future event date before publishing.", 409, "INVALID_DATE");
                if (eventRow.TotalSeats <= 0)
                    throw new ApiException("Generate a seat map before publishing.", 409, "NO_SEATS");

                await connection.ExecuteAsync(@"
                    UPDATE Events SET Status = 'Published', PublishedAt = COALESCE(PublishedAt, GETDATE()),
                           UpdatedAt = GETDATE()
                    WHERE EventId = @EventId;", new { EventId = eventId });
            }
            else
            {
                if (eventRow.Status != "Published" && eventRow.Status != "Postponed")
                    throw new ApiException("Only a published event can be unpublished.", 409, "NOT_PUBLISHED");

                await connection.ExecuteAsync(@"
                    UPDATE Events SET Status = 'Unpublished', UpdatedAt = GETDATE()
                    WHERE EventId = @EventId;", new { EventId = eventId });
            }

            await BookingService.AuditAsync(connection, null, actor.Id, publish ? "EVENT_PUBLISHED" : "EVENT_UNPUBLISHED",
                "Event", eventId.ToString(), null);

            return await _events.GetEventDetailAsync(eventId)
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
        }

        public async Task<EventDetailDto> PostponeAsync(int eventId, CurrentUser actor, PostponeRequest request)
        {
            if (request.NewDate <= DateTime.Now)
                throw new ApiException("The new event date must be in the future.", 400, "INVALID_DATE");

            using var connection = await _context.OpenAsync();
            var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                "SELECT * FROM Events WHERE EventId = @EventId AND IsDeleted = 0", new { EventId = eventId })
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
            EnsureOwner(actor, eventRow.OrganizerId);

            if (eventRow.Status is "Cancelled" or "Completed")
                throw new ApiException($"A {eventRow.Status.ToLowerInvariant()} event cannot be postponed.", 409, "INVALID_STATUS");
            if (eventRow.EventDate <= DateTime.Now && !actor.IsAdmin)
                throw new ApiException("This event has already started and can no longer be postponed.", 409, "EVENT_STARTED");

            await connection.ExecuteAsync(@"
                UPDATE Events SET
                    PostponedFromDate = COALESCE(PostponedFromDate, EventDate),
                    EventDate = @NewDate,
                    Status = 'Postponed',
                    UpdatedAt = GETDATE()
                WHERE EventId = @EventId;", new { request.NewDate, EventId = eventId });

            await connection.ExecuteAsync(@"
                UPDATE EventBooking SET EventDate = @NewDate
                WHERE EventId = @EventId AND Status IN ('Confirmed','PendingPayment','PendingApproval');",
                new { request.NewDate, EventId = eventId });

            await BookingService.AuditAsync(connection, null, actor.Id, "EVENT_POSTPONED", "Event",
                eventId.ToString(), $"{eventRow.EventDate:u} -> {request.NewDate:u}. {request.Reason}");

            var customers = (await connection.QueryAsync<BookingUserRow>(@"
                SELECT UserId, Id AS BookingId FROM EventBooking
                WHERE EventId = @EventId AND Status = 'Confirmed';", new { EventId = eventId })).ToList();

            foreach (var customer in customers)
            {
                await _notifications.SendAsync(customer.UserId, eventId, customer.BookingId,
                    new[] { "Email", "SMS", "InApp" },
                    $"Event postponed - {eventRow.EventName}",
                    $"{eventRow.EventName} has been postponed from {eventRow.EventDate:dddd, dd MMM yyyy hh:mm tt} " +
                    $"to {request.NewDate:dddd, dd MMM yyyy hh:mm tt}." +
                    (string.IsNullOrWhiteSpace(request.Reason) ? "" : $"\nOrganizer note: {request.Reason}") +
                    "\nYour ticket remains valid for the new date. If you cannot attend, request a full refund from your bookings page.");
            }

            var waitlisted = (await connection.QueryAsync<int>(@"
                SELECT UserId FROM WaitlistEntries WHERE EventId = @EventId AND Status IN ('Waiting','Notified');",
                new { EventId = eventId })).ToList();
            foreach (var userId in waitlisted)
            {
                await _notifications.SendAsync(userId, eventId, null, new[] { "InApp", "Email" },
                    $"Event postponed - {eventRow.EventName}",
                    $"{eventRow.EventName} moved to {request.NewDate:dddd, dd MMM yyyy hh:mm tt}. Your waiting list position is unchanged.");
            }

            return await _events.GetEventDetailAsync(eventId)
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
        }

        public async Task<CancelEventResultDto> CancelAsync(int eventId, CurrentUser actor, string reason, bool deleted = false)
        {
            using var connection = await _context.OpenAsync();
            var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                "SELECT * FROM Events WHERE EventId = @EventId AND IsDeleted = 0", new { EventId = eventId })
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
            EnsureOwner(actor, eventRow.OrganizerId);

            if (eventRow.Status == "Cancelled" && !deleted)
                throw new ApiException("This event is already cancelled.", 409, "ALREADY_CANCELLED");
            if (eventRow.EventDate <= DateTime.Now && !actor.IsAdmin)
                throw new ApiException("This event has already started; contact an administrator to cancel it.", 409, "EVENT_STARTED");

            await connection.ExecuteAsync(@"
                UPDATE Events SET Status = 'Cancelled', CancellationReason = @Reason, UpdatedAt = GETDATE(),
                       IsDeleted = CASE WHEN @Deleted = 1 THEN 1 ELSE IsDeleted END
                WHERE EventId = @EventId;", new { Reason = reason, Deleted = deleted ? 1 : 0, EventId = eventId });

            var result = await _cancellations.CancelEventBookingsAsync(eventId, actor.Id, reason);

            return new CancelEventResultDto(eventId, result.Bookings, result.RefundTotal, result.Notified, deleted);
        }

        public async Task<CancelEventResultDto> DeleteAsync(int eventId, CurrentUser actor, bool force)
        {
            using var connection = await _context.OpenAsync();
            var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                "SELECT * FROM Events WHERE EventId = @EventId AND IsDeleted = 0", new { EventId = eventId })
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
            EnsureOwner(actor, eventRow.OrganizerId);

            var activeBookings = await connection.ExecuteScalarAsync<int>(@"
                SELECT COUNT(*) FROM EventBooking
                WHERE EventId = @EventId AND Status IN ('Confirmed','PendingPayment','PendingApproval');",
                new { EventId = eventId });

            if (activeBookings > 0)
            {
                if (!force)
                    throw new ApiException(
                        $"This event has {activeBookings} live booking(s) and cannot be deleted. Cancel the event first to refund customers, then archive it.",
                        409, "EVENT_HAS_BOOKINGS");

                if (!actor.IsAdmin)
                    throw new ApiException("Only an administrator can force-delete an event with live bookings.",
                        403, "ADMIN_ONLY");

                if (eventRow.Status != "Cancelled")
                {
                    var cancelResult = await CancelAsync(eventId, actor,
                        "Event cancelled by administrator before deletion.", deleted: true);
                    return cancelResult;
                }
            }

            await connection.ExecuteAsync(
                "UPDATE Events SET IsDeleted = 1, UpdatedAt = GETDATE() WHERE EventId = @EventId",
                new { EventId = eventId });

            await BookingService.AuditAsync(connection, null, actor.Id, "EVENT_DELETED", "Event",
                eventId.ToString(), force ? "Force-deleted by administrator." : "Deleted by organizer.");

            return new CancelEventResultDto(eventId, 0, 0, 0, true);
        }

        public async Task<EventDetailDto?> GetForOwnerAsync(int eventId, CurrentUser actor)
        {
            var row = await _events.GetEventAsync(eventId);
            if (row is null) return null;
            EnsureOwner(actor, row.OrganizerId);
            return await _events.GetEventDetailAsync(eventId);
        }

        private static void EnsureOwner(CurrentUser actor, int? organizerId)
        {
            if (actor.IsAdmin) return;
            if (organizerId != actor.Id)
                throw new ApiException("You can only manage your own events.", 403, "FORBIDDEN");
        }

        private static void ValidateEvent(EventUpsertRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.EventName))
                throw new ApiException("Event name is required.", 400, "INVALID_EVENT");
            if (string.IsNullOrWhiteSpace(request.Location))
                throw new ApiException("Location is required.", 400, "INVALID_EVENT");
            if (request.TicketPrice <= 0)
                throw new ApiException("Ticket price must be greater than zero.", 400, "INVALID_EVENT");
            if (request.TotalSeats <= 0)
                throw new ApiException("Total seats must be greater than zero.", 400, "INVALID_EVENT");
            if (request.EventDate is null)
                throw new ApiException("Event date is required.", 400, "INVALID_EVENT");
            if (request.TotalSeats > 100_000)
                throw new ApiException("Total seats is too large for a single event.", 400, "INVALID_EVENT");
            if (request.SeatsPerRow > request.TotalSeats)
                throw new ApiException("Seats per row cannot exceed the total number of seats.", 400, "INVALID_EVENT");
            if (request.EndDate.HasValue && request.EndDate.Value < request.EventDate.Value)
                throw new ApiException("End date cannot be before the start date.", 400, "INVALID_EVENT");
        }
    }
}
