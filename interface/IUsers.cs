using EventBookingManagementSystem.ViewModel;

namespace EventBookingManagementSystem.Repository
{
    public interface IUsers
    {
        Task<dynamic?> LoginAsync(LoginVM model);
        Task<bool> EmailExistsAsync(string email);
        Task<int> RegisterAsync(UsersVM model);
        Task<IEnumerable<dynamic>> GetAllUsersAsync();
        Task<bool> UserExistsAsync(int id);
        Task<bool> EmailExistsForUpdateAsync(string email, int id);
        Task<int> UpdateUserAsync(int id, UsersVM model);
        Task<int> DeleteUserAsync(int id);
        Task<dynamic?> GetUserByIdAsync(int id);

    }
}
