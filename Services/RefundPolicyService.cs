using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Models;
using Microsoft.Data.SqlClient;

namespace EventBookingManagementSystem.Services
{
    /// <summary>
    /// Owns the cancellation / refund policy. Every event either has its own policy or falls back
    /// to the account-wide default policy. Refund percentages are tiered by how many hours remain
    /// before the event starts; the tier with the highest threshold that still matches wins.
    /// </summary>
    public class RefundPolicyService
    {
        public static readonly List<RefundTierDto> DefaultTiers = new()
        {
            new RefundTierDto(168, 100), // 7+ days before the event
            new RefundTierDto(72, 75),   // 3-7 days
            new RefundTierDto(24, 50),   // 24-72 hours
            new RefundTierDto(0, 0)      // under 24 hours
        };

        private readonly DapperContext _context;

        public RefundPolicyService(DapperContext context) => _context = context;

        public async Task<int> EnsureDefaultPolicyAsync(SqlConnection connection, SqlTransaction? transaction = null)
        {
            var existing = await connection.ExecuteScalarAsync<int?>(@"
                SELECT TOP 1 PolicyId FROM RefundPolicies
                WHERE EventId IS NULL AND IsActive = 1
                ORDER BY PolicyId", transaction: transaction);

            if (existing.HasValue) return existing.Value;

            var policyId = await connection.ExecuteScalarAsync<int>(@"
                INSERT INTO RefundPolicies (EventId, Name, Description, RequiresApproval, IsActive)
                VALUES (NULL, @Name, @Description, 1, 1);
                SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new
                {
                    Name = "Standard cancellation policy",
                    Description = "Default policy: 100% refund 7+ days before the event, 75% 3-7 days before, 50% 24-72 hours before and no refund under 24 hours."
                }, transaction);

            foreach (var tier in DefaultTiers)
            {
                await connection.ExecuteAsync(@"
                    INSERT INTO RefundPolicyTiers (PolicyId, MinHoursBeforeEvent, RefundPercent)
                    VALUES (@PolicyId, @Hours, @Percent);",
                    new { PolicyId = policyId, Hours = tier.MinHoursBeforeEvent, Percent = tier.RefundPercent },
                    transaction);
            }

            return policyId;
        }

        public async Task<RefundPolicyDto> GetPolicyAsync(int eventId)
        {
            using var connection = await _context.OpenAsync();
            return await GetPolicyAsync(connection, eventId);
        }

        public async Task<RefundPolicyDto> GetPolicyAsync(SqlConnection connection, int eventId)
        {
            var policy = await connection.QueryFirstOrDefaultAsync<RefundPolicyRow>(@"
                SELECT TOP 1 * FROM RefundPolicies
                WHERE EventId = @EventId AND IsActive = 1
                ORDER BY PolicyId DESC", new { EventId = eventId });

            policy ??= await connection.QueryFirstOrDefaultAsync<RefundPolicyRow>(@"
                SELECT TOP 1 * FROM RefundPolicies
                WHERE EventId IS NULL AND IsActive = 1
                ORDER BY PolicyId DESC");

            if (policy is null)
            {
                var policyId = await EnsureDefaultPolicyAsync(connection);
                policy = await connection.QueryFirstAsync<RefundPolicyRow>(
                    "SELECT * FROM RefundPolicies WHERE PolicyId = @PolicyId", new { PolicyId = policyId });
            }

            var tiers = (await connection.QueryAsync<RefundTierRow>(@"
                SELECT MinHoursBeforeEvent, RefundPercent FROM RefundPolicyTiers
                WHERE PolicyId = @PolicyId ORDER BY MinHoursBeforeEvent DESC",
                new { policy.PolicyId })).Select(t => new RefundTierDto(t.MinHoursBeforeEvent, t.RefundPercent)).ToList();

            return new RefundPolicyDto(policy.PolicyId, policy.Name, policy.Description, policy.RequiresApproval, tiers);
        }

        /// <summary>Computes the refund that applies if the customer cancels right now.</summary>
        public RefundQuote Quote(RefundPolicyDto policy, decimal amountPaid, DateTime eventDate, DateTime? now = null)
        {
            var current = now ?? DateTime.Now;
            var hours = (int)Math.Floor((eventDate - current).TotalHours);
            var tier = policy.Tiers
                .OrderByDescending(t => t.MinHoursBeforeEvent)
                .FirstOrDefault(t => hours >= t.MinHoursBeforeEvent);

            var percent = tier?.RefundPercent ?? 0;
            if (eventDate <= current) percent = 0;

            percent = Math.Clamp(percent, 0, 100);
            var refund = Math.Round(amountPaid * percent / 100m, 2);
            return new RefundQuote(policy, percent, refund, amountPaid - refund, tier?.MinHoursBeforeEvent, hours);
        }

        /// <summary>Full refund quote used when the organizer cancels the event.</summary>
        public static RefundQuote FullRefund(RefundPolicyDto policy, decimal amountPaid, DateTime eventDate)
        {
            var hours = (int)Math.Floor((eventDate - DateTime.Now).TotalHours);
            return new RefundQuote(policy, 100, amountPaid, 0, 0, hours);
        }

        public async Task<RefundPolicyDto> ReplaceEventPolicyAsync(int eventId, PolicyUpsertRequest request)
        {
            ValidateTiers(request.Tiers);
            using var connection = await _context.OpenAsync();
            using var transaction = connection.BeginTransaction();

            try
            {
                var exists = await connection.ExecuteScalarAsync<int?>(
                    "SELECT EventId FROM Events WHERE EventId = @EventId AND IsDeleted = 0",
                    new { EventId = eventId }, transaction);
                if (exists is null) throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");

                await connection.ExecuteAsync(@"
                    UPDATE RefundPolicies SET IsActive = 0, UpdatedAt = GETDATE()
                    WHERE EventId = @EventId AND IsActive = 1", new { EventId = eventId }, transaction);

                var policyId = await connection.ExecuteScalarAsync<int>(@"
                    INSERT INTO RefundPolicies (EventId, Name, Description, RequiresApproval, IsActive, CreatedAt)
                    VALUES (@EventId, @Name, @Description, @RequiresApproval, 1, GETDATE());
                    SELECT CAST(SCOPE_IDENTITY() AS INT);",
                    new { EventId = eventId, request.Name, request.Description, request.RequiresApproval }, transaction);

                foreach (var tier in request.Tiers.OrderByDescending(t => t.MinHoursBeforeEvent))
                {
                    await connection.ExecuteAsync(@"
                        INSERT INTO RefundPolicyTiers (PolicyId, MinHoursBeforeEvent, RefundPercent)
                        VALUES (@PolicyId, @Hours, @Percent);",
                        new { PolicyId = policyId, Hours = tier.MinHoursBeforeEvent, Percent = tier.RefundPercent },
                        transaction);
                }

                await connection.ExecuteAsync(
                    "UPDATE Events SET RefundPolicyId = @PolicyId, UpdatedAt = GETDATE() WHERE EventId = @EventId",
                    new { PolicyId = policyId, EventId = eventId }, transaction);

                transaction.Commit();
                return await GetPolicyAsync(eventId);
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        public async Task<RefundPolicyDto> ResetEventPolicyAsync(int eventId)
        {
            using var connection = await _context.OpenAsync();
            await connection.ExecuteAsync(
                "UPDATE RefundPolicies SET IsActive = 0, UpdatedAt = GETDATE() WHERE EventId = @EventId AND IsActive = 1",
                new { EventId = eventId });
            await connection.ExecuteAsync(
                "UPDATE Events SET RefundPolicyId = NULL, UpdatedAt = GETDATE() WHERE EventId = @EventId",
                new { EventId = eventId });
            return await GetPolicyAsync(eventId);
        }

        public static void ValidateTiers(List<RefundTierDto>? tiers)
        {
            if (tiers is null || tiers.Count == 0)
                throw new ApiException("At least one refund tier is required.", 400, "INVALID_POLICY");

            if (tiers.Any(t => t.MinHoursBeforeEvent < 0 || t.RefundPercent < 0 || t.RefundPercent > 100))
                throw new ApiException("Refund percentages must be between 0 and 100 and hours cannot be negative.", 400, "INVALID_POLICY");

            var ordered = tiers.OrderByDescending(t => t.MinHoursBeforeEvent).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].MinHoursBeforeEvent == ordered[i - 1].MinHoursBeforeEvent)
                    throw new ApiException("Two refund tiers cannot use the same hour threshold.", 400, "INVALID_POLICY");
                if (ordered[i].RefundPercent > ordered[i - 1].RefundPercent)
                    throw new ApiException("Refund percentage must not increase as the event gets closer.", 400, "INVALID_POLICY");
            }
        }
    }

    public record RefundQuote(
        RefundPolicyDto Policy, int Percent, decimal RefundAmount, decimal CancellationFee,
        int? MatchedTierHours, int HoursUntilEvent);
}
