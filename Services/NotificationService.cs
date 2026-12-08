using System.Net;
using System.Net.Mail;
using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace EventBookingManagementSystem.Services
{
    /// <summary>
    /// Email + SMS delivery. In the default (demo) configuration the provider is simulated: the
    /// message is persisted in the Notifications outbox, logged, and surfaced in the customer's
    /// in-app inbox. Configure Notifications:Smtp to send real email.
    /// </summary>
    public class NotificationService
    {
        private readonly DapperContext _context;
        private readonly IConfiguration _configuration;
        private readonly ILogger<NotificationService> _logger;

        public NotificationService(DapperContext context, IConfiguration configuration, ILogger<NotificationService> logger)
        {
            _context = context;
            _configuration = configuration;
            _logger = logger;
        }

        public async Task<int> SendAsync(int? userId, int? eventId, int? bookingId,
            IEnumerable<string> channels, string subject, string body)
        {
            var channelList = channels
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .DefaultIfEmpty("InApp")
                .ToList();

            string? email = null;
            string? phone = null;
            if (userId.HasValue)
            {
                using var lookup = await _context.OpenAsync();
                var contact = await lookup.QueryFirstOrDefaultAsync<ContactRow>(
                    "SELECT Email, Phone FROM userinfo WHERE Id = @UserId", new { UserId = userId });
                email = contact?.Email;
                phone = contact?.Phone;
            }

            var sent = 0;
            foreach (var channel in channelList)
            {
                var recipient = channel.Equals("Email", StringComparison.OrdinalIgnoreCase)
                    ? email
                    : channel.Equals("SMS", StringComparison.OrdinalIgnoreCase) ? phone : email;

                if (channel is "Email" or "SMS" && string.IsNullOrWhiteSpace(recipient))
                {
                    await PersistAsync(userId, eventId, bookingId, channel, null, subject, body,
                        "Skipped", "simulated", null, "No contact information on file.");
                    continue;
                }

                try
                {
                    if (channel.Equals("Email", StringComparison.OrdinalIgnoreCase))
                    {
                        await DeliverEmailAsync(recipient!, subject, body);
                    }
                    else if (channel.Equals("SMS", StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.LogInformation("[SMS simulated] to {Phone}: {Subject} - {Body}", recipient, subject, body);
                    }

                    await PersistAsync(userId, eventId, bookingId, channel, recipient, subject, body,
                        "Sent", channel.Equals("Email", StringComparison.OrdinalIgnoreCase) && SmtpConfigured ? "smtp" : "simulated",
                        null, null);
                    sent++;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Notification delivery failed on channel {Channel}", channel);
                    await PersistAsync(userId, eventId, bookingId, channel, recipient, subject, body,
                        "Failed", "smtp", null, ex.Message);
                }
            }

            return sent;
        }

        private bool SmtpConfigured =>
            !string.IsNullOrWhiteSpace(_configuration["Notifications:Smtp:Host"]);

        private async Task DeliverEmailAsync(string recipient, string subject, string body)
        {
            if (!SmtpConfigured)
            {
                _logger.LogInformation("[Email simulated] to {Recipient}: {Subject}\n{Body}", recipient, subject, body);
                return;
            }

            var host = _configuration["Notifications:Smtp:Host"]!;
            var port = int.TryParse(_configuration["Notifications:Smtp:Port"], out var parsedPort) ? parsedPort : 587;
            var from = _configuration["Notifications:Smtp:From"] ?? "no-reply@eventhub.local";
            var user = _configuration["Notifications:Smtp:User"];
            var password = _configuration["Notifications:Smtp:Password"];

            using var message = new MailMessage(from, recipient, subject, body) { IsBodyHtml = false };
            using var client = new SmtpClient(host, port)
            {
                EnableSsl = !bool.TryParse(_configuration["Notifications:Smtp:EnableSsl"], out var ssl) || ssl
            };
            if (!string.IsNullOrWhiteSpace(user))
            {
                client.Credentials = new NetworkCredential(user, password);
            }

            await client.SendMailAsync(message);
        }

        private async Task PersistAsync(int? userId, int? eventId, int? bookingId, string channel,
            string? recipient, string subject, string body, string status, string provider,
            string? messageId, string? error)
        {
            const string sql = @"
                INSERT INTO Notifications
                    (UserId, EventId, BookingId, Channel, Recipient, Subject, Body, Status, Provider, ProviderMessageId, Error, CreatedAt, SentAt)
                VALUES
                    (@UserId, @EventId, @BookingId, @Channel, @Recipient, @Subject, @Body, @Status, @Provider, @MessageId, @Error,
                     GETDATE(), CASE WHEN @Status = 'Sent' THEN GETDATE() ELSE NULL END);";

            using var connection = await _context.OpenAsync();
            await connection.ExecuteAsync(sql, new
            {
                UserId = userId, EventId = eventId, BookingId = bookingId, Channel = channel,
                Recipient = recipient, Subject = subject, Body = body, Status = status,
                Provider = provider, MessageId = messageId, Error = error
            });
        }

        public async Task<List<NotificationDto>> GetForUserAsync(int userId, int limit = 50)
        {
            const string sql = @"
                SELECT TOP (@Limit) Id, Channel, Subject, Body, Status, Recipient, EventId, BookingId, CreatedAt, SentAt
                FROM Notifications
                WHERE UserId = @UserId
                ORDER BY CreatedAt DESC, Id DESC;";

            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<NotificationRow>(sql, new { UserId = userId, Limit = Math.Clamp(limit, 1, 200) });
            return rows.Select(Map).ToList();
        }

        public async Task<List<NotificationDto>> GetForEventAsync(int eventId, int limit = 200)
        {
            const string sql = @"
                SELECT TOP (@Limit) Id, Channel, Subject, Body, Status, Recipient, EventId, BookingId, CreatedAt, SentAt
                FROM Notifications WHERE EventId = @EventId
                ORDER BY CreatedAt DESC, Id DESC;";

            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<NotificationRow>(sql, new { EventId = eventId, Limit = Math.Clamp(limit, 1, 500) });
            return rows.Select(Map).ToList();
        }

        private static NotificationDto Map(NotificationRow row) => new(
            row.Id, row.Channel, row.Subject, row.Body, row.Status, row.Recipient,
            row.EventId, row.BookingId, row.CreatedAt, row.SentAt);

        /// <summary>Sends an announcement to the selected audience and records it.</summary>
        public async Task<(int Recipients, int Created)> AnnounceAsync(int eventId, int organizerId,
            AnnouncementRequest request)
        {
            var audience = (request.Audience ?? "All").Trim();
            var channelCsv = string.Join(",", request.Channels
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase));

            if (string.IsNullOrWhiteSpace(channelCsv)) channelCsv = "Email,SMS";

            var userFilter = audience.ToLowerInvariant() switch
            {
                "confirmed" => "b.Status = 'Confirmed'",
                "pending" => "b.Status IN ('PendingPayment','PendingApproval')",
                "waitlist" => "1 = 0",
                _ => "b.Status IN ('Confirmed','PendingPayment','PendingApproval')"
            };

            string sql = $@"
                SELECT DISTINCT b.UserId FROM EventBooking b
                WHERE b.EventId = @EventId AND b.Status <> 'Cancelled' AND {userFilter}";

            if (audience.Equals("waitlist", StringComparison.OrdinalIgnoreCase) ||
                audience.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                sql += @"
                    UNION
                    SELECT DISTINCT w.UserId FROM WaitlistEntries w
                    WHERE w.EventId = @EventId AND w.Status IN ('Waiting','Notified')";
            }

            using var connection = await _context.OpenAsync();
            var userIds = (await connection.QueryAsync<int>(sql, new { EventId = eventId })).ToList();

            var channels = channelCsv.Split(',', StringSplitOptions.RemoveEmptyEntries);
            foreach (var userId in userIds)
            {
                await SendAsync(userId, eventId, null, channels, request.Title, request.Body);
            }

            await connection.ExecuteAsync(@"
                INSERT INTO Announcements (EventId, OrganizerId, Title, Body, Audience, Channels, RecipientCount, CreatedAt)
                VALUES (@EventId, @OrganizerId, @Title, @Body, @Audience, @Channels, @RecipientCount, GETDATE());",
                new
                {
                    EventId = eventId, OrganizerId = organizerId, request.Title, request.Body,
                    Audience = audience, Channels = channelCsv, RecipientCount = userIds.Count
                });

            return (userIds.Count, userIds.Count * channels.Length);
        }
    }
}
