using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;

namespace EventBookingManagementSystem.Services
{
    public class EventSectionSpec
    {
        public string Name { get; set; } = "Standard";
        public int Percent { get; set; } = 100;
        public decimal Multiplier { get; set; } = 1m;
    }

    /// <summary>
    /// Builds the physical seat map for an event. Sections are distributed row-by-row so a row
    /// always belongs to exactly one section (VIP front rows, then premium, then standard), and
    /// every generated seat is unique on (EventId, RowLabel, SeatNumber).
    /// </summary>
    public class SeatMapService
    {
        public static List<EventSectionSpec> DefaultSections() => new()
        {
            new EventSectionSpec { Name = "VIP", Percent = 15, Multiplier = 1.75m },
            new EventSectionSpec { Name = "Premium", Percent = 25, Multiplier = 1.30m },
            new EventSectionSpec { Name = "Standard", Percent = 60, Multiplier = 1.00m }
        };

        public static List<EventSectionSpec> ParseSections(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return DefaultSections();
            try
            {
                var parsed = JsonSerializer.Deserialize<List<EventSectionSpec>>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                var sections = parsed?.Where(s => !string.IsNullOrWhiteSpace(s.Name) && s.Percent > 0).ToList();
                if (sections is null || sections.Count == 0) return DefaultSections();
                var totalPercent = sections.Sum(s => s.Percent);
                if (totalPercent != 100)
                {
                    // Normalise instead of failing the whole save; the UI also validates this.
                    foreach (var section in sections)
                    {
                        section.Percent = (int)Math.Round(section.Percent * 100.0 / totalPercent);
                    }
                }
                foreach (var section in sections)
                {
                    if (section.Multiplier <= 0) section.Multiplier = 1m;
                    section.Name = section.Name.Trim();
                }
                return sections;
            }
            catch (JsonException)
            {
                return DefaultSections();
            }
        }

        public async Task GenerateAsync(SqlConnection connection, SqlTransaction transaction,
            int eventId, int totalSeats, int seatsPerRow, string? sectionsJson)
        {
            if (totalSeats <= 0) throw new InvalidOperationException("Total seats must be greater than zero.");
            if (seatsPerRow <= 0) seatsPerRow = 10;

            var sections = ParseSections(sectionsJson);
            var rowCount = (int)Math.Ceiling(totalSeats / (double)seatsPerRow);

            var rowAllocations = new List<int>();
            var assigned = 0;
            for (var i = 0; i < sections.Count; i++)
            {
                if (i == sections.Count - 1)
                {
                    rowAllocations.Add(Math.Max(0, rowCount - assigned));
                }
                else
                {
                    var rowsForSection = Math.Max(1, (int)Math.Round(rowCount * sections[i].Percent / 100.0));
                    if (assigned + rowsForSection > rowCount - (sections.Count - i - 1))
                    {
                        rowsForSection = Math.Max(1, rowCount - assigned - (sections.Count - i - 1));
                    }
                    rowAllocations.Add(rowsForSection);
                    assigned += rowsForSection;
                }
            }

            var seats = new List<dynamic>();
            var generated = 0;
            for (var row = 0; row < rowCount && generated < totalSeats; row++)
            {
                var sectionIndex = 0;
                var cumulative = 0;
                for (var i = 0; i < rowAllocations.Count; i++)
                {
                    cumulative += rowAllocations[i];
                    if (row < cumulative) { sectionIndex = i; break; }
                    sectionIndex = i;
                }

                var section = sections[Math.Min(sectionIndex, sections.Count - 1)];
                var seatsThisRow = Math.Min(seatsPerRow, totalSeats - generated);
                var rowLabel = RowLabel(row);

                for (var seatInRow = 0; seatInRow < seatsThisRow; seatInRow++)
                {
                    seats.Add(new
                    {
                        EventId = eventId,
                        Section = section.Name,
                        RowLabel = rowLabel,
                        RowIndex = row,
                        SeatNumber = seatInRow + 1,
                        SeatIndex = seatInRow,
                        PriceMultiplier = section.Multiplier
                    });
                }
                generated += seatsThisRow;
            }

            const string insert = @"
                INSERT INTO Seats (EventId, Section, RowLabel, RowIndex, SeatNumber, SeatIndex, PriceMultiplier, Status, UpdatedAt)
                VALUES (@EventId, @Section, @RowLabel, @RowIndex, @SeatNumber, @SeatIndex, @PriceMultiplier, 'Available', GETDATE());";

            foreach (var batch in seats.Chunk(500))
            {
                await connection.ExecuteAsync(insert, batch, transaction);
            }
        }

        public async Task ClearAsync(SqlConnection connection, SqlTransaction transaction, int eventId)
        {
            await connection.ExecuteAsync(@"
                DELETE bs FROM BookingSeats bs
                INNER JOIN Seats s ON s.SeatId = bs.SeatId
                WHERE s.EventId = @EventId;", new { EventId = eventId }, transaction);

            await connection.ExecuteAsync("DELETE FROM Seats WHERE EventId = @EventId", new { EventId = eventId }, transaction);
        }

        public static string RowLabel(int zeroBasedRow)
        {
            // A..Z, AA..AZ, BA.. etc. 26 -> AA
            var value = zeroBasedRow;
            var label = string.Empty;
            do
            {
                label = (char)('A' + value % 26) + label;
                value = value / 26 - 1;
            } while (value >= 0);
            return label;
        }
    }
}
