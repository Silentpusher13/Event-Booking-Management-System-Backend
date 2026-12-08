namespace EventBookingManagementSystem.ViewModel
{
    public class EventDetailsVM
    {
        public int Id { get; set; }
        public int? EventId { get; set; }
        public string AttendeeName { get; set; } = string.Empty;
        public string AttendeeEmail { get; set; } = string.Empty;
        public int? TicketsBooked { get; set; }
        public decimal? TotalPrice { get; set; }
    }
}
