using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.ViewModel;
using EventBookingManagementSystem.Repository;

namespace EventBookingManagementSystem.RepositoryImplementation
{
    public class EventsRep : IEvents
    {
        private readonly DapperContext _context;

        public EventsRep(DapperContext context)
        {
            _context = context;
        }

        public async Task<int> CreateEventAsync(EventsVM model)
        {
            var sql = @"INSERT INTO Events
                        (EventName, Description, EventDate, Location, TicketPrice,PhotoPath)
                        VALUES
                        (@EventName, @Description, @EventDate, @Location, @TicketPrice,@PhotoPath)";

            using var connection = _context.CreateConnection();
            return await connection.ExecuteAsync(sql, model);
        }

        public async Task<IEnumerable<EventsVM>> GetAllEventsAsync()
        {
            var sql = "SELECT * FROM Events";

            using var connection = _context.CreateConnection();
            return await connection.QueryAsync<EventsVM>(sql);
        }

        public async Task<EventsVM?> GetEventByIdAsync(int eventid)
        {
            var sql = "SELECT * FROM Events WHERE EventId = @EventId";

            using var connection = _context.CreateConnection();
            return await connection.QueryFirstOrDefaultAsync<EventsVM>(sql, new { EventId = eventid });
        }

        public async Task<int> UpdateEventAsync(int eventid, EventsVM model)
        {
            var sql = @"UPDATE Events SET
                        EventName = @EventName,
                        Description = @Description,
                        EventDate = @EventDate,
                        Location = @Location,
                        TicketPrice = @TicketPrice,
                        PhotoPath = @PhotoPath
                        WHERE EventId = @EventId";

            using var connection = _context.CreateConnection();
            return await connection.ExecuteAsync(sql, new
            {
                model.EventName,
                model.Description,
                model.EventDate,
                model.Location,
                model.TicketPrice,
                model.PhotoPath,
                EventId = eventid
            });
        }

        public async Task<int> DeleteEventAsync(int eventid)
        {
            var sql = "DELETE FROM Events WHERE EventId = @EventId";

            using var connection = _context.CreateConnection();
            return await connection.ExecuteAsync(sql, new { EventId = eventid });
        }

        public async Task<bool> EventExistsAsync(int eventid)
        {
            var sql = "SELECT COUNT(1) FROM Events WHERE EventId = @EventId";

            using var connection = _context.CreateConnection();
            var count = await connection.ExecuteScalarAsync<int>(sql, new { EventId = eventid });
            return count > 0;
        }
    }
}
