using System.ComponentModel.DataAnnotations;

namespace EventBookingManagementSystem.ViewModel
{
    public class PaymentVM
    {
        public int Id { get; set; }

        [Required]
        public int UserId { get; set; }

        [Required]
        public int BookingId { get; set; }

        [Required]
        public decimal PaymentAmount { get; set; }

        public DateTime PaymentDate { get; set; } = DateTime.UtcNow;
    }
}
