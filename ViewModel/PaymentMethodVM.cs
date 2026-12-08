namespace EventBookingManagementSystem.ViewModel
{
    public class PaymentMethodVM
    {
        public decimal? PaymentAmount {  get; set; }
        public string? PaymentMethod { get; set; } = string.Empty;
        public string? PaymentNumber { get; set; } = string.Empty;
    }
}
