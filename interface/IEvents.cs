using EventBookingManagementSystem.ViewModel;

namespace EventBookingManagementSystem.Repository
{
    public interface IEvents
    {
        Task<int> CreateEventAsync(EventsVM model);
        Task<IEnumerable<EventsVM>> GetAllEventsAsync();
        Task<EventsVM?> GetEventByIdAsync(int eventid);
        Task<int> UpdateEventAsync(int eventid, EventsVM model);
        Task<int> DeleteEventAsync(int eventid);
        Task<bool> EventExistsAsync(int eventid);
    }
}
