namespace EventBookingManagementSystem.Models
{
    /* ------------------------------ auth ------------------------------- */
    public record LoginRequest(string Email, string Password);
    public record RegisterRequest(
        string FullName, string Email, string Password, string ConfirmPassword,
        string? Phone, string? Role, string? OrganizationName);

    public record UserDto(int Id, string FullName, string Email, string Role, string? Phone, string? OrganizationName);
    public record AuthResponse(string Token, DateTime ExpiresAt, UserDto User);

    /* ----------------------------- events ------------------------------ */
    public class EventUpsertRequest
    {
        public string EventName { get; set; } = "";
        public string? Description { get; set; }
        public string? Category { get; set; }
        public DateTime? EventDate { get; set; }
        public DateTime? EndDate { get; set; }
        public string Location { get; set; } = "";
        public string? Venue { get; set; }
        public string? Address { get; set; }
        public decimal TicketPrice { get; set; }
        public int TotalSeats { get; set; }
        public int SeatsPerRow { get; set; } = 10;
        public int MaxSeatsPerBooking { get; set; } = 6;
        public int ReservationHoldMinutes { get; set; } = 15;
        public bool WaitlistEnabled { get; set; } = true;
        public int CancellationDeadlineHours { get; set; } = 2;
        public string? SectionsJson { get; set; }
        public IFormFile? Banner { get; set; }
    }

    public record SectionAvailabilityDto(string Name, decimal PriceMultiplier, int Total, int Available, decimal Price);
    public record RefundTierDto(int MinHoursBeforeEvent, int RefundPercent);
    public record RefundPolicyDto(int PolicyId, string Name, string? Description, bool RequiresApproval, List<RefundTierDto> Tiers);
    public record SeatDto(long SeatId, string Section, string RowLabel, int SeatNumber, decimal Price);

    public record EventSummaryDto(
        int EventId, string EventName, string? Description, string? Category, DateTime EventDate,
        string Location, string? Venue, decimal TicketPrice, string? PhotoPath, string Status,
        int TotalSeats, int AvailableSeats, decimal MinPrice, string OrganizerName, bool WaitlistEnabled,
        DateTime? PostponedFromDate);

    public record EventDetailDto(
        int EventId, string EventName, string? Description, string? Category, DateTime EventDate,
        DateTime? EndDate, DateTime? DoorsOpenAt, string Location, string? Venue, string? Address,
        decimal TicketPrice, string? PhotoPath, string? BannerPath, string Status, int TotalSeats,
        int AvailableSeats, int MaxSeatsPerBooking, int ReservationHoldMinutes, bool WaitlistEnabled,
        int CancellationDeadlineHours, string OrganizerName, DateTime? PostponedFromDate,
        List<SectionAvailabilityDto> Sections, RefundPolicyDto RefundPolicy, int WaitlistCount,
        bool CanBook);

    /* ----------------------------- booking ----------------------------- */
    public record HoldRequest(int EventId, int NumberOfSeats, string? SectionPreference);
    public record PayRequest(string PaymentMethod, string PaymentNumber, decimal Amount);
    public record CancelBookingRequest(string? Reason);

    public record BookingDto(
        int Id, string BookingCode, int EventId, string EventName, DateTime EventDate, string EventLocation,
        int NumberOfSeats, string SeatList, decimal PricePerSeat, decimal BaseAmount, decimal ServiceFee,
        decimal Tax, decimal TotalAmount, decimal AmountPaid, decimal AmountDue, string Status,
        string PaymentStatus, string? PaymentMethod, string? PaymentNumber, DateTime BookingDate,
        DateTime? HoldExpiresAt, DateTime? ConfirmedAt, DateTime? CancelledAt, string? CancellationReason,
        string? TicketCode, bool CheckedIn, DateTime? CheckedInAt, int UserId, string CustomerName,
        string CustomerEmail, string Channel, CancellationSummaryDto? Cancellation, RefundSummaryDto? Refund,
        DateTime? SecsUntilHoldExpires = null);

    public record CancellationSummaryDto(int Id, string Status, int RefundPercent, decimal RefundAmount, decimal CancellationFee, DateTime RequestedAt, string? ReviewNotes);
    public record RefundSummaryDto(int RefundId, decimal RefundAmount, int RefundPercent, string Status, DateTime RequestedAt, DateTime? ProcessedAt, string? TransactionRef);

    public record CancellationPreviewDto(
        bool CanCancel, string Message, int RefundPercent, decimal RefundAmount, decimal CancellationFee,
        int? MatchedTierHours, decimal AmountPaid, int HoursUntilEvent, string PolicyName);

    /* ----------------------------- waitlist ---------------------------- */
    public record WaitlistJoinRequest(int SeatsRequested, string? SectionPreference);
    public record WaitlistEntryDto(
        int Id, int EventId, string EventName, DateTime EventDate, int UserId, string CustomerName,
        string CustomerEmail, string? CustomerPhone, int SeatsRequested, string? SectionPreference,
        decimal PriorityScore, string Status, DateTime JoinedAt, DateTime? NotifiedAt, DateTime? ClaimExpiresAt,
        int? OfferedBookingId, int Position);

