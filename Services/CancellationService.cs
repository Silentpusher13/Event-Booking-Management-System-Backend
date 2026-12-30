using System.Data;
using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using EventBookingManagementSystem.Services.Payments;

namespace EventBookingManagementSystem.Services
{
    /// <summary>
    /// Cancellation requests and refunds.
    /// Policy:
    ///  * A customer may request cancellation until the event's cancellation deadline.
    ///  * The refund percent comes from the event's tiered policy, applied to the amount paid.
    ///  * The organizer reviews and approves/rejects requests (unless the policy auto-approves).
    ///  * When the organizer cancels or postpones an event the refund is 100% and is approved
    ///    automatically for the affected customers.
    /// </summary>
    public class CancellationService
    {
        private readonly DapperContext _context;
        private readonly RefundPolicyService _policies;
        private readonly NotificationService _notifications;
        private readonly WaitlistService _waitlist;
        private readonly Payments.PaymentGatewayResolver _gateways;

        public CancellationService(DapperContext context, RefundPolicyService policies,
            NotificationService notifications, WaitlistService waitlist,
            Payments.PaymentGatewayResolver gateways)
        {
            _context = context;
            _policies = policies;
            _notifications = notifications;
            _waitlist = waitlist;
            _gateways = gateways;
        }

        /* ----------------------------- preview ------------------------------ */

        public async Task<CancellationPreviewDto> PreviewAsync(int bookingId, int userId)
        {
            using var connection = await _context.OpenAsync();
            var booking = await connection.QueryFirstOrDefaultAsync<BookingRow>(
                "SELECT * FROM EventBooking WHERE Id = @Id", new { Id = bookingId });
            if (booking is null) throw new ApiException("Booking not found.", 404, "BOOKING_NOT_FOUND");
            if (booking.UserId != userId) throw new ApiException("You do not own this booking.", 403, "FORBIDDEN");

            var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                "SELECT * FROM Events WHERE EventId = @EventId", new { booking.EventId })
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");

            return await BuildPreviewAsync(connection, booking, eventRow);
        }

        private async Task<CancellationPreviewDto> BuildPreviewAsync(IDbConnection connection, BookingRow booking, EventRow eventRow)
        {
            var policy = await _policies.GetPolicyAsync(eventRow.EventId);
            var hoursUntil = (int)Math.Floor((eventRow.EventDate - DateTime.Now).TotalHours);

            if (booking.Status is "Cancelled" or "Refunded" or "Expired")
                return new CancellationPreviewDto(false, $"This booking is already {booking.Status.ToLowerInvariant()}.",
                    0, 0, 0, null, booking.AmountPaid, hoursUntil, policy.Name);

            if (eventRow.Status == "Cancelled")
                return new CancellationPreviewDto(true,
                    "The organizer cancelled this event. You are entitled to a 100% refund.",
                    100, booking.AmountPaid, 0, 0, booking.AmountPaid, hoursUntil, policy.Name);

            if (eventRow.Status == "Postponed")
                return new CancellationPreviewDto(true,
                    "The event was postponed. You can keep your ticket for the new date or request a full refund.",
                    100, booking.AmountPaid, 0, 0, booking.AmountPaid, hoursUntil, policy.Name);

            if (booking.CheckedInAt.HasValue)
                return new CancellationPreviewDto(false,
                    "This ticket has already been checked in at the gate, so it can no longer be cancelled.",
                    0, 0, 0, null, booking.AmountPaid, hoursUntil, policy.Name);

            if (eventRow.EventDate <= DateTime.Now)
                return new CancellationPreviewDto(false, "This event has already taken place, so it can no longer be cancelled.",
                    0, 0, 0, null, booking.AmountPaid, hoursUntil, policy.Name);

            if (hoursUntil < eventRow.CancellationDeadlineHours)
                return new CancellationPreviewDto(false,
                    $"The online cancellation deadline for this event has passed ({eventRow.CancellationDeadlineHours} hours before the event). Please contact the organizer.",
                    0, 0, 0, null, booking.AmountPaid, hoursUntil, policy.Name);

            var quote = _policies.Quote(policy, booking.AmountPaid, eventRow.EventDate);
            var message = quote.RefundAmount > 0
                ? $"You will receive a {quote.Percent}% refund ({quote.RefundAmount:N2} BDT) and a cancellation fee of {quote.CancellationFee:N2} BDT will apply."
                : "Under the event's cancellation policy no refund is due at this time.";

            if (policy.RequiresApproval)
                message += " Your request will be reviewed by the organizer before the refund is issued.";

            return new CancellationPreviewDto(true, message, quote.Percent, quote.RefundAmount,
                quote.CancellationFee, quote.MatchedTierHours, booking.AmountPaid, hoursUntil, policy.Name);
        }

        /* ----------------------------- request ------------------------------ */

