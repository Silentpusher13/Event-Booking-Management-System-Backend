using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.ViewModel;

namespace EventBookingManagementSystem.Repositories
{
    public class AdministratorRep : IAdministrator
    {
        private readonly DapperContext _context;

        public AdministratorRep(DapperContext context)
        {
            _context = context;
        }

        // ---------- Login ----------
        public async Task<LoginVM?> LoginAsync(LoginVM login)
        {
            var sql = @"SELECT Email, Password
                        FROM userinfo
                        WHERE Email = @Email AND Password = @Password";

            using var connection = _context.CreateConnection();
            return await connection.QueryFirstOrDefaultAsync<LoginVM>(sql, login);
        }

        // ---------- Events ----------
        public async Task<int> CreateEventAsync(EventsVM eventVm)
        {
            var sql = @"
                INSERT INTO Events (EventName,Description, Location, EventDate, TicketPrice)
                VALUES (@EventName, @Description, @Location, @EventDate, @TicketPrice);
                SELECT CAST(SCOPE_IDENTITY() AS INT);
            ";

            using var connection = _context.CreateConnection();
            return await connection.ExecuteScalarAsync<int>(sql, eventVm);
        }

        public async Task<IEnumerable<EventsVM>> GetAllEventsAsync()
        {
            var sql = @"SELECT * FROM Events";

            using var connection = _context.CreateConnection();
            return await connection.QueryAsync<EventsVM>(sql);
        }

        public async Task<bool> UpdateEventAsync(int eventid, EventsVM eventVm)
        {
            var sql = @"
                UPDATE Events SET
                    EventName = @EventName,
                    Location = @Location,
                    EventDate = @EventDate,
                    TicketPrice = @TicketPrice
                WHERE EventId = @EventId
            ";

            using var connection = _context.CreateConnection();
            var rows = await connection.ExecuteAsync(sql, new
            {
                eventVm.EventName,
                eventVm.Location,
                eventVm.EventDate,
                eventVm.TicketPrice,
                EventId = eventid
            });

            return rows > 0;
        }

        public async Task<bool> DeleteEventAsync(int eventid)
        {
            var sql = @"DELETE FROM Events WHERE EventId = @EventId";

            using var connection = _context.CreateConnection();
            var rows = await connection.ExecuteAsync(sql, new { EventId = eventid });

            return rows > 0;
        }

        // ---------- Users ----------
        public async Task<IEnumerable<UsersVM>> GetAllUsersAsync()
        {
            var sql = @"SELECT * FROM userinfo";

            using var connection = _context.CreateConnection();
            return await connection.QueryAsync<UsersVM>(sql);
        }

        public async Task<bool> UpdateUserAsync(int id, UsersVM userVm)
        {
            var sql = @"
                UPDATE userinfo SET
                    FullName = @FullName,
                    Email = @Email
                WHERE Id = @Id
            ";

            using var connection = _context.CreateConnection();
            var rows = await connection.ExecuteAsync(sql, new
            {
                userVm.FullName,
                userVm.Email,
                Id = id
            });

            return rows > 0;
        }

        public async Task<bool> DeleteUserAsync(int id)
        {
            var sql = @"DELETE FROM userinfo WHERE Id = @Id";

            using var connection = _context.CreateConnection();
            var rows = await connection.ExecuteAsync(sql, new { Id = id });

            return rows > 0;
        }

        public Task<UsersVM?> UsersAsync(UsersVM login)
        {
            throw new NotImplementedException();
        }

        Task IAdministrator.AdministratorAsync(UsersVM login)
        {
            return UsersAsync(login);
        }

        public Task<IEnumerable<EventsVM>> GetAllEventsAsync(EventsVM eventVm)
        {
            throw new NotImplementedException();
        }
    }

       
    }

