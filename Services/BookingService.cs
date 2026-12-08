using System.Data;
using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using Microsoft.Data.SqlClient;

namespace EventBookingManagementSystem.Services
{
    /// <summary>
    /// Booking lifecycle for the customer side: reserve seats under a time-limited hold, pay,
    /// pay the remainder, and read bookings. Seat reservation and confirmation happen inside a
    /// SERIALIZABLE transaction with UPDLOCK/HOLDLOCK hints, which is what makes "two customers
    /// racing for the last seat" safe: the second request waits, re-reads inventory and either
    /// gets different seats or a SOLD_OUT response.
    /// </summary>
    public class BookingService
    {
        public const decimal ServiceFeeRate = 0.05m;
        public const decimal TaxRate = 0.08m;
        public const decimal MinimumDepositRate = 0.30m;

        private readonly DapperContext _context;
        private readonly SeatAllocationService _allocation;
        private readonly NotificationService _notifications;
        private readonly TicketCodeService _tickets;

        public BookingService(DapperContext context, SeatAllocationService allocation,
            NotificationService notifications, TicketCodeService tickets)
        {
            _context = context;
            _allocation = allocation;
            _notifications = notifications;
            _tickets = tickets;
        }

        public const string BookingSelect = @"
            SELECT
                b.Id, b.BookingCode, b.EventId, b.UserId, b.NumberOfSeats, b.PricePerSeat, b.BaseAmount,
                b.ServiceFee, b.Tax, b.TotalAmount, b.AmountPaid, b.AmountDue, b.Status, b.BookingDate,
                e.EventDate, b.PaymentMethod, b.PaymentAmount, b.PaymentNumber, b.PaymentStatus,
                e.EventName, e.OrganizerId, b.SeatList, b.TicketCode, b.Channel, b.HoldExpiresAt, b.ConfirmedAt,
                b.CancelledAt, b.CancellationReason, b.CheckedInAt, b.CheckedInGate, b.CreatedByUserId,
                b.Notes, b.CreatedAt,
                e.Location AS EventLocation, u.FullName AS CustomerName, u.Email AS CustomerEmail,
                u.Phone AS CustomerPhone,
                cr.Id AS CancellationId, cr.Status AS CancellationStatus,
                cr.RefundPercent AS CancellationRefundPercent, cr.RefundAmount AS CancellationRefundAmount,
                cr.CancellationFee, cr.RequestedAt AS CancellationRequestedAt,
                cr.ReviewNotes AS CancellationReviewNotes,
                r.RefundId, r.RefundAmount, r.RefundPercent, r.Status AS RefundStatus,
                r.RequestedAt AS RefundRequestedAt, r.ProcessedAt AS RefundProcessedAt,
                r.TransactionRef AS RefundTransactionRef
            FROM EventBooking b
            INNER JOIN Events e ON e.EventId = b.EventId
            INNER JOIN userinfo u ON u.Id = b.UserId
            OUTER APPLY (SELECT TOP 1 * FROM CancellationRequests c WHERE c.BookingId = b.Id ORDER BY c.Id DESC) cr
            OUTER APPLY (SELECT TOP 1 * FROM Refunds rf WHERE rf.BookingId = b.Id ORDER BY rf.RefundId DESC) r";

        public async Task<List<BookingDto>> GetAsync(int? eventId = null, int? userId = null,
            string? status = null, int? organizerId = null, int limit = 300)
        {
            var where = new List<string> { "1 = 1" };
            if (eventId.HasValue) where.Add("b.EventId = @EventId");
            if (userId.HasValue) where.Add("b.UserId = @UserId");
            if (!string.IsNullOrWhiteSpace(status)) where.Add("b.Status = @Status");
            if (organizerId.HasValue) where.Add("e.OrganizerId = @OrganizerId");

            var sql = $"{BookingSelect} WHERE {string.Join(" AND ", where)} ORDER BY b.Id DESC";
            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<BookingRow>(sql, new
            {
                EventId = eventId, UserId = userId, Status = status, OrganizerId = organizerId
            });
            return rows.Take(limit).Select(Map).ToList();
        }

