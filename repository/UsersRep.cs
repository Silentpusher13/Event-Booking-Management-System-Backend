using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Repository;
using EventBookingManagementSystem.ViewModel;
using static System.Object;

namespace EventBookingManagementSystem.RepositoryImplementation
{
    public class UsersRep : IUsers
    {
        private readonly DapperContext _context;

        public UsersRep(DapperContext context)
        {
            _context = context;
        }

        public async Task<dynamic?> LoginAsync(LoginVM model)
        {
            var query = @"SELECT * FROM userinfo 
                          WHERE Email = @Email AND Password = @Password";

            using var connection = _context.CreateConnection();
            return await connection.QueryFirstOrDefaultAsync(query, model);
        }

        public async Task<bool> EmailExistsAsync(string email)
        {
            var query = "SELECT COUNT(1) FROM userinfo WHERE Email = @Email";
            using var connection = _context.CreateConnection();
            return await connection.ExecuteScalarAsync<int>(query, new { Email = email }) > 0;
        }

        public async Task<int> RegisterAsync(UsersVM model)
        {
            var query = @"
                INSERT INTO userinfo (FullName, Email, Password, ConfirmPassword)
                VALUES (@FullName, @Email, @Password, @ConfirmPassword)";

            using var connection = _context.CreateConnection();
            return await connection.ExecuteAsync(query, model);
        }

        public async Task<IEnumerable<dynamic>> GetAllUsersAsync()
        {
            var query = "SELECT FullName, Email FROM userinfo";
            using var connection = _context.CreateConnection();
            return await connection.QueryAsync(query);
        }

        public async Task<bool> UserExistsAsync(int id)
        {
            var query = "SELECT COUNT(1) FROM userinfo WHERE Id = @Id";
            using var connection = _context.CreateConnection();
            return await connection.ExecuteScalarAsync<int>(query, new { Id = id }) > 0;
        }

        public async Task<bool> EmailExistsForUpdateAsync(string email, int id)
        {
            var query = @"SELECT COUNT(1) FROM userinfo 
                          WHERE Email = @Email AND Id <> @Id";

            using var connection = _context.CreateConnection();
            return await connection.ExecuteScalarAsync<int>(query, new { Email = email, Id = id }) > 0;
        }

        public async Task<int> UpdateUserAsync(int id, UsersVM model)
        {
            var query = @"
                UPDATE userinfo
                SET
                    FullName = COALESCE(NULLIF(@FullName,''), FullName),
                    Email = COALESCE(NULLIF(@Email,''), Email),
                    Password = COALESCE(NULLIF(@Password,''), Password),
                    ConfirmPassword = COALESCE(NULLIF(@ConfirmPassword,''), ConfirmPassword)
                WHERE Id = @Id";

            using var connection = _context.CreateConnection();
            return await connection.ExecuteAsync(query, new
            {
                Id = id,
                model.FullName,
                model.Email,
                model.Password,
                model.ConfirmPassword
            });
        }

        public async Task<int> DeleteUserAsync(int id)
        {
            var query = "DELETE FROM userinfo WHERE Id = @Id";
            using var connection = _context.CreateConnection();
            return await connection.ExecuteAsync(query, new { Id = id });
        }

        public Task<dynamic?> UsersAsync(UsersVM request)
        {
            throw new NotImplementedException();
        }

        public async Task<dynamic?> GetUserByIdAsync(int id)
        {
            var query = @"
        SELECT Id, FullName, Email, usertype
        FROM userinfo
        WHERE Id = @Id";

            using var connection = _context.CreateConnection();
            return await connection.QueryFirstOrDefaultAsync(query, new { Id = id });
        }

    }
}
