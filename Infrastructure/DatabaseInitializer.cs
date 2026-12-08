using System.Data;
using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Services;
using Microsoft.Data.SqlClient;

namespace EventBookingManagementSystem.Infrastructure
{
    /// <summary>
    /// Creates the database if needed, applies Scripts/schema.sql and seeds a demo dataset the
    /// first time the application starts against an empty database.
    /// </summary>
    public class DatabaseInitializer
    {
        private readonly DapperContext _context;
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;
        private readonly ILogger<DatabaseInitializer> _logger;
        private readonly SeatMapService _seatMap;
        private readonly RefundPolicyService _policies;
        private readonly TicketCodeService _tickets;

        public DatabaseInitializer(DapperContext context, IConfiguration configuration,
            IWebHostEnvironment environment, ILogger<DatabaseInitializer> logger, SeatMapService seatMap,
            RefundPolicyService policies, TicketCodeService tickets)
        {
            _context = context;
            _configuration = configuration;
            _environment = environment;
            _logger = logger;
            _seatMap = seatMap;
            _policies = policies;
            _tickets = tickets;
        }

        public async Task InitializeAsync()
        {
            var builder = new SqlConnectionStringBuilder(_context.ConnectionString);
            var databaseName = builder.InitialCatalog;
            if (string.IsNullOrWhiteSpace(databaseName))
                throw new InvalidOperationException("The connection string must name a database.");

            var masterBuilder = new SqlConnectionStringBuilder(_context.ConnectionString) { InitialCatalog = "master" };
            await using (var master = new SqlConnection(masterBuilder.ConnectionString))
            {
                await master.OpenAsync();
                var safeName = databaseName.Replace("]", "]]");
                await master.ExecuteAsync($"IF DB_ID(@Name) IS NULL CREATE DATABASE [{safeName}];", new { Name = databaseName });
            }

            var script = await ReadSchemaAsync();
            await using (var connection = await _context.OpenAsync())
            {
                foreach (var batch in SplitBatches(script))
                {
                    await connection.ExecuteAsync(batch);
                }
            }

            _logger.LogInformation("Database schema is up to date ({Database}).", databaseName);

            var enabled = !bool.TryParse(_configuration["Seed:Enabled"], out var seedEnabled) || seedEnabled;
            if (!enabled) return;

            await using var seedConnection = await _context.OpenAsync();
            var userCount = await seedConnection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM userinfo");
            if (userCount > 0)
            {
                await _policies.EnsureDefaultPolicyAsync(seedConnection);
                return;
            }

            _logger.LogInformation("Seeding demo data (accounts, events, bookings, waiting list).");
            await SeedAsync(seedConnection);
        }