        public async Task<BookingDto?> GetByIdAsync(int bookingId, CurrentUser? viewer = null)
        {
            using var connection = await _context.OpenAsync();
            var row = await connection.QueryFirstOrDefaultAsync<BookingRow>(
                $"{BookingSelect} WHERE b.Id = @Id", new { Id = bookingId });
            if (row is null) return null;

            if (viewer is not null)
            {
                if (viewer.Role == "Customer" && row.UserId != viewer.Id)
                    throw new ApiException("You do not have access to this booking.", 403, "FORBIDDEN");
                if (viewer.Role == "Organizer" && row.OrganizerId != viewer.Id)
                    throw new ApiException("This booking belongs to another organizer's event.", 403, "FORBIDDEN");
            }

            return Map(row);
        }

        public static BookingDto Map(BookingRow r) => new(
            r.Id, r.BookingCode, r.EventId, r.EventName ?? "", r.EventDate, r.EventLocation ?? "",
            r.NumberOfSeats, r.SeatList ?? "", r.PricePerSeat, r.BaseAmount, r.ServiceFee, r.Tax,
            r.TotalAmount, r.AmountPaid, r.AmountDue, r.Status, r.PaymentStatus, r.PaymentMethod,
            r.PaymentNumber, r.BookingDate, r.HoldExpiresAt, r.ConfirmedAt, r.CancelledAt,
            r.CancellationReason, r.TicketCode, r.CheckedInAt.HasValue, r.CheckedInAt, r.UserId,
            r.CustomerName ?? "", r.CustomerEmail ?? "", r.Channel,
            r.CancellationId.HasValue
                ? new CancellationSummaryDto(r.CancellationId.Value, r.CancellationStatus ?? "", r.CancellationRefundPercent ?? 0,
                    r.CancellationRefundAmount ?? 0, r.CancellationFee ?? 0, r.CancellationRequestedAt ?? DateTime.Now,
                    r.CancellationReviewNotes)
                : null,
            r.RefundId.HasValue
                ? new RefundSummaryDto(r.RefundId.Value, r.RefundAmount ?? 0, r.RefundPercent ?? 0,
                    r.RefundStatus ?? "", r.RefundRequestedAt ?? DateTime.Now, r.RefundProcessedAt, r.RefundTransactionRef)
                : null);

        /* ------------------------------- holds ------------------------------- */

        public async Task<BookingDto> CreateHoldAsync(int userId, HoldRequest request)
            => await CreateBookingAsync(userId, request, "PendingPayment", "Online", null);

