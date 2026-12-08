namespace EventBookingManagementSystem.ViewModels
{
    public class EventBookingVM
    {
        public int Id { get; set; }
        public int EventId { get; set; }
        public int UserId { get; set; }
        public int NumberOfSeats { get; set; }

        public DateTime EventDate { get; set; }

        public decimal PricePerSeat { get; set; }
        public decimal TotalAmount { get; set; }

        public DateTime BookingDate { get; set; }
        public string PaymentMethod {  get; set; }
        public decimal PaymentAmount { get; set; }
        public string PaymentNumber {  get; set; }
        public string EventName { get; set; }
    }
}
