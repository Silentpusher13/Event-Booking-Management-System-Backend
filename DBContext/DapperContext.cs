using Microsoft.Data.SqlClient;
using System.Data;

namespace EventBookingManagementSystem.DBContext
{
    public class DapperContext
    {
        private readonly IConfiguration _configuration;
        private readonly string _connectionString;
        internal object Users;

        public DapperContext(IConfiguration configuration)
        {
            _configuration = configuration;
            _connectionString = _configuration.GetConnectionString("DevConnection");
        }

        public IEnumerable<object> EventBookings { get; internal set; }

        public IDbConnection CreateConnection()
            => new SqlConnection(_connectionString);

        internal async Task SaveChangesAsync()
        {
            throw new NotImplementedException();
        }
    }
}
