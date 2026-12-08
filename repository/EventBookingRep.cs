using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.ViewModel;
using EventBookingManagementSystem.ViewModels;
using System.Data;

namespace EventBookingManagementSystem.Repositories
{
    public class EventBookingRep : IEventBooking
    {
        private readonly DapperContext _context;

        public EventBookingRep(DapperContext context)
        {
            _context = context;
        }

        public async Task<IEnumerable<EventBookingVM>> GetAllAsync()
        {
            var sql = @"SELECT * FROM EventBooking";

            using var connection = _context.CreateConnection();
            return await connection.QueryAsync<EventBookingVM>(sql);
        }

        public async Task<EventBookingVM?> GetByIdAsync(int id)
        {
            var sql = @"SELECT * FROM EventBooking WHERE Id = @Id";

            using var connection = _context.CreateConnection();
            return await connection.QueryFirstOrDefaultAsync<EventBookingVM>(sql, new { Id = id });
        }

        //        public async Task<int> CreateAsync(EventBookingVM booking)
        //        {
        //            using var connection = _context.CreateConnection();
        //            if (connection.State != ConnectionState.Open)
        //                connection.Open();
        //            // assume already open
        //            using var transaction = connection.BeginTransaction();

        //            try
        //            {
        //                // 1. Get event info
        //                var eventSql = @"SELECT TicketPrice, EventDate FROM Events WHERE EventId = @EventId";
        //                var eventData = await connection.QueryFirstOrDefaultAsync<(decimal TicketPrice, DateTime EventDate)>(
        //                    eventSql, new { booking.EventId }, 
        //                    transaction
        //                );

        //                if (eventData == default)
        //                    throw new Exception("Event not found");

        //                decimal pricePerSeat = eventData.TicketPrice;
        //                DateTime eventDate = eventData.EventDate;

        //                if (eventDate < DateTime.UtcNow.Date)
        //                    throw new Exception("Event booking time has expired");

        //                if (pricePerSeat <= 0)
        //                    throw new Exception("Invalid ticket price");

        //                // 2. Check duplicate booking for this user
        //                var alreadyBooked = await connection.ExecuteScalarAsync<int>(
        //                    @"SELECT COUNT(1) FROM EventBooking WHERE EventId = @EventId AND UserId = @UserId",
        //                    new { booking.EventId, booking.UserId },
        //                    transaction
        //                );

        //                if (alreadyBooked > 0)
        //                    throw new Exception("This user has already booked this event");

        //                // 3. Validate inputs
        //                if (booking.NumberOfSeats <= 0) throw new Exception("NumberOfSeats must be greater than 0");
        //                if (booking.UserId <= 0) throw new Exception("Invalid UserId");

        //                booking.PricePerSeat = pricePerSeat;
        //                booking.TotalAmount = booking.NumberOfSeats * pricePerSeat;
        //                booking.BookingDate = DateTime.UtcNow;
        //                booking.PaymentMethod ??= "N/A";
        //                booking.PaymentNumber ??= "";
        //                booking.EventName ??= "";
        //                booking.PaymentAmount = booking.PaymentAmount <= 0 ? booking.TotalAmount : booking.PaymentAmount;

        //                // 4. Insert
        //                var insertSql = @"
        //INSERT INTO EventBooking
        //(EventId, UserId, NumberOfSeats, PricePerSeat, TotalAmount, BookingDate,
        // PaymentMethod, PaymentAmount, PaymentNumber, EventName)
        //VALUES
        //(@EventId, @UserId, @NumberOfSeats, @PricePerSeat, @TotalAmount, @BookingDate,
        // @PaymentMethod, @PaymentAmount, @PaymentNumber, @EventName);
        //SELECT CAST(SCOPE_IDENTITY() as int);";

        //                var id = await connection.ExecuteScalarAsync<int>(insertSql, new
        //                {
        //                    booking.EventId,
        //                    booking.UserId,
        //                    booking.NumberOfSeats,
        //                    booking.PricePerSeat,
        //                    booking.TotalAmount,
        //                    booking.BookingDate,
        //                    booking.PaymentMethod,
        //                    booking.PaymentAmount,
        //                    booking.PaymentNumber,
        //                    booking.EventName
        //                }, transaction);

