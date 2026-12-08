using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.ViewModels;
using static System.Object;

namespace EventBookingManagementSystem.Repositories
{
    public class HomeRep : IHome
    {
        private readonly DapperContext _context;

        public HomeRep(DapperContext context)
        {
            _context = context;
        }

        public async Task<IEnumerable<HomeVM>> GetAllAsync()
        {
            var sql = @"SELECT * FROM Home";

            using var connection = _context.CreateConnection();
            return await connection.QueryAsync<HomeVM>(sql);
        }

        public async Task<HomeVM?> GetByIdAsync(int id)
        {
            var sql = @"SELECT * FROM Home WHERE Id = @Id";

            using var connection = _context.CreateConnection();
            return await connection.QueryFirstOrDefaultAsync<HomeVM>(sql, new { Id = id });
        }

        public async Task<int> CreateAsync(HomeVM home)
        {
            var sql = @"
                INSERT INTO Home (Title, Description, CreatedDate)
                VALUES (@Title, @Description, @CreatedDate);
                SELECT CAST(SCOPE_IDENTITY() AS INT);
            ";

            home.CreatedDate = DateTime.UtcNow;

            using var connection = _context.CreateConnection();
            return await connection.ExecuteScalarAsync<int>(sql, home);
        }

        public async Task<bool> UpdateAsync(int id, HomeVM home)
        {
            var sql = @"
                UPDATE Home SET
                    Title = @Title,
                    Description = @Description
                WHERE Id = @Id
            ";

            using var connection = _context.CreateConnection();
            var rows = await connection.ExecuteAsync(sql, new
            {
                home.Title,
                home.Description,
                Id = id
            });

            return rows > 0;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var sql = @"DELETE FROM Home WHERE Id = @Id";

            using var connection = _context.CreateConnection();
            var rows = await connection.ExecuteAsync(sql, new { Id = id });

            return rows > 0;
        }
    }
}
