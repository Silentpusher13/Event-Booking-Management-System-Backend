using EventBookingManagementSystem.ViewModel;

namespace EventBookingManagementSystem.Repository
{
    public interface IEventDetail
    {
        Task<int> CreateEventDetailAsync(EventDetailsVM model);
        Task<IEnumerable<EventDetailsVM>> GetAllEventDetailsAsync();
        Task<EventDetailsVM?> GetEventDetailByIdAsync(int id);
        Task<int> UpdateEventDetailAsync(int id, EventDetailsVM model);
        Task<int> DeleteEventDetailAsync(int id);
        Task<bool> EventDetailExistsAsync(int id);
    }
}