        private async Task<string> ReadSchemaAsync()
        {
            var candidates = new[]
            {
                Path.Combine(_environment.ContentRootPath, "Scripts", "schema.sql"),
                Path.Combine(AppContext.BaseDirectory, "Scripts", "schema.sql"),
                Path.Combine(_environment.ContentRootPath, "DB", "schema.sql")
            };

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate)) return await File.ReadAllTextAsync(candidate);
            }

            throw new FileNotFoundException("Scripts/schema.sql was not found. Ensure it is copied to the output directory.");
        }

        private static IEnumerable<string> SplitBatches(string script)
        {
            var batch = new List<string>();
            foreach (var line in script.Split('\n'))
            {
                if (line.Trim().Equals("GO", StringComparison.OrdinalIgnoreCase))
                {
                    var joined = string.Join('\n', batch).Trim();
                    if (joined.Length > 0) yield return joined;
                    batch.Clear();
                }
                else
                {
                    batch.Add(line);
                }
            }

            var last = string.Join('\n', batch).Trim();
            if (last.Length > 0) yield return last;
        }

        private async Task SeedAsync(SqlConnection connection)
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                var password = PasswordHasher.Hash("Customer@123");
                var organizerPassword = PasswordHasher.Hash("Organizer@123");
                var adminPassword = PasswordHasher.Hash("Admin@123");

                async Task<int> AddUser(string name, string email, string hash, string role, string phone,
                    string? organization = null)
                {
                    return await connection.ExecuteScalarAsync<int>(@"
                        INSERT INTO userinfo (FullName, Email, Password, ConfirmPassword, usertype, Phone, OrganizationName, IsActive, CreatedAt)
                        VALUES (@FullName, @Email, @Password, @Password, @Role, @Phone, @Organization, 1, GETDATE());
                        SELECT CAST(SCOPE_IDENTITY() AS INT);",
                        new { FullName = name, Email = email, Password = hash, Role = role, Phone = phone, Organization = organization },
                        transaction);
                }

                var adminId = await AddUser("System Administrator", "admin@eventhub.test", adminPassword, "Admin", "01700000000");
                var organizer1 = await AddUser("Rhythm Events", "organizer@eventhub.test", organizerPassword, "Organizer",
                    "01711111111", "Rhythm Events Ltd");
                var organizer2 = await AddUser("Dhaka Live", "organizer2@eventhub.test", organizerPassword, "Organizer",
                    "01722222222", "Dhaka Live Entertainment");

                var customerNames = new[]
                {
                    ("Ayesha Rahman", "customer@eventhub.test", "01811111111"),
                    ("Tanvir Hossain", "customer2@eventhub.test", "01822222222"),
                    ("Nusrat Jahan", "customer3@eventhub.test", "01833333333"),
                    ("Rakib Ahmed", "customer4@eventhub.test", "01844444444"),
                    ("Sadia Islam", "customer5@eventhub.test", "01855555555"),
                    ("Imran Khan", "customer6@eventhub.test", "01866666666"),
                    ("Farhana Akter", "customer7@eventhub.test", "01877777777"),
                    ("Mehedi Hasan", "customer8@eventhub.test", "01888888888")
                };

                var customerIds = new List<int>();
                foreach (var (name, email, phone) in customerNames)
                {
                    customerIds.Add(await AddUser(name, email, password, "Customer", phone));
                }

                // Second customer is the one used by the concurrency demo; keep the first as the main demo user.

                var defaultPolicyId = await _policies.EnsureDefaultPolicyAsync(connection, transaction);

                async Task<int> AddEvent(string name, string description, string category, DateTime eventDate,
                    string location, string venue, decimal price, int seats, int perRow, int organizerId,
                    string status, string? sectionsJson = null)
                {
                    var eventId = await connection.ExecuteScalarAsync<int>(@"
                        INSERT INTO Events
                            (OrganizerId, EventName, Description, Category, EventDate, EndDate, Location, Venue, Address,
                             TicketPrice, Status, TotalSeats, SeatsPerRow, MaxSeatsPerBooking, ReservationHoldMinutes,
                             WaitlistEnabled, CancellationDeadlineHours, RefundPolicyId, PublishedAt, CreatedAt)
                        VALUES
                            (@OrganizerId, @EventName, @Description, @Category, @EventDate, @EndDate, @Location, @Venue, @Address,
                             @TicketPrice, @Status, @TotalSeats, @SeatsPerRow, 6, 15, 1, 24, @PolicyId, GETDATE(), GETDATE());
                        SELECT CAST(SCOPE_IDENTITY() AS INT);",
                        new
                        {
                            OrganizerId = organizerId, EventName = name, Description = description, Category = category,
                            EventDate = eventDate, EndDate = eventDate.AddHours(4), Location = location, Venue = venue,
                            Address = location + ", Dhaka", TicketPrice = price, Status = status, TotalSeats = seats,
                            SeatsPerRow = perRow, PolicyId = defaultPolicyId
                        }, transaction);

                    await _seatMap.GenerateAsync(connection, transaction, eventId, seats, perRow, sectionsJson);
                    return eventId;
                }

                var now = DateTime.Now;
                var musicFest = await AddEvent("Dhaka International Music Fest 2026",
                    "An open-air evening of live bands, folk fusion and a headline performance under the stars.",
                    "Music", now.AddDays(20).Date.AddHours(18), "Army Stadium, Dhaka", "Army Stadium",
                    1500m, 120, 12, organizer1, "Published",
                    "[{\"name\":\"VIP\",\"percent\":15,\"multiplier\":1.8},{\"name\":\"Premium\",\"percent\":25,\"multiplier\":1.35},{\"name\":\"Standard\",\"percent\":60,\"multiplier\":1}]");

                var startupSummit = await AddEvent("Startup Summit Bangladesh 2026",
                    "Founders, investors and product teams share what is actually working in 2026.",
                    "Conference", now.AddDays(12).Date.AddHours(9.5), "Radisson Blu Water Garden, Dhaka",
                    "Radisson Blu", 900m, 80, 10, organizer1, "Published");

                var comedyNight = await AddEvent("Comedy Night with The Laughing Club",
                    "Stand-up sets from Dhaka's sharpest comics. Doors open 30 minutes before the show.",
                    "Comedy", now.AddDays(5).Date.AddHours(20), "The Literary Cafe, Dhanmondi", "The Literary Cafe",
                    650m, 40, 8, organizer2, "Published");

                var careerFair = await AddEvent("Tech Career Fair 2026",
                    "Meet 30+ hiring teams, get portfolio reviews and sit mock interviews.",
                    "Career", now.AddDays(35).Date.AddHours(10), "BUBT Campus, Rupnagar", "BUBT Auditorium",
                    300m, 60, 10, organizer2, "Draft");

                var synthwave = await AddEvent("Synthwave Night - Sold Out",
                    "A retro-futurist night of synthwave, neon and analogue visuals. Limited capacity.",
                    "Music", now.AddDays(3).Date.AddHours(21), "Wonderland, Gulshan", "Wonderland",
                    1200m, 12, 6, organizer2, "Published");

                var jazz = await AddEvent("Winter Jazz Evening",
                    "An intimate jazz evening recorded for the season's closing night.",
                    "Music", now.AddDays(-10).Date.AddHours(19), "Cafe 64, Dhanmondi", "Cafe 64",
                    800m, 30, 10, organizer1, "Completed");

                /* -------------------------- seed bookings -------------------------- */

                async Task SeedBooking(int eventId, int userId, int seats, string status,
                    DateTime? checkedInAt = null, string? gate = null, int? refundPercent = null)
                {
                    var eventRow = await connection.QueryFirstAsync<Models.EventRow>(
                        "SELECT * FROM Events WHERE EventId = @EventId", new { EventId = eventId }, transaction);

                    var picked = (await connection.QueryAsync<Models.SeatRow>(@"
                        SELECT TOP (@Seats) * FROM Seats
                        WHERE EventId = @EventId AND Status = 'Available'
                        ORDER BY PriceMultiplier, RowIndex, SeatIndex;", new { Seats = seats, EventId = eventId }, transaction)).ToList();
                    if (picked.Count < seats) return;

                    var baseAmount = picked.Sum(s => Math.Round(eventRow.TicketPrice * s.PriceMultiplier, 2));
                    var fee = Math.Round(baseAmount * 0.05m, 2);
                    var tax = Math.Round(baseAmount * 0.08m, 2);
                    var total = baseAmount + fee + tax;
                    var seatList = string.Join(", ", picked.Select(s => $"{s.Section} {s.RowLabel}{s.SeatNumber}"));
                    var bookingDate = eventRow.EventDate < DateTime.Now
                        ? eventRow.EventDate.AddDays(-Random.Shared.Next(3, 10)).AddHours(-Random.Shared.Next(1, 8))
                        : DateTime.Now.AddDays(-Random.Shared.Next(1, 10)).AddHours(-Random.Shared.Next(0, 12));

                    var bookingId = await connection.ExecuteScalarAsync<int>(@"
                        INSERT INTO EventBooking
                            (BookingCode, EventId, UserId, NumberOfSeats, PricePerSeat, BaseAmount, ServiceFee, Tax,
                             TotalAmount, AmountPaid, AmountDue, Status, BookingDate, EventDate, PaymentMethod, PaymentAmount,
                             PaymentNumber, PaymentStatus, EventName, SeatList, Channel, ConfirmedAt, CheckedInAt,
                             CheckedInGate, CreatedAt)
                        VALUES
                            (@BookingCode, @EventId, @UserId, @Seats, @PricePerSeat, @BaseAmount, @Fee, @Tax,
                             @Total, @Paid, @Due, @Status, @BookingDate, @EventDate, 'bkash', @Paid,
                             '01811111111', @PaymentStatus, @EventName, @SeatList, 'Online', @ConfirmedAt, @CheckedInAt,
                             @Gate, @BookingDate);
                        SELECT CAST(SCOPE_IDENTITY() AS INT);",
                        new
                        {
                            BookingCode = BookingService.GenerateBookingCode(),
                            EventId = eventId, UserId = userId, Seats = picked.Count,
                            PricePerSeat = Math.Round(baseAmount / picked.Count, 2), BaseAmount = baseAmount,
                            Fee = fee, Tax = tax, Total = total,
                            Paid = total,
                            Due = 0,
                            Status = status,
                            BookingDate = bookingDate, EventDate = eventRow.EventDate,
                            PaymentStatus = "Paid",
                            EventName = eventRow.EventName, SeatList = seatList,
                            ConfirmedAt = status == "Confirmed" ? bookingDate : (DateTime?)null,
                            CheckedInAt = checkedInAt, Gate = gate
                        }, transaction);

                    await connection.ExecuteAsync(@"
                        UPDATE Seats SET Status = @Status, BookingId = @BookingId, HeldUntil = NULL, UpdatedAt = GETDATE()
                        WHERE SeatId IN @SeatIds;",
                        new
                        {
                            Status = status == "Confirmed" ? "Booked" : "Blocked",
                            BookingId = bookingId, SeatIds = picked.Select(s => s.SeatId).ToArray()
                        }, transaction);

                    await connection.ExecuteAsync(
                        "INSERT INTO BookingSeats (BookingId, SeatId) VALUES (@BookingId, @SeatId);",
                        picked.Select(s => new { BookingId = bookingId, s.SeatId }), transaction);

                    if (status == "Confirmed")
                    {
                        var ticketCode = _tickets.Create(bookingId, eventId);
                        await connection.ExecuteAsync("UPDATE EventBooking SET TicketCode = @Code WHERE Id = @Id",
                            new { Code = ticketCode, Id = bookingId }, transaction);

                        await connection.ExecuteAsync(@"
                            INSERT INTO PaymentHistory
                                (UserId, BookingId, PaymentAmount, PaymentDate, PaymentMethod, PaymentNumber, TransactionRef, PaymentType, Status)
                            VALUES (@UserId, @BookingId, @Amount, @Date, 'bkash', '01811111111', @Ref, 'Payment', 'Completed');",
                            new
                            {
                                UserId = userId, BookingId = bookingId, Amount = total, Date = bookingDate,
                                Ref = "SEED-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()
                            }, transaction);
                    }

                    if (refundPercent is not null)
                    {
                        var refundId = await connection.ExecuteScalarAsync<int>(@"
                            INSERT INTO Refunds
                                (BookingId, EventId, UserId, AmountPaid, RefundPercent, RefundAmount, CancellationFee,
                                 Status, Reason, RequestedAt, ReviewedAt, ProcessedAt, TransactionRef)
                            VALUES (@BookingId, @EventId, @UserId, @Paid, @Percent, @Refund, @Fee, 'Processed',
                                    'Customer cancellation', @RequestedAt, @RequestedAt, @RequestedAt, @Ref);
                            SELECT CAST(SCOPE_IDENTITY() AS INT);",
                            new
                            {
                                BookingId = bookingId, EventId = eventId, UserId = userId,
                                Paid = baseAmount + fee + tax, Percent = refundPercent.Value,
                                Refund = Math.Round((baseAmount + fee + tax) * refundPercent.Value / 100m, 2),
                                Fee = Math.Round((baseAmount + fee + tax) * (100 - refundPercent.Value) / 100m, 2),
                                RequestedAt = bookingDate.AddDays(1),
                                Ref = "SEED-RFD-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()
                            }, transaction);

                        await connection.ExecuteAsync(@"
                            INSERT INTO CancellationRequests
                                (BookingId, EventId, UserId, Reason, Status, RequestedAt, RefundPercent, RefundAmount,
                                 CancellationFee, RefundId, ReviewedAt, ReviewNotes)
                            VALUES (@BookingId, @EventId, @UserId, 'Schedule conflict', 'Approved', @RequestedAt,
                                    @Percent, @Refund, @Fee, @RefundId, @RequestedAt, 'Approved by organizer.');",
                            new
                            {
                                BookingId = bookingId, EventId = eventId, UserId = userId,
                                RequestedAt = bookingDate.AddDays(1), Percent = refundPercent.Value,
                                Refund = Math.Round((baseAmount + fee + tax) * refundPercent.Value / 100m, 2),
                                Fee = Math.Round((baseAmount + fee + tax) * (100 - refundPercent.Value) / 100m, 2),
                                RefundId = refundId
                            }, transaction);

                        await connection.ExecuteAsync(@"
                            UPDATE EventBooking SET Status = 'Refunded', CancellationReason = 'Cancelled by customer',
                                   CancelledAt = @At WHERE Id = @Id;",
                            new { At = bookingDate.AddDays(1), Id = bookingId }, transaction);

                        await connection.ExecuteAsync(@"
                            UPDATE Seats SET Status = 'Available', BookingId = NULL, UpdatedAt = GETDATE()
                            WHERE BookingId = @BookingId;", new { BookingId = bookingId }, transaction);
                    }
                }

                await SeedBooking(musicFest, customerIds[0], 2, "Confirmed");
                await SeedBooking(musicFest, customerIds[1], 1, "Confirmed");
                await SeedBooking(musicFest, customerIds[2], 4, "Confirmed", refundPercent: 50);
                await SeedBooking(startupSummit, customerIds[3], 2, "Confirmed");
                await SeedBooking(startupSummit, customerIds[0], 1, "Confirmed");
                await SeedBooking(comedyNight, customerIds[1], 2, "Confirmed");

                // Fill the 12-seat venue so the waiting list can be demonstrated.
                await SeedBooking(synthwave, customerIds[0], 2, "Confirmed");
                await SeedBooking(synthwave, customerIds[1], 2, "Confirmed");
                await SeedBooking(synthwave, customerIds[2], 2, "Confirmed");
                await SeedBooking(synthwave, customerIds[3], 2, "Confirmed");
                await SeedBooking(synthwave, customerIds[4], 2, "Confirmed");
                await SeedBooking(synthwave, customerIds[5], 2, "Confirmed");

                await SeedBooking(jazz, customerIds[0], 2, "Confirmed",
                    checkedInAt: now.AddDays(-10).Date.AddHours(19).AddMinutes(20), gate: "Gate A");
                await SeedBooking(jazz, customerIds[1], 2, "Confirmed");

                /* -------------------------- waiting list -------------------------- */

                var waitlistEpoch = (decimal)(DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
                await connection.ExecuteAsync(@"
                    INSERT INTO WaitlistEntries (EventId, UserId, SeatsRequested, SectionPreference, PriorityScore, Status, JoinedAt)
                    VALUES (@EventId, @UserId, 2, 'Standard', @Score, 'Waiting', DATEADD(HOUR, -3, GETDATE()));",
                    new
                    {
                        EventId = synthwave, UserId = customerIds[6],
                        Score = 2_000_000_000m - (waitlistEpoch - 3 * 3600) + 94m
                    }, transaction);
                await connection.ExecuteAsync(@"
                    INSERT INTO WaitlistEntries (EventId, UserId, SeatsRequested, SectionPreference, PriorityScore, Status, JoinedAt)
                    VALUES (@EventId, @UserId, 1, NULL, @Score, 'Waiting', DATEADD(HOUR, -1, GETDATE()));",
                    new
                    {
                        EventId = synthwave, UserId = customerIds[7],
                        Score = 2_000_000_000m - (waitlistEpoch - 3600) + 97m
                    }, transaction);

                // A pending cancellation gives the organizer review/refund queues something to show.
                var pendingBooking = await connection.QueryFirstOrDefaultAsync<dynamic>(@"
                    SELECT TOP 1 Id, EventId, UserId, AmountPaid FROM EventBooking
                    WHERE EventId = @EventId AND UserId = @UserId AND Status = 'Confirmed'
                    ORDER BY Id;", new { EventId = musicFest, UserId = customerIds[1] }, transaction);

                if (pendingBooking is not null)
                {
                    decimal amountPaid = pendingBooking.AmountPaid;
                    int bookingId = pendingBooking.Id;
                    var requestedAt = DateTime.Now.AddHours(-2);

                    var refundId = await connection.ExecuteScalarAsync<int>(@"
                        INSERT INTO Refunds
                            (BookingId, EventId, UserId, AmountPaid, RefundPercent, RefundAmount, CancellationFee,
                             Status, Reason, RequestedAt)
                        VALUES (@BookingId, @EventId, @UserId, @AmountPaid, 100, @AmountPaid, 0,
                                'Pending', 'Customer requested cancellation', @RequestedAt);
                        SELECT CAST(SCOPE_IDENTITY() AS INT);",
                        new
                        {
                            BookingId = bookingId, EventId = musicFest, UserId = customerIds[1],
                            AmountPaid = amountPaid, RequestedAt = requestedAt
                        }, transaction);

                    await connection.ExecuteAsync(@"
                        INSERT INTO CancellationRequests
                            (BookingId, EventId, UserId, Reason, Status, RequestedAt, RefundPercent, RefundAmount,
                             CancellationFee, RefundId)
                        VALUES (@BookingId, @EventId, @UserId, 'Change of plans', 'Pending', @RequestedAt, 100,
                                @AmountPaid, 0, @RefundId);",
                        new
                        {
                            BookingId = bookingId, EventId = musicFest, UserId = customerIds[1],
                            RequestedAt = requestedAt, AmountPaid = amountPaid, RefundId = refundId
                        }, transaction);
                }

                await BookingService.AuditAsync(connection, transaction, adminId, "DEMO_DATA_SEEDED",
                    "Database", null, "Demo accounts, events, bookings, refunds and waiting list created.");

                transaction.Commit();
                _logger.LogInformation("Demo data seeded. Sign in with admin@eventhub.test / Admin@123, " +
                                       "organizer@eventhub.test / Organizer@123 or customer@eventhub.test / Customer@123.");
            }
            catch
            {
                if (transaction.Connection is not null) transaction.Rollback();
                throw;
            }
        }
    }
}
