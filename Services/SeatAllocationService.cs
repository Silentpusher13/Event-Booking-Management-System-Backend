using Dapper;
using EventBookingManagementSystem.Models;
using Microsoft.Data.SqlClient;

namespace EventBookingManagementSystem.Services
{
    /// <summary>
    /// Smart seat allocation. Rather than "first N seats", it scores every contiguous block of
    /// seats and picks the best one: preferred section first, then the row closest to the stage,
    /// then the block closest to the centre of the row. If no single row can fit the party it
    /// falls back to the best split across rows. All reads use UPDLOCK/HOLDLOCK so two concurrent
    /// bookings can never be handed the same seat.
    /// </summary>
    public class SeatAllocationService
    {
        public async Task<List<SeatRow>> AllocateAsync(SqlConnection connection, SqlTransaction transaction,
            EventRow eventRow, int count, string? sectionPreference)
        {
            var seats = (await connection.QueryAsync<SeatRow>(@"
                SELECT SeatId, EventId, Section, RowLabel, RowIndex, SeatNumber, SeatIndex, PriceMultiplier, Status, HeldUntil, BookingId
                FROM Seats WITH (UPDLOCK, HOLDLOCK)
                WHERE EventId = @EventId AND Status = 'Available'
                ORDER BY RowIndex, SeatIndex", new { EventId = eventRow.EventId }, transaction)).ToList();

            if (seats.Count < count) return new List<SeatRow>();

            var preference = string.IsNullOrWhiteSpace(sectionPreference) ? null : sectionPreference.Trim();

            List<SeatRow> pool;
            if (preference is null)
            {
                // No preference: allocate in the cheapest section that can fit the whole party, so the
                // quoted "from" price matches what the customer is actually charged.
                var bySection = seats
                    .GroupBy(s => s.Section)
                    .OrderBy(g => g.Max(s => s.PriceMultiplier))
                    .ToList();

                var cheapestFit = bySection.FirstOrDefault(g => g.Count() >= count);
                pool = cheapestFit?.ToList() ?? seats;
            }
            else
            {
                var preferred = seats
                    .Where(s => string.Equals(s.Section, preference, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                pool = preferred.Count >= count ? preferred : seats;
            }

            var hallCenter = (eventRow.SeatsPerRow - 1) / 2.0;
            var best = FindBestBlock(pool, count, hallCenter, preference);
            if (best.Count == count) return best;

            // No contiguous row can hold the group: take the best individual seats, row by row.
            return pool
                .OrderBy(s => s.RowIndex)
                .ThenBy(s => Math.Abs(s.SeatIndex - hallCenter))
                .Take(count)
                .OrderBy(s => s.RowIndex)
                .ThenBy(s => s.SeatIndex)
                .ToList();
        }

        private static List<SeatRow> FindBestBlock(List<SeatRow> pool, int count, double hallCenter, string? preference)
        {
            List<SeatRow>? bestBlock = null;
            var bestScore = double.MaxValue;

            foreach (var rowGroup in pool.GroupBy(s => s.RowIndex))
            {
                var rowSeats = rowGroup.OrderBy(s => s.SeatIndex).ToList();
                var run = new List<SeatRow>();

                foreach (var seat in rowSeats)
                {
                    if (run.Count > 0 && seat.SeatIndex != run[^1].SeatIndex + 1)
                    {
                        run.Clear();
                    }
                    run.Add(seat);

                    if (run.Count == count)
                    {
                        var center = (run[0].SeatIndex + run[^1].SeatIndex) / 2.0;
                        var sectionPenalty = preference is null ||
                                             string.Equals(run[0].Section, preference, StringComparison.OrdinalIgnoreCase)
                            ? 0
                            : 50;

                        var score = rowGroup.Key * 10.0
                                    + Math.Abs(center - hallCenter)
                                    + sectionPenalty;

                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestBlock = run.ToList();
                        }

                        run.RemoveAt(0);
                    }
                }
            }

            return bestBlock ?? new List<SeatRow>();
        }

        public static decimal SeatPrice(EventRow eventRow, SeatRow seat) =>
            Math.Round(eventRow.TicketPrice * seat.PriceMultiplier, 2);
    }
}