        //                transaction.Commit();
        //                return id;
        //            }
        //            catch (Exception ex)
        //            {
        //                throw;
        //            }
        //        }


        public async Task<int> CreateAsync(EventBookingVM booking)
        {
            try
            {
                using var connection = _context.CreateConnection();

                // Check if booking already exists for this user and event
                var checkSql = @"SELECT COUNT(1) FROM EventBooking WHERE EventId = @EventId AND UserId = @UserId";
                var alreadyBooked = await connection.ExecuteScalarAsync<int>(checkSql, new { booking.EventId, booking.UserId });

                if (alreadyBooked > 0)
                    throw new Exception("That slot already booked");

                // Get price per seat and EventDate from Events table
                var eventSql = @"SELECT TicketPrice, EventDate FROM Events WHERE EventId = @EventId";
                var eventData = await connection.QueryFirstOrDefaultAsync<(decimal TicketPrice, DateTime EventDate)>(
                    eventSql,
                    new { booking.EventId }
                );

                if (eventData == default || eventData.TicketPrice <= 0)
                    throw new Exception("Invalid event or price not set");

                decimal pricePerSeat = eventData.TicketPrice;
                DateTime eventDate = eventData.EventDate;

                // Set booking properties
                booking.PricePerSeat = pricePerSeat;
                booking.BookingDate = DateTime.Now;
                booking.EventDate = eventDate;

                var basePrice = booking.NumberOfSeats * pricePerSeat;
                var serviceFee = basePrice * 0.05m;
                var tax = basePrice * 0.08m;

                booking.TotalAmount = Math.Round(basePrice + serviceFee + tax, 0);

                var insertSql = @"
            INSERT INTO EventBooking
                (EventId, UserId, NumberOfSeats, PricePerSeat, TotalAmount, BookingDate, EventDate,
                 PaymentMethod, PaymentAmount, PaymentNumber, EventName)
            VALUES
                (@EventId, @UserId, @NumberOfSeats, @PricePerSeat, @TotalAmount, @BookingDate, @EventDate,
                 @PaymentMethod, @PaymentAmount, @PaymentNumber, @EventName);

            SELECT CAST(SCOPE_IDENTITY() AS int);
        ";

                return await connection.ExecuteScalarAsync<int>(insertSql, booking);
            }
            catch (Exception)
            {
                throw;
            }
        }



        public async Task<bool> UpdateAsync(int id, PaymentMethodVM booking)
        {
            using var connection = _context.CreateConnection();

            var PaymentAmount = await connection.QueryFirstOrDefaultAsync<decimal>(
    "SELECT PaymentAmount FROM EventBooking WHERE Id = @Id",
    new { Id = id }
);
            booking.PaymentAmount += PaymentAmount;


            var updateSql = @"
                UPDATE EventBooking SET
                    PaymentMethod = @PaymentMethod,
                    PaymentAmount = @PaymentAmount,
                    PaymentNumber = @PaymentNumber
                WHERE Id = @Id";

            var rows = await connection.ExecuteAsync(updateSql, new
            {
                //    booking.EventId,
                //    booking.UserId,
                //    booking.NumberOfSeats,
                //    booking.PricePerSeat,
                //    booking.TotalAmount,
                booking.PaymentMethod,
                booking.PaymentAmount,
                booking.PaymentNumber,
                //    booking.EventName,
                Id = id
            });

            return true ;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var sql = @"DELETE FROM EventBooking  WHERE Id = @Id";

            using var connection = _context.CreateConnection();
            var rows = await connection.ExecuteAsync(sql, new { Id = id });

            return rows > 0;
        }

        public async Task<IEnumerable<EventBookingVM>> GetByUserIdAsync(int userId)
        {
            var sql = @"SELECT * FROM EventBooking WHERE UserId = @UserId";

            using var connection = _context.CreateConnection();
            return await connection.QueryAsync<EventBookingVM>(sql, new { UserId = userId });
        }

    }
}
