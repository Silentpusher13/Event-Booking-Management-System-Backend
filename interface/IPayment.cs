using EventBookingManagementSystem.ViewModel;

namespace EventBookingManagementSystem.Interfaces
{
    public interface IPayment
    {
        Task<IEnumerable<PaymentVM>> GetAllAsync();
        Task<PaymentVM?> GetByIdAsync(int id);
        Task<IEnumerable<PaymentVM>> GetByUserIdAsync(int userId);
        Task<bool> CreateAsync(PaymentVM payment);
        Task<bool> UpdateAsync(int id, PaymentVM payment);
        Task<bool> DeleteAsync(int id);
    }
}
