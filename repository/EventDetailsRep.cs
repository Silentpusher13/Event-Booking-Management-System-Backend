using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.ViewModel;
using EventBookingManagementSystem.Repository;

namespace EventBookingManagementSystem.RepositoryImplementation
{
    public class EventDetailsRep : IEventDetail
    {
        private readonly DapperContext _context;

        public EventDetailsRep(DapperContext context)
        {
            _context = context;
        }

        public async Task<int> CreateEventDetailAsync(EventDetailsVM model)
        {
            var query = @"
                INSERT INTO EventDetails 
                (EventId, AttendeeName, AttendeeEmail, TicketsBooked, TotalPrice)
                VALUES (@EventId, @AttendeeName, @AttendeeEmail, @TicketsBooked, @TotalPrice)";
            using var connection = _context.CreateConnection();
            return await connection.ExecuteAsync(query, model);
        }

        public async Task<IEnumerable<EventDetailsVM>> GetAllEventDetailsAsync()
        {
            var query = @"SELECT Id, EventId, AttendeeName, AttendeeEmail, TicketsBooked, TotalPrice FROM EventDetails";
            using var connection = _context.CreateConnection();
            return await connection.QueryAsync<EventDetailsVM>(query);
        }

        public async Task<EventDetailsVM?> GetEventDetailByIdAsync(int id)
        {
            var query = @"SELECT Id, EventId, AttendeeName, AttendeeEmail, TicketsBooked, TotalPrice 
                          FROM EventDetails WHERE Id = @Id";
            using var connection = _context.CreateConnection();
            return await connection.QueryFirstOrDefaultAsync<EventDetailsVM>(query, new { Id = id });
        }

        public async Task<int> UpdateEventDetailAsync(int id, EventDetailsVM model)
        {
            var query = @"
                UPDATE EventDetails
                SET
                    EventId = COALESCE(@EventId, EventId),
                    AttendeeName = COALESCE(NULLIF(@AttendeeName,''), AttendeeName),
                    AttendeeEmail = COALESCE(NULLIF(@AttendeeEmail,''), AttendeeEmail),
                    TicketsBooked = COALESCE(@TicketsBooked, TicketsBooked),
                    TotalPrice = COALESCE(@TotalPrice, TotalPrice)
                WHERE Id = @Id";
            using var connection = _context.CreateConnection();
            return await connection.ExecuteAsync(query, new { Id = id, model.EventId, model.AttendeeName, model.AttendeeEmail, model.TicketsBooked, model.TotalPrice });
        }

        public async Task<int> DeleteEventDetailAsync(int id)
        {
            var query = "DELETE FROM EventDetails WHERE Id = @Id";
            using var connection = _context.CreateConnection();
            return await connection.ExecuteAsync(query, new { Id = id });
        }

        public async Task<bool> EventDetailExistsAsync(int id)
        {
            var query = "SELECT COUNT(1) FROM EventDetails WHERE Id = @Id";
            using var connection = _context.CreateConnection();
            return await connection.ExecuteScalarAsync<int>(query, new { Id = id }) > 0;
        }
    }
}
