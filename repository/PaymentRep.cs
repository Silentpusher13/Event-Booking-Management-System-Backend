using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.ViewModel;
using System.Data;

namespace EventBookingManagementSystem.Repository
{
    public class PaymentRep : IPayment
    {
        private readonly DapperContext _context;

        public PaymentRep(DapperContext context)
        {
            _context = context;
        }

        public async Task<IEnumerable<PaymentVM>> GetAllAsync()
        {
            var query = "SELECT Id, UserId, BookingId, PaymentAmount, PaymentDate FROM PaymentHistory";
            using var connection = _context.CreateConnection();
            return await connection.QueryAsync<PaymentVM>(query);
        }

        public async Task<PaymentVM?> GetByIdAsync(int id)
        {
            var query = "SELECT Id, UserId, BookingId, PaymentAmount, PaymentDate FROM PaymentHistory WHERE Id = @Id";
            using var connection = _context.CreateConnection();
            return await connection.QuerySingleOrDefaultAsync<PaymentVM>(query, new { Id = id });
        }

        public async Task<IEnumerable<PaymentVM>> GetByUserIdAsync(int userId)
        {
            var query = "SELECT Id, UserId, BookingId, PaymentAmount, PaymentDate FROM PaymentHistory WHERE UserId = @UserId";
            using var connection = _context.CreateConnection();
            return await connection.QueryAsync<PaymentVM>(query, new { UserId = userId });
        }


        public async Task<bool> CreateAsync(PaymentVM payment)
        {
            var query = @"
                INSERT INTO PaymentHistory (UserId, BookingId, PaymentAmount, PaymentDate)
                VALUES (@UserId, @BookingId, @PaymentAmount, @PaymentDate)";
            using var connection = _context.CreateConnection();
            var result = await connection.ExecuteAsync(query, payment);
            return result > 0;
        }

        public async Task<bool> UpdateAsync(int id, PaymentVM payment)
        {
            var query = @"
                UPDATE PaymentHistory
                SET UserId = @UserId,
                    BookingId = @BookingId,
                    PaymentAmount = @PaymentAmount,
                    PaymentDate = @PaymentDate
                WHERE Id = @Id";
            using var connection = _context.CreateConnection();
            var result = await connection.ExecuteAsync(query, new
            {
                Id = id,
                payment.UserId,
                payment.BookingId,
                payment.PaymentAmount,
                payment.PaymentDate
            });
            return result > 0;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var query = "DELETE FROM PaymentHistory WHERE Id = @Id";
            using var connection = _context.CreateConnection();
            var result = await connection.ExecuteAsync(query, new { Id = id });
            return result > 0;
        }
    }
}
