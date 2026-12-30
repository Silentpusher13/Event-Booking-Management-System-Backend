namespace EventBookingManagementSystem.Models
{
    /* Plain Dapper row types. Keeping them separate from the API contracts makes the
       SELECT * queries explicit and avoids fragile positional mapping. */

    public class EventRow
    {
        public int EventId { get; set; }
        public int? OrganizerId { get; set; }
        public string EventName { get; set; } = "";
        public string? Description { get; set; }
        public string? Category { get; set; }
        public DateTime EventDate { get; set; }
        public DateTime? EndDate { get; set; }
        public DateTime? DoorsOpenAt { get; set; }
        public string Location { get; set; } = "";
        public string? Venue { get; set; }
        public string? Address { get; set; }
        public decimal TicketPrice { get; set; }
        public string? PhotoPath { get; set; }
        public string? BannerPath { get; set; }
        public string Status { get; set; } = "Draft";
        public int TotalSeats { get; set; }
        public int SeatsPerRow { get; set; } = 10;
        public int MaxSeatsPerBooking { get; set; } = 6;
        public int ReservationHoldMinutes { get; set; } = 15;
        public bool WaitlistEnabled { get; set; } = true;
        public int CancellationDeadlineHours { get; set; } = 2;
        public int? RefundPolicyId { get; set; }
        public DateTime? PostponedFromDate { get; set; }
        public string? CancellationReason { get; set; }
        public bool IsDeleted { get; set; }
        public DateTime? PublishedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }

        public string OrganizerName { get; set; } = "";
        public int AvailableSeats { get; set; }
        public decimal MinPrice { get; set; }
        public int WaitlistCount { get; set; }
    }

    public class BookingRow
    {
        public int Id { get; set; }
        public string BookingCode { get; set; } = "";
        public int EventId { get; set; }
        public int UserId { get; set; }
        public int NumberOfSeats { get; set; }
        public decimal PricePerSeat { get; set; }
        public decimal BaseAmount { get; set; }
        public decimal ServiceFee { get; set; }
        public decimal Tax { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal AmountPaid { get; set; }
        public decimal AmountDue { get; set; }
        public string Status { get; set; } = "";
        public DateTime BookingDate { get; set; }
        public DateTime EventDate { get; set; }
        public string? PaymentMethod { get; set; }
        public decimal PaymentAmount { get; set; }
        public string? PaymentNumber { get; set; }
        public string PaymentStatus { get; set; } = "";
        public string? EventName { get; set; }
        public string? SeatList { get; set; }
        public string? TicketCode { get; set; }
        public string Channel { get; set; } = "Online";
        public DateTime? HoldExpiresAt { get; set; }
        public DateTime? ConfirmedAt { get; set; }
        public DateTime? CancelledAt { get; set; }
        public string? CancellationReason { get; set; }
        public DateTime? CheckedInAt { get; set; }
        public string? CheckedInGate { get; set; }
        public int? CreatedByUserId { get; set; }
        public string? Notes { get; set; }
        public DateTime CreatedAt { get; set; }

        public string? EventLocation { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerEmail { get; set; }
        public string? CustomerPhone { get; set; }
        public int? OrganizerId { get; set; }

        public int? CancellationId { get; set; }
        public string? CancellationStatus { get; set; }
        public int? CancellationRefundPercent { get; set; }
        public decimal? CancellationRefundAmount { get; set; }
        public decimal? CancellationFee { get; set; }
        public DateTime? CancellationRequestedAt { get; set; }
        public string? CancellationReviewNotes { get; set; }

        public int? RefundId { get; set; }
        public decimal? RefundAmount { get; set; }
        public int? RefundPercent { get; set; }
        public string? RefundStatus { get; set; }
        public DateTime? RefundRequestedAt { get; set; }
        public DateTime? RefundProcessedAt { get; set; }
        public string? RefundTransactionRef { get; set; }
    }

    public class SeatRow
    {
        public long SeatId { get; set; }
        public int EventId { get; set; }
        public string Section { get; set; } = "";
        public string RowLabel { get; set; } = "";
        public int RowIndex { get; set; }
        public int SeatNumber { get; set; }
        public int SeatIndex { get; set; }
        public decimal PriceMultiplier { get; set; }
        public string Status { get; set; } = "Available";
        public DateTime? HeldUntil { get; set; }
        public int? BookingId { get; set; }
    }

    public class WaitlistRow
    {
        public int Id { get; set; }
        public int EventId { get; set; }
        public int UserId { get; set; }
        public int SeatsRequested { get; set; }
        public string? SectionPreference { get; set; }
        public decimal PriorityScore { get; set; }
        public string Status { get; set; } = "Waiting";
        public DateTime JoinedAt { get; set; }
        public DateTime? NotifiedAt { get; set; }
        public DateTime? ClaimExpiresAt { get; set; }
        public int? OfferedBookingId { get; set; }
        public string? Notes { get; set; }

        public string? EventName { get; set; }
        public DateTime? EventDate { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerEmail { get; set; }
        public string? CustomerPhone { get; set; }
        public int Position { get; set; }
        public int? OrganizerId { get; set; }
    }

    public class SectionAvailabilityRow
    {
        public string Section { get; set; } = "";
        public decimal PriceMultiplier { get; set; }
        public int Total { get; set; }
        public int Available { get; set; }
    }

    public class RefundPolicyRow
    {
        public int PolicyId { get; set; }
        public int? EventId { get; set; }
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public bool RequiresApproval { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }
}

namespace EventBookingManagementSystem.Models
{
    public class RefundTierRow
    {
        public int MinHoursBeforeEvent { get; set; }
        public int RefundPercent { get; set; }
    }

    public class NotificationRow
    {
        public long Id { get; set; }
        public string Channel { get; set; } = "";
        public string? Subject { get; set; }
        public string? Body { get; set; }
        public string Status { get; set; } = "";
        public string? Recipient { get; set; }
        public int? EventId { get; set; }
        public int? BookingId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? SentAt { get; set; }
    }

    public class AuditRow
    {
        public long Id { get; set; }
        public string Action { get; set; } = "";
        public string? Entity { get; set; }
        public string? EntityId { get; set; }
        public string? Details { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Actor { get; set; } = "";
    }

    public class AdminUserRow
    {
        public int Id { get; set; }
        public string FullName { get; set; } = "";
        public string Email { get; set; } = "";
        public string Role { get; set; } = "";
        public string? Phone { get; set; }
        public string? OrganizationName { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public int Events { get; set; }
        public int Bookings { get; set; }
    }

    public class SupportTicketRow
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string CustomerName { get; set; } = "";
        public string CustomerEmail { get; set; } = "";
        public int? EventId { get; set; }
        public string? EventName { get; set; }
        public string Subject { get; set; } = "";
        public string Message { get; set; } = "";
        public string Status { get; set; } = "";
        public string? Answer { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? AnsweredAt { get; set; }
    }

    public class BookingUserRow
    {
        public int UserId { get; set; }
        public int BookingId { get; set; }
    }

    public class ContactRow
    {
        public string? Email { get; set; }
        public string? Phone { get; set; }
    }
}

namespace EventBookingManagementSystem.Models
{
    public class CancellationRequestRow
    {
        public int Id { get; set; }
        public int BookingId { get; set; }
        public string? BookingCode { get; set; }
        public int EventId { get; set; }
        public string? EventName { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerEmail { get; set; }
        public int NumberOfSeats { get; set; }
        public decimal AmountPaid { get; set; }
        public string Status { get; set; } = "";
        public string? Reason { get; set; }
        public DateTime RequestedAt { get; set; }
        public int RefundPercent { get; set; }
        public decimal RefundAmount { get; set; }
        public decimal CancellationFee { get; set; }
        public string? ReviewNotes { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public int UserId { get; set; }
        public int? RefundId { get; set; }
        public int? PolicyId { get; set; }
        public int? MatchedTierHours { get; set; }
        public int? ReviewedBy { get; set; }
        public int? OrganizerId { get; set; }
    }

    public class RefundRow
    {
        public int RefundId { get; set; }
        public int BookingId { get; set; }
        public string? BookingCode { get; set; }
        public int EventId { get; set; }
        public string? EventName { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerEmail { get; set; }
        public int UserId { get; set; }
        public decimal AmountPaid { get; set; }
        public int RefundPercent { get; set; }
        public decimal RefundAmount { get; set; }
        public decimal CancellationFee { get; set; }
        public string Status { get; set; } = "";
        public string? Reason { get; set; }
        public DateTime RequestedAt { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public DateTime? ProcessedAt { get; set; }
        public string? TransactionRef { get; set; }
        public int? OrganizerId { get; set; }
        public string? RefundMethod { get; set; }
        public string? RefundAccount { get; set; }
        public string? GatewayName { get; set; }
        public string? GatewayRef { get; set; }
        public string? GatewayStatus { get; set; }
        public string? GatewayMessage { get; set; }
        public string? OriginalPaymentMethod { get; set; }
        public string? OriginalPaymentNumber { get; set; }
    }
}

namespace EventBookingManagementSystem.Models
{
    public class AttendeeRow
    {
        public int BookingId { get; set; }
        public string BookingCode { get; set; } = "";
        public string CustomerName { get; set; } = "";
        public string CustomerEmail { get; set; } = "";
        public string? CustomerPhone { get; set; }
        public int NumberOfSeats { get; set; }
        public string? SeatList { get; set; }
        public bool CheckedIn { get; set; }
        public DateTime? CheckedInAt { get; set; }
        public string Status { get; set; } = "";
        public decimal AmountPaid { get; set; }
    }

    public class ScanLogRow
    {
        public string Result { get; set; } = "";
        public string Message { get; set; } = "";
        public string? TicketCode { get; set; }
        public int? BookingId { get; set; }
        public int? EventId { get; set; }
        public string? EventName { get; set; }
        public string? Gate { get; set; }
        public DateTime ScannedAt { get; set; }
    }
}