    /* --------------------------- organizer ----------------------------- */
    public record PostponeRequest(DateTime NewDate, string? Reason);
    public record EventCancelRequest(string Reason);
    public record ReviewRequest(bool Approve, string? Notes);
    public record ManualBookingRequest(int EventId, int? UserId, string? CustomerEmail, int NumberOfSeats, string? SectionPreference, string? Notes);
    public record AnnouncementRequest(string Title, string Body, string Audience, List<string> Channels);
    public record PolicyUpsertRequest(string Name, string? Description, bool RequiresApproval, List<RefundTierDto> Tiers);
    public record SupportTicketRequest(int? EventId, string Subject, string Message);
    public record SupportReplyRequest(string Answer);
    public record ScanRequest(string TicketCode, string? Gate, int? EventId);

    public record OrganizerDashboardDto(
        int TotalEvents, int PublishedEvents, int TicketsSold, decimal Revenue, int PendingBookings,
        int PendingCancellations, int PendingRefunds, int WaitlistCount, decimal OccupancyRate,
        decimal CancellationRate, decimal RefundedAmount, List<EventSummaryDto> UpcomingEvents,
        List<BookingTrendPointDto> BookingTrend);

    public record BookingTrendPointDto(string Date, int Bookings, int Tickets, decimal Revenue);

    public record EventAnalyticsDto(
        int EventId, string EventName, DateTime EventDate, string Status, int TotalSeats, int TicketsSold,
        int AvailableSeats, decimal OccupancyRate, decimal GrossRevenue, decimal NetRevenue,
        decimal RefundedAmount, int ConfirmedBookings, int PendingBookings, int CancelledBookings,
        decimal CancellationRate, int CheckedIn, decimal AttendanceRate, int WaitlistWaiting,
        int WaitlistNotified, List<BookingTrendPointDto> BookingTrend, List<RefundTierDto> RefundTiers);

    public record ScanResultDto(
        string Result, string Message, string? TicketCode, int? BookingId, int? EventId, string? EventName,
        string? CustomerName, int? Seats, string? SeatList, DateTime? CheckedInAt, string? Gate, DateTime ScannedAt);

    public record AttendeeDto(
        int BookingId, string BookingCode, string CustomerName, string CustomerEmail, string? CustomerPhone,
        int NumberOfSeats, string SeatList, bool CheckedIn, DateTime? CheckedInAt, string Status, decimal AmountPaid);

    /* ---------------------------- notifications ------------------------ */
    public record NotificationDto(
        long Id, string Channel, string? Subject, string? Body, string Status, string? Recipient,
        int? EventId, int? BookingId, DateTime CreatedAt, DateTime? SentAt);

    public record SupportTicketDto(
        int Id, int UserId, string CustomerName, string CustomerEmail, int? EventId, string? EventName,
        string Subject, string Message, string Status, string? Answer, DateTime CreatedAt, DateTime? AnsweredAt);

    public record ApiMessageDto(string Message);
    public record CancelEventResultDto(int EventId, int CancelledBookings, decimal TotalRefund, int NotificationsSent, bool Deleted);
}

namespace EventBookingManagementSystem.Models
{
    public record CancellationRequestDto(
        int Id, int BookingId, string BookingCode, int EventId, string EventName, string CustomerName,
        string CustomerEmail, int NumberOfSeats, decimal AmountPaid, string Status, string? Reason,
        DateTime RequestedAt, int RefundPercent, decimal RefundAmount, decimal CancellationFee,
        string? ReviewNotes, DateTime? ReviewedAt);

    public record RefundDto(
        int RefundId, int BookingId, string BookingCode, int EventId, string EventName, string CustomerName,
        string CustomerEmail, decimal AmountPaid, int RefundPercent, decimal RefundAmount,
        decimal CancellationFee, string Status, string? Reason, DateTime RequestedAt,
        DateTime? ReviewedAt, DateTime? ProcessedAt, string? TransactionRef,
        string? RefundMethod = null, string? RefundAccount = null, string? GatewayName = null,
        string? GatewayRef = null, string? OriginalPaymentMethod = null, string? OriginalPaymentNumber = null);

    public record RefundProcessRequest(string? RefundMethod, string? RefundAccount);

    public record RefundMethodOption(string Value, string Label, bool NeedsAccount);

    public record GatewayStatusDto(string Name, string Mode, bool Active, bool Live, bool Reachable, string? Message);
}

namespace EventBookingManagementSystem.Models
{
    public record AdminUserDto(
        int Id, string FullName, string Email, string Role, string? Phone, string? OrganizationName,
        bool IsActive, DateTime CreatedAt, int Events, int Bookings);

    public record RoleChangeRequest(string Role);
    public record StatusChangeRequest(bool IsActive);
    public record AdminStatsDto(
        int TotalUsers, int Customers, int Organizers, int Admins, int TotalEvents, int PublishedEvents,
        int TotalBookings, int ConfirmedBookings, decimal GrossRevenue, int PendingRefunds,
        decimal PendingRefundAmount, decimal ProcessedRefundAmount, int WaitlistEntries);
}
