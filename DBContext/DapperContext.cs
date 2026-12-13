using Microsoft.Data.SqlClient;
using System.Data;

namespace EventBookingManagementSystem.DBContext
{
    /// <summary>
    /// Central place that owns the SQL Server connection string.
    /// Prefer <see cref="OpenAsync"/> when the caller needs a transaction;
    /// <see cref="CreateConnection"/> keeps the legacy repository code working.
    /// </summary>
    public class DapperContext
    {
        private readonly string _connectionString;

        public DapperContext(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("EventManagement")
                ?? throw new InvalidOperationException("Connection string 'EventManagement' is not configured.");
        }

        public string ConnectionString => _connectionString;

        public IDbConnection CreateConnection() => new SqlConnection(_connectionString);

        public async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken = default)
        {
            var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
    }
}
