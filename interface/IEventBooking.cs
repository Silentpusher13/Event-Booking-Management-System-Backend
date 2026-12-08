using EventBookingManagementSystem.ViewModel;
using EventBookingManagementSystem.ViewModels;

namespace EventBookingManagementSystem.Interfaces
{
    public interface IEventBooking
    {
        Task<IEnumerable<EventBookingVM>> GetAllAsync();
        Task<EventBookingVM?> GetByIdAsync(int id);
        Task<int> CreateAsync(EventBookingVM booking);
        Task<bool> UpdateAsync(int id, PaymentMethodVM booking);
        Task<bool> DeleteAsync(int id);
        Task<IEnumerable<EventBookingVM>> GetByUserIdAsync(int userId);

    }
}