        public async Task<BookingDto> CreateBookingAsync(int userId, HoldRequest request, string status,
            string channel, int? createdByUserId)
        {
            if (request.NumberOfSeats <= 0)
                throw new ApiException("Please choose at least one seat.", 400, "INVALID_SEATS");

            return await WithDeadlockRetryAsync(async () =>
            {
                using var connection = await _context.OpenAsync();
                using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);

                try
                {
                    var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                        @"SELECT * FROM Events WITH (UPDLOCK, HOLDLOCK)
                          WHERE EventId = @EventId AND IsDeleted = 0",
                        new { request.EventId }, transaction);

                    if (eventRow is null) throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
                    if (eventRow.Status != "Published")
                        throw new ApiException($"Bookings are not open for this event (status: {eventRow.Status}).", 409, "BOOKING_CLOSED");
                    if (eventRow.EventDate <= DateTime.Now)
                        throw new ApiException("This event has already started.", 409, "EVENT_STARTED");
                    if (request.NumberOfSeats > eventRow.MaxSeatsPerBooking)
                        throw new ApiException($"You can book at most {eventRow.MaxSeatsPerBooking} seats at once.", 400, "SEAT_LIMIT");

                    var seats = await _allocation.AllocateAsync(connection, transaction, eventRow,
                        request.NumberOfSeats, request.SectionPreference);

                    if (seats.Count < request.NumberOfSeats)
                    {
                        var available = await connection.ExecuteScalarAsync<int>(
                            "SELECT COUNT(*) FROM Seats WHERE EventId = @EventId AND Status = 'Available'",
                            new { EventId = eventRow.EventId }, transaction);
                        throw new ApiException(
                            available == 0
                                ? "This event is sold out. Join the waiting list and we will notify you when seats are released."
                                : $"Only {available} seat(s) remain, which is not enough for your party of {request.NumberOfSeats}.",
                            409, "SOLD_OUT");
                    }

                    var baseAmount = seats.Sum(s => SeatAllocationService.SeatPrice(eventRow, s));
                    var serviceFee = Math.Round(baseAmount * ServiceFeeRate, 2);
                    var tax = Math.Round(baseAmount * TaxRate, 2);
                    var total = baseAmount + serviceFee + tax;
                    var pricePerSeat = Math.Round(baseAmount / seats.Count, 2);
                    var seatList = string.Join(", ", seats.Select(s => $"{s.Section} {s.RowLabel}{s.SeatNumber}"));
                    var holdMinutes = Math.Clamp(eventRow.ReservationHoldMinutes, 1, 240);
                    var holdExpires = DateTime.Now.AddMinutes(holdMinutes);
                    var bookingCode = GenerateBookingCode();

                    const string insert = @"
                        INSERT INTO EventBooking
                            (BookingCode, EventId, UserId, NumberOfSeats, PricePerSeat, BaseAmount, ServiceFee, Tax,
                             TotalAmount, AmountPaid, AmountDue, Status, BookingDate, EventDate, EventName, SeatList,
                             Channel, HoldExpiresAt, CreatedByUserId, PaymentStatus, CreatedAt)
                        VALUES
                            (@BookingCode, @EventId, @UserId, @NumberOfSeats, @PricePerSeat, @BaseAmount, @ServiceFee, @Tax,
                             @TotalAmount, 0, @TotalAmount, @Status, GETDATE(), @EventDate, @EventName, @SeatList,
                             @Channel, @HoldExpiresAt, @CreatedByUserId, 'Unpaid', GETDATE());
                        SELECT CAST(SCOPE_IDENTITY() AS INT);";

                    var bookingId = await connection.ExecuteScalarAsync<int>(insert, new
                    {
                        BookingCode = bookingCode,
                        EventId = eventRow.EventId,
                        UserId = userId,
                        NumberOfSeats = seats.Count,
                        PricePerSeat = pricePerSeat,
                        BaseAmount = baseAmount,
                        ServiceFee = serviceFee,
                        Tax = tax,
                        TotalAmount = total,
                        Status = status,
                        EventDate = eventRow.EventDate,
                        EventName = eventRow.EventName,
                        SeatList = seatList,
                        Channel = channel,
                        HoldExpiresAt = holdExpires,
                        CreatedByUserId = createdByUserId
                    }, transaction);

                    var affected = await connection.ExecuteAsync(@"
                        UPDATE Seats SET Status = 'Held', HeldUntil = @HoldUntil, BookingId = @BookingId, UpdatedAt = GETDATE()
                        WHERE EventId = @EventId AND Status = 'Available' AND SeatId IN @SeatIds;",
                        new
                        {
                            HoldUntil = holdExpires,
                            BookingId = bookingId,
                            EventId = eventRow.EventId,
                            SeatIds = seats.Select(s => s.SeatId).ToArray()
                        }, transaction);

                    if (affected != seats.Count)
                        throw new ApiException("Those seats were just taken by another customer. Please try again.",
                            409, "SEAT_CONFLICT");

                    await connection.ExecuteAsync(
                        "INSERT INTO BookingSeats (BookingId, SeatId) VALUES (@BookingId, @SeatId);",
                        seats.Select(s => new { BookingId = bookingId, s.SeatId }), transaction);

                    await AuditAsync(connection, transaction, userId, "BOOKING_HELD", "Booking", bookingId.ToString(),
                        $"{seats.Count} seat(s) held until {holdExpires:u} ({channel}).");

                    transaction.Commit();

                    return await GetByIdAsync(bookingId) ??
                           throw new ApiException("Booking was created but could not be loaded.", 500, "READ_FAILED");
                }
                catch
                {
                    if (transaction.Connection is not null) transaction.Rollback();
                    throw;
                }
            });
        }

        /* ------------------------------- payment ------------------------------ */

        public async Task<BookingDto> PayAsync(int userId, int bookingId, PayRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.PaymentMethod))
                throw new ApiException("Please choose a payment method.", 400, "PAYMENT_METHOD_REQUIRED");

            var method = request.PaymentMethod.Trim().ToLowerInvariant();
            var allowedMethods = new[] { "bkash", "nagad", "rocket", "card", "cash" };
            if (!allowedMethods.Contains(method))
                throw new ApiException("Unsupported payment method.", 400, "PAYMENT_METHOD_INVALID");

            if (method is not "card" and not "cash" &&
                !System.Text.RegularExpressions.Regex.IsMatch(request.PaymentNumber ?? "", @"^01[3-9]\d{8}$"))
                throw new ApiException("Please enter a valid 11-digit mobile wallet number.", 400, "PAYMENT_NUMBER_INVALID");

            return await WithDeadlockRetryAsync(async () =>
            {
                using var connection = await _context.OpenAsync();
                using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);

                try
                {
                    var booking = await connection.QueryFirstOrDefaultAsync<BookingRow>(
                        "SELECT * FROM EventBooking WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id",
                        new { Id = bookingId }, transaction);

                    if (booking is null) throw new ApiException("Booking not found.", 404, "BOOKING_NOT_FOUND");
                    if (booking.UserId != userId)
                        throw new ApiException("You do not own this booking.", 403, "FORBIDDEN");

                    var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                        "SELECT * FROM Events WHERE EventId = @EventId", new { booking.EventId }, transaction);
                    if (eventRow is null) throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
                    if (eventRow.Status == "Cancelled")
                        throw new ApiException("This event was cancelled; payments are no longer accepted.", 409, "EVENT_CANCELLED");

                    if (booking.Status is "Cancelled" or "Refunded" or "Expired")
                        throw new ApiException($"This booking is {booking.Status.ToLowerInvariant()} and cannot be paid.", 409, "BOOKING_NOT_PAYABLE");
                    if (booking.Status == "PendingApproval")
                        throw new ApiException("This booking is waiting for organizer approval.", 409, "PENDING_APPROVAL");

                    if (booking.Status == "PendingPayment" && booking.HoldExpiresAt.HasValue &&
                        booking.HoldExpiresAt.Value < DateTime.Now)
                    {
                        await ExpireBookingAsync(connection, transaction, booking);
                        transaction.Commit();
                        throw new ApiException("Your seat hold expired and the seats were released. Please book again.",
                            409, "HOLD_EXPIRED");
                    }

                    var due = booking.TotalAmount - booking.AmountPaid;
                    var amount = Math.Round(request.Amount, 2);
                    if (amount <= 0) throw new ApiException("Payment amount must be greater than zero.", 400, "INVALID_AMOUNT");
                    if (amount > due + 0.01m)
                        throw new ApiException($"The amount exceeds the outstanding balance of {due:N2}.", 400, "AMOUNT_EXCEEDS_DUE");

                    if (booking.AmountPaid <= 0)
                    {
                        var minimum = Math.Round(booking.TotalAmount * MinimumDepositRate, 2);
                        if (amount < minimum)
                            throw new ApiException($"A deposit of at least {minimum:N2} (30%) is required to confirm the booking.",
                                400, "DEPOSIT_TOO_LOW");
                    }

                    var newPaid = booking.AmountPaid + amount;
                    var newDue = Math.Max(0, Math.Round(booking.TotalAmount - newPaid, 2));
                    var paymentStatus = newDue <= 0.01m ? "Paid" : "Partial";
                    var newStatus = booking.Status == "PendingPayment" ? "Confirmed" : booking.Status;
                    var ticketCode = booking.TicketCode;
                    if (string.IsNullOrWhiteSpace(ticketCode) && newStatus == "Confirmed")
                        ticketCode = _tickets.Create(booking.Id, booking.EventId);

                    await connection.ExecuteAsync(@"
                        INSERT INTO PaymentHistory
                            (UserId, BookingId, PaymentAmount, PaymentDate, PaymentMethod, PaymentNumber, TransactionRef, PaymentType, Status)
                        VALUES (@UserId, @BookingId, @Amount, GETDATE(), @Method, @Number, @Reference, 'Payment', 'Completed');",
                        new
                        {
                            booking.UserId, BookingId = booking.Id, Amount = amount,
                            Method = method, Number = request.PaymentNumber,
                            Reference = "PAY-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant()
                        }, transaction);

                    await connection.ExecuteAsync(@"
                        UPDATE EventBooking SET
                            AmountPaid = @AmountPaid, AmountDue = @AmountDue, PaymentAmount = @AmountPaid,
                            PaymentStatus = @PaymentStatus, Status = @Status,
                            ConfirmedAt = COALESCE(ConfirmedAt, GETDATE()),
                            TicketCode = @TicketCode, PaymentMethod = @Method, PaymentNumber = @Number
                        WHERE Id = @Id;",
                        new
                        {
                            AmountPaid = newPaid,
                            AmountDue = newDue,
                            PaymentStatus = paymentStatus,
                            Status = newStatus,
                            TicketCode = ticketCode,
                            Method = method,
                            Number = request.PaymentNumber,
                            Id = booking.Id
                        }, transaction);

                    if (booking.Status == "PendingPayment")
                    {
                        await connection.ExecuteAsync(@"
                            UPDATE Seats SET Status = 'Booked', HeldUntil = NULL, UpdatedAt = GETDATE()
                            WHERE BookingId = @BookingId AND Status = 'Held';",
                            new { BookingId = booking.Id }, transaction);
                    }

                    await AuditAsync(connection, transaction, userId, "PAYMENT_RECEIVED", "Booking",
                        booking.Id.ToString(), $"{amount:N2} via {method}; outstanding {newDue:N2}.");

                    transaction.Commit();

                    var result = await GetByIdAsync(booking.Id);
                    if (result is not null)
                    {
                        await _notifications.SendAsync(booking.UserId, booking.EventId, booking.Id,
                            new[] { "Email", "SMS", "InApp" },
                            $"Booking confirmed - {eventRow.EventName}",
                            $"Hi! Your booking {result.BookingCode} for {eventRow.EventName} is confirmed.\n" +
                            $"Seats: {result.SeatList}\nEvent: {eventRow.EventDate:dddd, dd MMM yyyy hh:mm tt}\n" +
                            $"Venue: {eventRow.Location}\nPaid: {newPaid:N2} BDT. Outstanding: {newDue:N2} BDT.\n" +
                            $"Your e-ticket code: {result.TicketCode}");
                    }

                    return result!;
                }
                catch
                {
                    if (transaction.Connection is not null) transaction.Rollback();
                    throw;
                }
            });
        }

        public async Task ExpireBookingAsync(IDbConnection connection, IDbTransaction transaction, BookingRow booking)
        {
            await connection.ExecuteAsync(@"
                UPDATE EventBooking SET Status = 'Expired', CancelledAt = GETDATE(), AmountDue = 0,
                       PaymentStatus = 'Cancelled',
                       CancellationReason = 'Seat hold expired before payment.'
                WHERE Id = @Id AND Status = 'PendingPayment';", new { booking.Id }, transaction);

            await connection.ExecuteAsync(@"
                UPDATE Seats SET Status = 'Available', BookingId = NULL, HeldUntil = NULL, UpdatedAt = GETDATE()
                WHERE BookingId = @BookingId AND Status = 'Held';", new { BookingId = booking.Id }, transaction);

            // A waiting-list offer that was claimed but never paid must not stay "Converted".
            await connection.ExecuteAsync(@"
                UPDATE WaitlistEntries SET Status = 'Expired'
                WHERE OfferedBookingId = @BookingId AND Status = 'Converted';",
                new { BookingId = booking.Id }, transaction);
        }

        public async Task ReleaseSeatsAsync(IDbConnection connection, IDbTransaction transaction, int bookingId)
        {
            await connection.ExecuteAsync(@"
                UPDATE Seats SET Status = 'Available', BookingId = NULL, HeldUntil = NULL, UpdatedAt = GETDATE()
                WHERE BookingId = @BookingId AND Status IN ('Held','Booked');", new { BookingId = bookingId }, transaction);
        }

        public static string GenerateBookingCode() =>
            $"EB-{DateTime.Now:yyMMdd}-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}";

        public static async Task AuditAsync(IDbConnection connection, IDbTransaction? transaction,
            int? userId, string action, string entity, string? entityId, string? details)
        {
            await connection.ExecuteAsync(@"
                INSERT INTO AuditLog (UserId, Action, Entity, EntityId, Details, CreatedAt)
                VALUES (@UserId, @Action, @Entity, @EntityId, @Details, GETDATE());",
                new { UserId = userId, Action = action, Entity = entity, EntityId = entityId, Details = details },
                transaction);
        }

        private static async Task<T> WithDeadlockRetryAsync<T>(Func<Task<T>> action)
        {
            const int maxAttempts = 3;
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await action();
                }
                catch (SqlException ex) when (ex.Number == 1205 && attempt < maxAttempts)
                {
                    await Task.Delay(60 * attempt);
                }
            }
        }
    }
}
