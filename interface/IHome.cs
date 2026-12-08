using EventBookingManagementSystem.ViewModels;

namespace EventBookingManagementSystem.Interfaces
{
    public interface IHome
    {
        Task<IEnumerable<HomeVM>> GetAllAsync();
        Task<HomeVM?> GetByIdAsync(int id);
        Task<int> CreateAsync(HomeVM home);
        Task<bool> UpdateAsync(int id, HomeVM home);
        Task<bool> DeleteAsync(int id);
    }
}