        public async Task<BookingDto> RequestAsync(int bookingId, int userId, string? reason)
        {
            int eventId;
            int requestId = 0;
            var autoApproved = false;

            using (var connection = await _context.OpenAsync())
            using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
            {
                try
                {
                    var booking = await connection.QueryFirstOrDefaultAsync<BookingRow>(
                        "SELECT * FROM EventBooking WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id",
                        new { Id = bookingId }, transaction)
                        ?? throw new ApiException("Booking not found.", 404, "BOOKING_NOT_FOUND");

                    if (booking.UserId != userId) throw new ApiException("You do not own this booking.", 403, "FORBIDDEN");
                    eventId = booking.EventId;

                    var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                        "SELECT * FROM Events WHERE EventId = @EventId", new { EventId = booking.EventId }, transaction)
                        ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");

                    // A seat hold that has not been paid can simply be released.
                    if (booking.Status == "PendingPayment")
                    {
                        await connection.ExecuteAsync(@"
                            UPDATE EventBooking SET Status = 'Cancelled', CancelledAt = GETDATE(),
                                   CancellationReason = @Reason, AmountDue = 0, PaymentStatus = 'Cancelled'
                            WHERE Id = @Id;", new { booking.Id, Reason = reason ?? "Seat hold cancelled by customer." }, transaction);

                        await connection.ExecuteAsync(@"
                            UPDATE Seats SET Status = 'Available', BookingId = NULL, HeldUntil = NULL, UpdatedAt = GETDATE()
                            WHERE BookingId = @BookingId AND Status = 'Held';", new { BookingId = booking.Id }, transaction);

                        await connection.ExecuteAsync(@"
                            UPDATE WaitlistEntries SET Status = 'Expired'
                            WHERE OfferedBookingId = @BookingId AND Status = 'Converted';",
                            new { BookingId = booking.Id }, transaction);

                        transaction.Commit();
                        await _waitlist.NotifyAvailableSeatsAsync(eventId);
                        return await GetBookingForUserAsync(bookingId, userId);
                    }

                    if (booking.Status != "Confirmed")
                        throw new ApiException($"This booking is {booking.Status.ToLowerInvariant()} and cannot be cancelled.", 409, "BOOKING_NOT_CANCELLABLE");

                    var preview = await BuildPreviewAsync(connection, booking, eventRow);
                    if (!preview.CanCancel)
                        throw new ApiException(preview.Message, 409, "CANCELLATION_NOT_ALLOWED");

                    var existing = await connection.ExecuteScalarAsync<int?>(@"
                        SELECT TOP 1 Id FROM CancellationRequests
                        WHERE BookingId = @BookingId AND Status = 'Pending'", new { BookingId = booking.Id }, transaction);
                    if (existing.HasValue)
                        throw new ApiException("You already have a cancellation request pending review for this booking.",
                            409, "CANCELLATION_PENDING");

                    var policy = await _policies.GetPolicyAsync(eventRow.EventId);
                    var organizerChanged = eventRow.Status is "Postponed" or "Cancelled";
                    var quote = organizerChanged
                        ? RefundPolicyService.FullRefund(policy, booking.AmountPaid, eventRow.EventDate)
                        : _policies.Quote(policy, booking.AmountPaid, eventRow.EventDate);

                    requestId = await connection.ExecuteScalarAsync<int>(@"
                        INSERT INTO CancellationRequests
                            (BookingId, EventId, UserId, Reason, Status, RequestedAt, PolicyId, MatchedTierHours,
                             RefundPercent, RefundAmount, CancellationFee)
                        VALUES
                            (@BookingId, @EventId, @UserId, @Reason, 'Pending', GETDATE(), @PolicyId, @TierHours,
                             @RefundPercent, @RefundAmount, @Fee);
                        SELECT CAST(SCOPE_IDENTITY() AS INT);",
                        new
                        {
                            BookingId = booking.Id, EventId = booking.EventId, booking.UserId,
                            Reason = reason, PolicyId = policy.PolicyId, TierHours = quote.MatchedTierHours,
                            RefundPercent = quote.Percent, RefundAmount = quote.RefundAmount, Fee = quote.CancellationFee
                        }, transaction);

                    var refundId = await connection.ExecuteScalarAsync<int>(@"
                        INSERT INTO Refunds
                            (BookingId, EventId, UserId, AmountPaid, RefundPercent, RefundAmount, CancellationFee,
                             Status, Reason, PolicyId, RequestedAt)
                        VALUES
                            (@BookingId, @EventId, @UserId, @AmountPaid, @RefundPercent, @RefundAmount, @Fee,
                             'Pending', @Reason, @PolicyId, GETDATE());
                        SELECT CAST(SCOPE_IDENTITY() AS INT);",
                        new
                        {
                            BookingId = booking.Id, EventId = booking.EventId, booking.UserId,
                            AmountPaid = booking.AmountPaid, RefundPercent = quote.Percent,
                            RefundAmount = quote.RefundAmount, Fee = quote.CancellationFee,
                            Reason = reason ?? "Customer cancellation request", PolicyId = policy.PolicyId
                        }, transaction);

                    await connection.ExecuteAsync(
                        "UPDATE CancellationRequests SET RefundId = @RefundId WHERE Id = @Id",
                        new { RefundId = refundId, Id = requestId }, transaction);

                    await BookingService.AuditAsync(connection, transaction, userId, "CANCELLATION_REQUESTED",
                        "Booking", booking.Id.ToString(), $"{quote.Percent}% refund, {quote.RefundAmount:N2} BDT.");

                    if (!policy.RequiresApproval || organizerChanged)
                    {
                        await ApproveInternalAsync(connection, transaction, requestId, null,
                            organizerChanged
                                ? "Auto-approved: organizer postponed/cancelled the event."
                                : "Auto-approved by event policy.");
                        autoApproved = true;
                    }

                    transaction.Commit();
                }
                catch
                {
                    if (transaction.Connection is not null) transaction.Rollback();
                    throw;
                }
            }

            var result = await GetBookingForUserAsync(bookingId, userId);

            var organizerId = await GetOrganizerIdAsync(eventId);
            await _notifications.SendAsync(result.UserId, eventId, bookingId, new[] { "InApp", "Email" },
                autoApproved ? "Cancellation confirmed" : "Cancellation request received",
                autoApproved
                    ? $"Your booking {result.BookingCode} has been cancelled. Refund {result.Refund?.RefundAmount:N2} BDT ({result.Refund?.RefundPercent}%) has been approved and is being processed."
                    : $"We received your cancellation request for booking {result.BookingCode}. The organizer will review it shortly. Estimated refund: {result.Refund?.RefundAmount:N2} BDT ({result.Refund?.RefundPercent}%).");

            if (organizerId.HasValue && !autoApproved)
            {
                await _notifications.SendAsync(organizerId, eventId, bookingId, new[] { "InApp", "Email" },
                    "New cancellation request",
                    $"A customer requested cancellation for booking {result.BookingCode} ({result.EventName}). Estimated refund {result.Refund?.RefundAmount:N2} BDT. Review it in the organizer console.");
            }

            return result;
        }

        private async Task<BookingDto> GetBookingForUserAsync(int bookingId, int userId)
        {
            using var connection = await _context.OpenAsync();
            var row = await connection.QueryFirstOrDefaultAsync<BookingRow>(
                $"{BookingService.BookingSelect} WHERE b.Id = @Id AND b.UserId = @UserId",
                new { Id = bookingId, UserId = userId })
                ?? throw new ApiException("Booking not found.", 404, "BOOKING_NOT_FOUND");
            return BookingService.Map(row);
        }

        private async Task<int?> GetOrganizerIdAsync(int eventId)
        {
            using var connection = await _context.OpenAsync();
            return await connection.ExecuteScalarAsync<int?>(
                "SELECT OrganizerId FROM Events WHERE EventId = @EventId", new { EventId = eventId });
        }

        /* --------------------------- review queue --------------------------- */

        public async Task<List<CancellationRequestDto>> GetRequestsAsync(int? organizerId = null, int? eventId = null, string? status = null)
        {
            var where = new List<string> { "1 = 1" };
            if (organizerId.HasValue) where.Add("e.OrganizerId = @OrganizerId");
            if (eventId.HasValue) where.Add("cr.EventId = @EventId");
            if (!string.IsNullOrWhiteSpace(status)) where.Add("cr.Status = @Status");

            var sql = $@"
                SELECT cr.Id, cr.BookingId, b.BookingCode, cr.EventId, e.EventName, u.FullName AS CustomerName,
                       u.Email AS CustomerEmail, b.NumberOfSeats, b.AmountPaid, cr.Status, cr.Reason, cr.RequestedAt,
                       cr.RefundPercent, cr.RefundAmount, cr.CancellationFee, cr.ReviewNotes, cr.ReviewedAt,
                       cr.UserId, cr.RefundId, cr.PolicyId, cr.MatchedTierHours, cr.ReviewedBy, e.OrganizerId
                FROM CancellationRequests cr
                INNER JOIN EventBooking b ON b.Id = cr.BookingId
                INNER JOIN Events e ON e.EventId = cr.EventId
                INNER JOIN userinfo u ON u.Id = cr.UserId
                WHERE {string.Join(" AND ", where)}
                ORDER BY CASE WHEN cr.Status = 'Pending' THEN 0 ELSE 1 END, cr.RequestedAt DESC";

            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<CancellationRequestRow>(sql, new
            {
                OrganizerId = organizerId, EventId = eventId, Status = status
            });
            return rows.Select(MapRequest).ToList();
        }

        private static CancellationRequestDto MapRequest(CancellationRequestRow r) => new(
            r.Id, r.BookingId, r.BookingCode ?? "", r.EventId, r.EventName ?? "", r.CustomerName ?? "",
            r.CustomerEmail ?? "", r.NumberOfSeats, r.AmountPaid, r.Status, r.Reason, r.RequestedAt,
            r.RefundPercent, r.RefundAmount, r.CancellationFee, r.ReviewNotes, r.ReviewedAt);

        public async Task<BookingDto> ApproveAsync(int requestId, CurrentUser reviewer, string? notes)
        {
            int bookingId;
            using (var connection = await _context.OpenAsync())
            using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
            {
                try
                {
                    var request = await connection.QueryFirstOrDefaultAsync<CancellationRequestRow>(@"
                        SELECT cr.*, e.OrganizerId FROM CancellationRequests cr WITH (UPDLOCK, HOLDLOCK)
                        INNER JOIN Events e ON e.EventId = cr.EventId
                        WHERE cr.Id = @Id", new { Id = requestId }, transaction)
                        ?? throw new ApiException("Cancellation request not found.", 404, "REQUEST_NOT_FOUND");

                    EnsureReviewer(reviewer, request.OrganizerId);
                    if (request.Status != "Pending")
                        throw new ApiException($"This request is already {request.Status.ToLowerInvariant()}.", 409, "REQUEST_CLOSED");

                    bookingId = request.BookingId;
                    await ApproveInternalAsync(connection, transaction, requestId, reviewer.Id, notes);
                    transaction.Commit();
                }
                catch
                {
                    if (transaction.Connection is not null) transaction.Rollback();
                    throw;
                }
            }

            var booking = BookingService.Map(await LoadBookingAsync(bookingId));
            await _notifications.SendAsync(booking.UserId, booking.EventId, bookingId, new[] { "Email", "SMS", "InApp" },
                "Cancellation approved",
                $"Your cancellation for booking {booking.BookingCode} ({booking.EventName}) was approved. " +
                $"Refund: {booking.Refund?.RefundAmount:N2} BDT ({booking.Refund?.RefundPercent}%). You will be notified once the refund is processed.");

            await _waitlist.NotifyAvailableSeatsAsync(booking.EventId);
            return booking;
        }

        public async Task<CancellationRequestDto> RejectAsync(int requestId, CurrentUser reviewer, string? notes)
        {
            using var connection = await _context.OpenAsync();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            CancellationRequestRow request;
            try
            {
                request = await connection.QueryFirstOrDefaultAsync<CancellationRequestRow>(@"
                    SELECT cr.*, e.OrganizerId FROM CancellationRequests cr WITH (UPDLOCK, HOLDLOCK)
                    INNER JOIN Events e ON e.EventId = cr.EventId
                    WHERE cr.Id = @Id", new { Id = requestId }, transaction)
                    ?? throw new ApiException("Cancellation request not found.", 404, "REQUEST_NOT_FOUND");

                EnsureReviewer(reviewer, request.OrganizerId);
                if (request.Status != "Pending")
                    throw new ApiException($"This request is already {request.Status.ToLowerInvariant()}.", 409, "REQUEST_CLOSED");

                await connection.ExecuteAsync(@"
                    UPDATE CancellationRequests SET Status = 'Rejected', ReviewedBy = @Reviewer, ReviewedAt = GETDATE(),
                           ReviewNotes = @Notes WHERE Id = @Id;",
                    new { Reviewer = reviewer.Id, Notes = notes, Id = requestId }, transaction);

                if (request.RefundId.HasValue)
                {
                    await connection.ExecuteAsync(@"
                        UPDATE Refunds SET Status = 'Rejected', ReviewedBy = @Reviewer, ReviewedAt = GETDATE(),
                               Notes = @Notes WHERE RefundId = @RefundId;",
                        new { Reviewer = reviewer.Id, Notes = notes, RefundId = request.RefundId.Value }, transaction);
                }

                await BookingService.AuditAsync(connection, transaction, reviewer.Id, "CANCELLATION_REJECTED",
                    "CancellationRequest", requestId.ToString(), notes);
                transaction.Commit();
            }
            catch
            {
                if (transaction.Connection is not null) transaction.Rollback();
                throw;
            }

            await _notifications.SendAsync(request.UserId, request.EventId, request.BookingId, new[] { "Email", "InApp" },
                "Cancellation request rejected",
                $"Your cancellation request for booking {request.BookingCode} was rejected by the organizer. " +
                (string.IsNullOrWhiteSpace(notes) ? "Please contact the organizer for more information." : $"Reason: {notes}"));

            return MapRequest(new CancellationRequestRow
            {
                Id = request.Id, BookingId = request.BookingId, BookingCode = request.BookingCode,
                EventId = request.EventId, EventName = request.EventName, CustomerName = request.CustomerName,
                CustomerEmail = request.CustomerEmail, NumberOfSeats = request.NumberOfSeats,
                AmountPaid = request.AmountPaid, Status = "Rejected", Reason = request.Reason,
                RequestedAt = request.RequestedAt, RefundPercent = request.RefundPercent,
                RefundAmount = request.RefundAmount, CancellationFee = request.CancellationFee,
                ReviewNotes = notes, ReviewedAt = DateTime.Now
            });
        }

        private static void EnsureReviewer(CurrentUser reviewer, int? organizerId)
        {
            if (reviewer.IsAdmin) return;
            if (organizerId != reviewer.Id)
                throw new ApiException("You can only review cancellations for your own events.", 403, "FORBIDDEN");
        }

        private async Task ApproveInternalAsync(IDbConnection connection, IDbTransaction transaction,
            int requestId, int? reviewerId, string? notes)
        {
            var request = await connection.QueryFirstAsync<CancellationRequestRow>(
                "SELECT * FROM CancellationRequests WHERE Id = @Id", new { Id = requestId }, transaction);

            await connection.ExecuteAsync(@"
                UPDATE CancellationRequests SET Status = 'Approved', ReviewedBy = @Reviewer, ReviewedAt = GETDATE(),
                       ReviewNotes = @Notes WHERE Id = @Id;",
                new { Reviewer = reviewerId, Notes = notes, Id = requestId }, transaction);

            if (request.RefundId.HasValue)
            {
                await connection.ExecuteAsync(@"
                    UPDATE Refunds SET Status = 'Approved', ReviewedBy = @Reviewer, ReviewedAt = GETDATE(),
                           Notes = @Notes WHERE RefundId = @RefundId AND Status = 'Pending';",
                    new { Reviewer = reviewerId, Notes = notes, RefundId = request.RefundId.Value }, transaction);
            }

            await connection.ExecuteAsync(@"
                UPDATE EventBooking SET Status = 'Cancelled', CancelledAt = GETDATE(),
                       CancellationReason = COALESCE(CancellationReason, @Reason)
                WHERE Id = @BookingId AND Status = 'Confirmed';",
                new { BookingId = request.BookingId, Reason = request.Reason ?? "Cancellation approved." }, transaction);

            await connection.ExecuteAsync(@"
                UPDATE Seats SET Status = 'Available', BookingId = NULL, HeldUntil = NULL, UpdatedAt = GETDATE()
                WHERE BookingId = @BookingId AND Status IN ('Booked','Held');",
                new { BookingId = request.BookingId }, transaction);

            await BookingService.AuditAsync(connection, transaction, reviewerId, "CANCELLATION_APPROVED",
                "Booking", request.BookingId.ToString(), $"Refund {request.RefundAmount:N2} BDT.");
        }

        /* ---------------------------- refunds ------------------------------- */

        public async Task<List<RefundDto>> GetRefundsAsync(int? organizerId = null, int? eventId = null, string? status = null)
        {
            var where = new List<string> { "1 = 1" };
            if (organizerId.HasValue) where.Add("e.OrganizerId = @OrganizerId");
            if (eventId.HasValue) where.Add("r.EventId = @EventId");
            if (!string.IsNullOrWhiteSpace(status)) where.Add("r.Status = @Status");

            var sql = $@"
                SELECT r.RefundId, r.BookingId, b.BookingCode, r.EventId, e.EventName, u.FullName AS CustomerName,
                       u.Email AS CustomerEmail, r.UserId, r.AmountPaid, r.RefundPercent, r.RefundAmount,
                       r.CancellationFee, r.Status, r.Reason, r.RequestedAt, r.ReviewedAt, r.ProcessedAt,
                       r.TransactionRef, e.OrganizerId, r.RefundMethod, r.RefundAccount, r.GatewayName,
                       r.GatewayRef, r.GatewayStatus, r.GatewayMessage,
                       b.PaymentMethod AS OriginalPaymentMethod, b.PaymentNumber AS OriginalPaymentNumber
                FROM Refunds r
                INNER JOIN EventBooking b ON b.Id = r.BookingId
                INNER JOIN Events e ON e.EventId = r.EventId
                INNER JOIN userinfo u ON u.Id = r.UserId
                WHERE {string.Join(" AND ", where)}
                ORDER BY CASE r.Status WHEN 'Pending' THEN 0 WHEN 'Approved' THEN 1 WHEN 'Processing' THEN 2 ELSE 3 END,
                         r.RequestedAt DESC";

            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<RefundRow>(sql, new
            {
                OrganizerId = organizerId, EventId = eventId, Status = status
            });
            return rows.Select(MapRefund).ToList();
        }

        /// <summary>Single place that turns a RefundRow into the API shape, including the payout channel.</summary>
        public static RefundDto MapRefund(RefundRow r) => new(
            r.RefundId, r.BookingId, r.BookingCode ?? "", r.EventId, r.EventName ?? "", r.CustomerName ?? "",
            r.CustomerEmail ?? "", r.AmountPaid, r.RefundPercent, r.RefundAmount, r.CancellationFee,
            r.Status, r.Reason, r.RequestedAt, r.ReviewedAt, r.ProcessedAt, r.TransactionRef,
            r.RefundMethod, r.RefundAccount, r.GatewayName, r.GatewayRef,
            r.OriginalPaymentMethod, r.OriginalPaymentNumber);

        /// <summary>
        /// Payout endpoint. Resolves the refund channel (explicit choice, or the original
        /// payment method when "original" is requested), sends the money through the
        /// configured gateway and records the gateway reference on the refund.
        /// </summary>
        public async Task<RefundDto> ProcessRefundAsync(int refundId, CurrentUser reviewer,
            RefundProcessRequest? request = null)
        {
            using var connection = await _context.OpenAsync();

            // 1. Load and validate the refund.
            var refund = await connection.QueryFirstOrDefaultAsync<RefundRow>(@"
                SELECT r.*, e.OrganizerId, b.BookingCode, e.EventName, u.FullName AS CustomerName,
                       u.Email AS CustomerEmail, u.Phone AS CustomerPhone,
                       b.PaymentMethod AS OriginalPaymentMethod, b.PaymentNumber AS OriginalPaymentNumber
                FROM Refunds r
                INNER JOIN Events e ON e.EventId = r.EventId
                INNER JOIN EventBooking b ON b.Id = r.BookingId
                INNER JOIN userinfo u ON u.Id = r.UserId
                WHERE r.RefundId = @Id", new { Id = refundId })
                ?? throw new ApiException("Refund not found.", 404, "REFUND_NOT_FOUND");

            EnsureReviewer(reviewer, refund.OrganizerId);

            if (refund.Status == "Processed")
                throw new ApiException("This refund is already processed.", 409, "REFUND_PROCESSED");
            // "Failed" is retryable: a gateway hiccup must not strand the customer's money.
            if (refund.Status is not ("Approved" or "Processing" or "Failed"))
                throw new ApiException("Only approved refunds can be processed.", 409, "REFUND_NOT_APPROVED");

            // 2. Resolve which channel the money goes back through.
            var (channel, account) = ResolveRefundChannel(refund, request);

            // 3. Ask the gateway to move the money. This happens OUTSIDE the DB transaction:
            //    a slow/failing wallet provider must not hold a SQL lock.
            var gateway = _gateways.Active;
            var gatewayResult = await gateway.RefundAsync(new RefundGatewayRequest(
                refund.BookingId, channel, account, refund.RefundAmount,
                refund.Reason ?? "Customer refund",
                null, null));

            // 4. Persist the outcome.
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            Guid? sessionToken = null;
            try
            {
                var reference = gatewayResult.GatewayRef
                                ?? "RFD-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

                await connection.ExecuteAsync(@"
                    UPDATE Refunds SET
                        Status = @Status, ProcessedAt = CASE WHEN @Status = 'Processed' THEN GETDATE() ELSE ProcessedAt END,
                        TransactionRef = @Reference, RefundMethod = @Channel, RefundAccount = @Account,
                        GatewayName = @Gateway, GatewayRef = @GatewayRef, GatewayStatus = @GatewayStatus,
                        GatewayMessage = @GatewayMessage, Notes = @GatewayMessage
                    WHERE RefundId = @Id;",
                    new
                    {
                        Status = gatewayResult.Success ? "Processed" : "Failed",
                        Reference = reference,
                        Channel = channel,
                        Account = account,
                        Gateway = gatewayResult.GatewayName ?? gateway.Name,
                        GatewayRef = gatewayResult.GatewayRef,
                        GatewayStatus = gatewayResult.Status,
                        GatewayMessage = gatewayResult.Message,
                        Id = refundId
                    }, transaction);

                await connection.ExecuteAsync(@"
                    INSERT INTO PaymentGatewayTransactions
                        (BookingId, UserId, Direction, GatewayName, GatewayRefundId, Amount, Channel, Account,
                         Status, Message, RawResponse, CreatedAt)
                    VALUES (@BookingId, @UserId, 'Refund', @GatewayName, @GatewayRefundId, @Amount, @Channel,
                            @Account, @Status, @Message, @Raw, GETDATE());",
                    new
                    {
                        refund.BookingId, refund.UserId,
                        GatewayName = gatewayResult.GatewayName ?? gateway.Name,
                        GatewayRefundId = gatewayResult.GatewayRef,
                        Amount = refund.RefundAmount,
                        Channel = channel,
                        Account = account,
                        Status = gatewayResult.Status,
                        Message = gatewayResult.Message,
                        Raw = gatewayResult.Raw
                    }, transaction);

                if (gatewayResult.Success)
                {
                    await connection.ExecuteAsync(@"
                        UPDATE EventBooking SET Status = 'Refunded', PaymentStatus = 'Refunded'
                        WHERE Id = @BookingId AND Status = 'Cancelled';",
                        new { refund.BookingId }, transaction);

                    await connection.ExecuteAsync(@"
                        INSERT INTO PaymentHistory
                            (UserId, BookingId, PaymentAmount, PaymentDate, PaymentMethod, PaymentNumber,
                             TransactionRef, PaymentType, Status, GatewayName, GatewayPaymentId)
                        VALUES (@UserId, @BookingId, @Amount, GETDATE(), @Channel, @Account,
                                @Reference, 'Refund', 'Completed', @GatewayName, @GatewayRef);",
                        new
                        {
                            refund.UserId, BookingId = refund.BookingId, Amount = refund.RefundAmount,
                            Channel = channel, Account = account, Reference = reference,
                            GatewayName = gatewayResult.GatewayName ?? gateway.Name,
                            GatewayRef = gatewayResult.GatewayRef
                        }, transaction);
                }

                await BookingService.AuditAsync(connection, transaction, reviewer.Id,
                    gatewayResult.Success ? "REFUND_PROCESSED" : "REFUND_FAILED",
                    "Refund", refundId.ToString(),
                    $"{refund.RefundAmount:N2} BDT via {channel} ({account}) through {gatewayResult.GatewayName}. {gatewayResult.Message}");

                transaction.Commit();
            }
            catch
            {
                if (transaction.Connection is not null) transaction.Rollback();
                throw;
            }

            if (!gatewayResult.Success)
            {
                throw new ApiException(
                    $"The {channel} refund could not be completed: {gatewayResult.Message} " +
                    "The refund is still queued — fix the details and try again.",
                    502, "REFUND_GATEWAY_FAILED");
            }

            await _notifications.SendAsync(refund.UserId, refund.EventId, refund.BookingId,
                new[] { "Email", "SMS", "InApp" }, "Refund processed",
                $"Your refund of {refund.RefundAmount:N2} BDT for booking {refund.BookingCode} ({refund.EventName}) " +
                $"has been sent back to your {ChannelLabel(channel)} {account}. " +
                $"Gateway reference: {gatewayResult.GatewayRef}. Transaction reference: {refund.TransactionRef ?? ""}.");

            return await LoadRefundDtoAsync(refundId);
        }

        /// <summary>
        /// "original" (default) sends the money back to the wallet/card the customer paid with.
        /// An explicit channel lets the organizer override it (e.g. cash at the counter).
        /// </summary>
        private static (string Channel, string? Account) ResolveRefundChannel(RefundRow refund, RefundProcessRequest? request)
        {
            var requested = request?.RefundMethod?.Trim().ToLowerInvariant();

            if (string.IsNullOrWhiteSpace(requested) || requested == "original")
            {
                var original = (refund.OriginalPaymentMethod ?? refund.RefundMethod ?? "bkash").Trim().ToLowerInvariant();
                var originalAccount = refund.OriginalPaymentNumber;

                if (original is "bkash" or "nagad" or "rocket" && string.IsNullOrWhiteSpace(originalAccount))
                    originalAccount = refund.RefundAccount;

                return (original, originalAccount);
            }

            var allowed = new[] { "bkash", "nagad", "rocket", "card", "bank", "cash" };
            if (!allowed.Contains(requested))
                throw new ApiException(
                    $"Unsupported refund method '{requested}'. Use one of: {string.Join(", ", allowed)}.",
                    400, "INVALID_REFUND_METHOD");

            var account = request?.RefundAccount?.Trim();
            if (string.IsNullOrWhiteSpace(account)) account = refund.RefundAccount;

            if (requested != "cash" && string.IsNullOrWhiteSpace(account))
                throw new ApiException($"A {ChannelLabel(requested)} refund needs a destination account.",
                    400, "REFUND_ACCOUNT_REQUIRED");

            return (requested, account);
        }

        private static string ChannelLabel(string channel) => channel switch
        {
            "bkash" => "bKash wallet",
            "nagad" => "Nagad wallet",
            "rocket" => "Rocket wallet",
            "card" => "card",
            "bank" => "bank account",
            "cash" => "cash",
            _ => channel
        };

        private async Task<RefundDto> LoadRefundDtoAsync(int refundId)
        {
            using var connection = await _context.OpenAsync();
            var row = await connection.QueryFirstAsync<RefundRow>(@"
                SELECT r.*, b.BookingCode, e.EventName, u.FullName AS CustomerName, u.Email AS CustomerEmail,
                       b.PaymentMethod AS OriginalPaymentMethod, b.PaymentNumber AS OriginalPaymentNumber
                FROM Refunds r
                INNER JOIN EventBooking b ON b.Id = r.BookingId
                INNER JOIN Events e ON e.EventId = r.EventId
                INNER JOIN userinfo u ON u.Id = r.UserId
                WHERE r.RefundId = @Id", new { Id = refundId });
            return MapRefund(row);
        }

        /* --------------------- organizer-driven refunds --------------------- */

        public async Task<BookingDto> RequestPostponementRefundAsync(int bookingId, int userId)
        {
            using var connection = await _context.OpenAsync();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            int eventId;
            try
            {
                var booking = await connection.QueryFirstOrDefaultAsync<BookingRow>(
                    "SELECT * FROM EventBooking WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id", new { Id = bookingId }, transaction)
                    ?? throw new ApiException("Booking not found.", 404, "BOOKING_NOT_FOUND");
                if (booking.UserId != userId) throw new ApiException("You do not own this booking.", 403, "FORBIDDEN");

                var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                    "SELECT * FROM Events WHERE EventId = @EventId", new { EventId = booking.EventId }, transaction)
                    ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
                eventId = eventRow.EventId;

                if (eventRow.Status != "Postponed" && eventRow.Status != "Cancelled")
                    throw new ApiException("A full refund is only available when the organizer postpones or cancels the event.",
                        409, "NOT_ELIGIBLE");
                if (booking.Status != "Confirmed")
                    throw new ApiException("Only confirmed bookings can be refunded.", 409, "BOOKING_NOT_CONFIRMED");

                var existing = await connection.ExecuteScalarAsync<int?>(
                    "SELECT TOP 1 Id FROM CancellationRequests WHERE BookingId = @BookingId AND Status IN ('Pending','Approved')",
                    new { BookingId = booking.Id }, transaction);
                if (existing.HasValue)
                    throw new ApiException("A cancellation/refund request already exists for this booking.", 409, "CANCELLATION_PENDING");

                var reason = eventRow.Status == "Cancelled"
                    ? "Event cancelled by organizer - full refund"
                    : "Event postponed by organizer - full refund";

                await connection.ExecuteAsync(@"
                    UPDATE EventBooking SET Status = 'Cancelled', CancelledAt = GETDATE(), CancellationReason = @Reason
                    WHERE Id = @Id;", new { booking.Id, Reason = reason }, transaction);

                await connection.ExecuteAsync(@"
                    UPDATE Seats SET Status = 'Available', BookingId = NULL, HeldUntil = NULL, UpdatedAt = GETDATE()
                    WHERE BookingId = @BookingId AND Status IN ('Booked','Held');",
                    new { BookingId = booking.Id }, transaction);

                var refundId = await connection.ExecuteScalarAsync<int>(@"
                    INSERT INTO Refunds
                        (BookingId, EventId, UserId, AmountPaid, RefundPercent, RefundAmount, CancellationFee,
                         Status, Reason, RequestedAt)
                    VALUES (@BookingId, @EventId, @UserId, @AmountPaid, 100, @AmountPaid, 0,
                            'Approved', @Reason, GETDATE());
                    SELECT CAST(SCOPE_IDENTITY() AS INT);",
                    new
                    {
                        BookingId = booking.Id, EventId = eventRow.EventId, booking.UserId,
                        AmountPaid = booking.AmountPaid, Reason = reason
                    }, transaction);

                await connection.ExecuteAsync(@"
                    INSERT INTO CancellationRequests
                        (BookingId, EventId, UserId, Reason, Status, RequestedAt, RefundPercent, RefundAmount,
                         CancellationFee, RefundId, ReviewedAt, ReviewNotes)
                    VALUES (@BookingId, @EventId, @UserId, @Reason, 'Approved', GETDATE(), 100, @AmountPaid,
                            0, @RefundId, GETDATE(), 'Auto-approved: organizer changed the event.');",
                    new
                    {
                        BookingId = booking.Id, EventId = eventRow.EventId, booking.UserId,
                        Reason = reason, AmountPaid = booking.AmountPaid, RefundId = refundId
                    }, transaction);

                await BookingService.AuditAsync(connection, transaction, userId, "REFUND_REQUESTED",
                    "Booking", booking.Id.ToString(), reason);
                transaction.Commit();
            }
            catch
            {
                if (transaction.Connection is not null) transaction.Rollback();
                throw;
            }

            var result = BookingService.Map(await LoadBookingAsync(bookingId));
            await _notifications.SendAsync(userId, eventId, bookingId, new[] { "Email", "SMS", "InApp" },
                "Full refund approved",
                $"Because the organizer changed {result.EventName}, a 100% refund of {result.Refund?.RefundAmount:N2} BDT has been approved for booking {result.BookingCode}.");
            await _waitlist.NotifyAvailableSeatsAsync(eventId);
            return result;
        }

        /// <summary>Cancels every active booking of an event with a 100% refund (organizer cancel).</summary>
        public async Task<(int Bookings, decimal RefundTotal, int Notified)> CancelEventBookingsAsync(int eventId,
            int actorId, string reason)
        {
            var cancelled = 0;
            decimal refundTotal = 0;
            var notified = 0;

            using var connection = await _context.OpenAsync();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            try
            {
                var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                    "SELECT * FROM Events WHERE EventId = @EventId", new { EventId = eventId }, transaction)
                    ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");

                var bookings = (await connection.QueryAsync<BookingRow>(@"
                    SELECT * FROM EventBooking WITH (UPDLOCK, HOLDLOCK)
                    WHERE EventId = @EventId AND Status IN ('Confirmed','PendingPayment','PendingApproval');",
                    new { EventId = eventId }, transaction)).ToList();

                foreach (var booking in bookings)
                {
                    var refundId = await connection.ExecuteScalarAsync<int>(@"
                        INSERT INTO Refunds
                            (BookingId, EventId, UserId, AmountPaid, RefundPercent, RefundAmount, CancellationFee,
                             Status, Reason, RequestedAt, ReviewedBy, ReviewedAt, Notes)
                        VALUES (@BookingId, @EventId, @UserId, @AmountPaid, 100, @AmountPaid, 0,
                                'Approved', @Reason, GETDATE(), @Actor, GETDATE(), 'Auto-approved: event cancelled.');
                        SELECT CAST(SCOPE_IDENTITY() AS INT);",
                        new
                        {
                            BookingId = booking.Id, EventId = eventId, booking.UserId,
                            AmountPaid = booking.AmountPaid, Reason = reason, Actor = actorId
                        }, transaction);

                    await connection.ExecuteAsync(@"
                        INSERT INTO CancellationRequests
                            (BookingId, EventId, UserId, Reason, Status, RequestedAt, RefundPercent, RefundAmount,
                             CancellationFee, RefundId, ReviewedBy, ReviewedAt, ReviewNotes)
                        VALUES (@BookingId, @EventId, @UserId, @Reason, 'Approved', GETDATE(), 100, @AmountPaid,
                                0, @RefundId, @Actor, GETDATE(), 'Event cancelled by organizer.');",
                        new
                        {
                            BookingId = booking.Id, EventId = eventId, booking.UserId, Reason = reason,
                            AmountPaid = booking.AmountPaid, RefundId = refundId, Actor = actorId
                        }, transaction);

                    await connection.ExecuteAsync(@"
                        UPDATE EventBooking SET Status = 'Cancelled', CancelledAt = GETDATE(), CancellationReason = @Reason
                        WHERE Id = @Id;", new { booking.Id, Reason = reason }, transaction);

                    await connection.ExecuteAsync(@"
                        UPDATE Seats SET Status = 'Blocked', BookingId = NULL, HeldUntil = NULL, UpdatedAt = GETDATE()
                        WHERE BookingId = @BookingId;", new { BookingId = booking.Id }, transaction);

                    refundTotal += booking.AmountPaid;
                    cancelled++;
                }

                var waitlistUsers = (await connection.QueryAsync<int>(@"
                    SELECT UserId FROM WaitlistEntries WHERE EventId = @EventId AND Status IN ('Waiting','Notified');",
                    new { EventId = eventId }, transaction)).ToList();

                await connection.ExecuteAsync(
                    "UPDATE WaitlistEntries SET Status = 'Cancelled' WHERE EventId = @EventId AND Status IN ('Waiting','Notified');",
                    new { EventId = eventId }, transaction);

                await BookingService.AuditAsync(connection, transaction, actorId, "EVENT_CANCELLED",
                    "Event", eventId.ToString(), $"{cancelled} bookings cancelled, {refundTotal:N2} BDT refundable.");

                transaction.Commit();

                foreach (var booking in bookings)
                {
                    await _notifications.SendAsync(booking.UserId, eventId, booking.Id, new[] { "Email", "SMS", "InApp" },
                        $"Event cancelled - {eventRow.EventName}",
                        $"We are sorry to inform you that {eventRow.EventName} has been cancelled. Reason: {reason}\n" +
                        $"A 100% refund of {booking.AmountPaid:N2} BDT has been approved for booking {booking.BookingCode} and is being processed.");
                    notified++;
                }

                foreach (var userId in waitlistUsers)
                {
                    await _notifications.SendAsync(userId, eventId, null, new[] { "Email", "InApp" },
                        $"Event cancelled - {eventRow.EventName}",
                        $"{eventRow.EventName} has been cancelled, so the waiting list is closed. Reason: {reason}");
                    notified++;
                }
            }
            catch
            {
                if (transaction.Connection is not null) transaction.Rollback();
                throw;
            }

            return (cancelled, refundTotal, notified);
        }

        public async Task<BookingRow> LoadBookingAsync(int bookingId)
        {
            using var connection = await _context.OpenAsync();
            return await connection.QueryFirstOrDefaultAsync<BookingRow>(
                $"{BookingService.BookingSelect} WHERE b.Id = @Id", new { Id = bookingId })
                ?? throw new ApiException("Booking not found.", 404, "BOOKING_NOT_FOUND");
        }
    }
}
