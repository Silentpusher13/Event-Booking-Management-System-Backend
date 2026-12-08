namespace EventBookingManagementSystem.ViewModel
{
    public class EventsVM
    {
        public int EventId { get; set; }

        public string EventName { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public DateTime EventDate { get; set; }

        public string Location { get; set; } = string.Empty;

        public decimal TicketPrice { get; set; }
        public IFormFile? Photo { get; set; }
        public string? PhotoPath { get; set; }
    }
}
