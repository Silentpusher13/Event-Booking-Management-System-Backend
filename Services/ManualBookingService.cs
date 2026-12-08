using System.Data;
using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;

namespace EventBookingManagementSystem.Services
{
    /// <summary>
    /// Manual booking requests created by an organizer on behalf of a customer (phone/cash sales).
    /// They reserve seats immediately but stay in PendingApproval until the organizer approves
    /// them. Approving can optionally mark the booking as paid in cash.
    /// </summary>
    public class CustomerRow
    {
        public int Id { get; set; }
        public string Email { get; set; } = "";
        public string? Phone { get; set; }
        public string? usertype { get; set; }
    }

    public class ManualBookingService
    {
        private readonly DapperContext _context;
        private readonly BookingService _bookings;
        private readonly NotificationService _notifications;
        private readonly TicketCodeService _tickets;
        private readonly WaitlistService _waitlist;

        public ManualBookingService(DapperContext context, BookingService bookings,
            NotificationService notifications, TicketCodeService tickets, WaitlistService waitlist)
        {
            _context = context;
            _bookings = bookings;
            _notifications = notifications;
            _tickets = tickets;
            _waitlist = waitlist;
        }

        public async Task<BookingDto> CreateAsync(CurrentUser organizer, ManualBookingRequest request)
        {
            if (request.NumberOfSeats <= 0)
                throw new ApiException("Please choose at least one seat.", 400, "INVALID_SEATS");

            using var connection = await _context.OpenAsync();
            var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                "SELECT * FROM Events WHERE EventId = @EventId AND IsDeleted = 0", new { request.EventId })
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");

            if (!organizer.IsAdmin && eventRow.OrganizerId != organizer.Id)
                throw new ApiException("You can only create bookings for your own events.", 403, "FORBIDDEN");

            var customer = await connection.QueryFirstOrDefaultAsync<CustomerRow>(@"
                SELECT Id, Email, Phone, usertype FROM userinfo
                WHERE IsActive = 1
                  AND (@UserId IS NOT NULL AND Id = @UserId
                       OR @Email IS NOT NULL AND Email = @Email);",
                new { UserId = request.UserId, Email = request.CustomerEmail?.Trim() });

            if (customer is null)
                throw new ApiException("No active customer was found with that email address.", 404, "CUSTOMER_NOT_FOUND");
            if (!string.Equals(customer.usertype, "Customer", StringComparison.OrdinalIgnoreCase))
                throw new ApiException("Manual bookings can only be created for customer accounts.", 409, "INVALID_CUSTOMER");

            var duplicate = await connection.ExecuteScalarAsync<int?>(@"
                SELECT TOP 1 Id FROM EventBooking
                WHERE EventId = @EventId AND UserId = @UserId
                  AND Status IN ('Confirmed','PendingPayment','PendingApproval');",
                new { request.EventId, UserId = customer.Id });
            if (duplicate.HasValue)
                throw new ApiException("This customer already has an active booking for the event.", 409, "DUPLICATE_BOOKING");

            var booking = await _bookings.CreateBookingAsync(customer.Id,
                new HoldRequest(request.EventId, request.NumberOfSeats, request.SectionPreference),
                "PendingApproval", "Manual", organizer.Id);

            if (!string.IsNullOrWhiteSpace(request.Notes))
            {
                await connection.ExecuteAsync("UPDATE EventBooking SET Notes = @Notes WHERE Id = @Id",
                    new { Notes = request.Notes, Id = booking.Id });
            }

            await _notifications.SendAsync(customer.Id, request.EventId, booking.Id,
                new[] { "InApp", "Email" },
                $"Booking request received - {booking.EventName}",
                $"An organizer created a manual booking for you: {booking.NumberOfSeats} seat(s) ({booking.SeatList}). " +
                $"Total {booking.TotalAmount:N2} BDT. It will be confirmed after organizer approval.");

            return (await _bookings.GetByIdAsync(booking.Id))!;
        }

