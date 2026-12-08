using EventBookingManagementSystem.ViewModel;

namespace EventBookingManagementSystem.Interfaces
{
    public interface IAdministrator
    {
        Task<LoginVM?> LoginAsync(LoginVM login);

        // Events
        Task<int> CreateEventAsync(EventsVM eventVm);
        Task<IEnumerable<EventsVM>> GetAllEventsAsync();
        Task<bool> UpdateEventAsync(int eventid, EventsVM eventVm);
        Task<bool> DeleteEventAsync(int eventid);

        // Users
        Task<IEnumerable<UsersVM>> GetAllUsersAsync();
        Task<bool> UpdateUserAsync(int id, UsersVM userVm);
        Task<bool> DeleteUserAsync(int id);
        Task AdministratorAsync(UsersVM login);
    }
}