        public async Task<BookingDto> ReviewAsync(int bookingId, CurrentUser organizer, bool approve,
            bool markPaid, string? notes)
        {
            using var connection = await _context.OpenAsync();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            BookingRow booking;
            EventRow eventRow;
            try
            {
                booking = await connection.QueryFirstOrDefaultAsync<BookingRow>(
                    "SELECT * FROM EventBooking WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id",
                    new { Id = bookingId }, transaction)
                    ?? throw new ApiException("Booking not found.", 404, "BOOKING_NOT_FOUND");

                eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                    "SELECT * FROM Events WHERE EventId = @EventId", new { EventId = booking.EventId }, transaction)
                    ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");

                if (!organizer.IsAdmin && eventRow.OrganizerId != organizer.Id)
                    throw new ApiException("You can only review bookings for your own events.", 403, "FORBIDDEN");

                if (booking.Status != "PendingApproval")
                    throw new ApiException($"This booking is {booking.Status.ToLowerInvariant()}, not awaiting approval.",
                        409, "BOOKING_NOT_PENDING");

                if (booking.HoldExpiresAt.HasValue && booking.HoldExpiresAt < DateTime.Now &&
                    booking.Status == "PendingApproval")
                {
                    throw new ApiException("The seats reserved for this request have expired. Create the request again.",
                        409, "HOLD_EXPIRED");
                }

                if (approve)
                {
                    var ticketCode = _tickets.Create(booking.Id, booking.EventId);
                    var paid = markPaid ? booking.TotalAmount : booking.AmountPaid;
                    var due = Math.Max(0, booking.TotalAmount - paid);

                    await connection.ExecuteAsync(@"
                        UPDATE EventBooking SET
                            Status = 'Confirmed', ConfirmedAt = GETDATE(), TicketCode = @TicketCode,
                            AmountPaid = @Paid, AmountDue = @Due, PaymentAmount = @Paid,
                            PaymentStatus = @PaymentStatus, PaymentMethod = CASE WHEN @MarkPaid = 1 THEN 'cash' ELSE PaymentMethod END,
                            Notes = COALESCE(@Notes, Notes), HoldExpiresAt = NULL
                        WHERE Id = @Id;", new
                    {
                        TicketCode = ticketCode, Paid = paid, Due = due,
                        PaymentStatus = due <= 0.01m ? "Paid" : "Unpaid",
                        MarkPaid = markPaid ? 1 : 0, Notes = notes, Id = booking.Id
                    }, transaction);

                    if (markPaid)
                    {
                        await connection.ExecuteAsync(@"
                            INSERT INTO PaymentHistory
                                (UserId, BookingId, PaymentAmount, PaymentDate, PaymentMethod, TransactionRef, PaymentType, Status)
                            VALUES (@UserId, @BookingId, @Amount, GETDATE(), 'cash', @Reference, 'Payment', 'Completed');",
                            new
                            {
                                booking.UserId, BookingId = booking.Id, Amount = booking.TotalAmount,
                                Reference = "MAN-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()
                            }, transaction);
                    }

                    await connection.ExecuteAsync(@"
                        UPDATE Seats SET Status = 'Booked', HeldUntil = NULL, UpdatedAt = GETDATE()
                        WHERE BookingId = @BookingId AND Status = 'Held';",
                        new { BookingId = booking.Id }, transaction);
                }
                else
                {
                    await connection.ExecuteAsync(@"
                        UPDATE EventBooking SET Status = 'Cancelled', CancelledAt = GETDATE(),
                               CancellationReason = @Notes, HoldExpiresAt = NULL
                        WHERE Id = @Id;", new { Notes = notes ?? "Manual booking rejected by organizer.", Id = booking.Id }, transaction);

                    await connection.ExecuteAsync(@"
                        UPDATE Seats SET Status = 'Available', BookingId = NULL, HeldUntil = NULL, UpdatedAt = GETDATE()
                        WHERE BookingId = @BookingId AND Status = 'Held';",
                        new { BookingId = booking.Id }, transaction);
                }

                await BookingService.AuditAsync(connection, transaction, organizer.Id,
                    approve ? "MANUAL_BOOKING_APPROVED" : "MANUAL_BOOKING_REJECTED",
                    "Booking", booking.Id.ToString(), notes);
                transaction.Commit();
            }
            catch
            {
                if (transaction.Connection is not null) transaction.Rollback();
                throw;
            }

            var result = (await _bookings.GetByIdAsync(bookingId))!;

            await _notifications.SendAsync(booking.UserId, booking.EventId, booking.Id,
                new[] { "Email", "SMS", "InApp" },
                approve ? $"Booking confirmed - {eventRow.EventName}" : $"Booking request rejected - {eventRow.EventName}",
                approve
                    ? $"Your manual booking {result.BookingCode} for {eventRow.EventName} is confirmed. " +
                      $"Seats: {result.SeatList}. Total: {result.TotalAmount:N2} BDT, outstanding {result.AmountDue:N2} BDT.\nTicket: {result.TicketCode}"
                    : $"Your manual booking request for {eventRow.EventName} was rejected." +
                      (string.IsNullOrWhiteSpace(notes) ? "" : $" Reason: {notes}"));

            if (!approve)
            {
                await _waitlist.NotifyAvailableSeatsAsync(booking.EventId);
            }

            return result;
        }
    }
}
