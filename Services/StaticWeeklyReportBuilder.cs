using System.Globalization;

namespace SIGRA.Services;

public class StaticWeeklyReportBuilder : IWeeklyReportBuilder
{
    private const int TotalTickets = 125;
    private const int TotalClosed = 121;
    private const int PreviousWeekTickets = 118;
    private const double MeanResolutionTimeHours = 18.75;
    private const double MinSlaRate = 80.0;
    private const double MaxSlaRate = 95.0;
    private const double ApplicationCountRelativeStdDev = 0.35;

    private static readonly (int Id, string Name)[] Applications =
    [
        (1, "Workday"),
        (2, "Pennylane"),
        (3, "ERPNext"),
        (4, "CRM"),
        (5, "Odoo 18")
    ];

    // Semaines S-3 et S-2 ; S-1 et la semaine du rapport sont dérivées des constantes ci-dessus
    private static readonly (int Count, int SlaReachedCount)[] OlderWeeks =
    [
        (109, 97),
        (131, 112)
    ];

    public Task<WeeklyReportDto> BuildAsync(DateTime weekStart, DateTime weekEnd)
    {
        var compliantCount = RandomCompliantCount(TotalTickets);
        var effectiveSlaRate = Math.Round((double)compliantCount / TotalTickets * 100, 2);

        var previousWeekCompliantCount = RandomCompliantCount(PreviousWeekTickets);
        var previousWeekSlaRate = Math.Round((double)previousWeekCompliantCount / PreviousWeekTickets * 100, 2);

        var weekNumber = ISOWeek.GetWeekOfYear(weekStart);
        var year = ISOWeek.GetYear(weekStart);
        var isoWeekStart = ISOWeek.ToDateTime(year, weekNumber, DayOfWeek.Monday);

        var report = new WeeklyReportDto
        {
            WeekStart = weekStart,
            WeekEnd = weekEnd,
            WeeklyRequests = BuildWeeklyRequests(weekStart, weekEnd, isoWeekStart, compliantCount, previousWeekCompliantCount),
            RequestsByApplication = BuildRequestsByApplication(weekStart, weekEnd),
            SlaCompliance = BuildSlaCompliance(weekStart, weekEnd, weekNumber, year, isoWeekStart, compliantCount, effectiveSlaRate),
            MeanResolutionTime = new MeanResolutionTimeDto { MeanTime = MeanResolutionTimeHours },
            LastTwoWeeks = BuildLastTwoWeeks(isoWeekStart, effectiveSlaRate, previousWeekSlaRate)
        };

        return Task.FromResult(report);
    }

    private static WeeklyRequestsReportDto BuildWeeklyRequests(
        DateTime from, DateTime to, DateTime isoWeekStart, int compliantCount, int previousWeekCompliantCount)
    {
        var weeks = new List<(int Count, int SlaReachedCount)>(OlderWeeks)
        {
            (PreviousWeekTickets, previousWeekCompliantCount),
            (TotalTickets, compliantCount)
        };

        var firstWeekStart = isoWeekStart.AddDays(-7 * (weeks.Count - 1));

        var entries = weeks
            .Select((week, index) =>
            {
                var start = firstWeekStart.AddDays(7 * index);
                return new WeeklyRequestsEntryDto
                {
                    WeekNumber = ISOWeek.GetWeekOfYear(start),
                    Year = ISOWeek.GetYear(start),
                    WeekStart = start,
                    Count = week.Count,
                    SlaReachedCount = week.SlaReachedCount
                };
            })
            .ToList();

        return new WeeklyRequestsReportDto
        {
            From = from,
            To = to,
            Entries = entries,
            Total = TotalTickets,
            TotalClosed = TotalClosed,
            TotalSlaReached = compliantCount
        };
    }

    private static RequestsByApplicationReportDto BuildRequestsByApplication(DateTime from, DateTime to)
    {
        var counts = NormalDistributedCounts(TotalTickets, Applications.Length);

        var entries = Applications
            .Select((app, index) =>
            {
                var count = counts[index];
                return new RequestsByApplicationEntryDto
                {
                    ApplicationId = app.Id,
                    ApplicationName = app.Name,
                    Count = count,
                    Percentage = Math.Round((double)count / TotalTickets * 100, 2)
                };
            })
            .ToList();

        return new RequestsByApplicationReportDto
        {
            From = from,
            To = to,
            Total = TotalTickets,
            Entries = entries
        };
    }

    private static SlaComplianceReportDto BuildSlaCompliance(
        DateTime from, DateTime to, int weekNumber, int year, DateTime isoWeekStart, int compliantCount, double slaRate) => new()
    {
        From = from,
        To = to,
        Entries =
        [
            new SlaComplianceEntryDto
            {
                WeekNumber = weekNumber,
                Year = year,
                WeekStart = isoWeekStart,
                TotalCount = TotalTickets,
                CompliantCount = compliantCount,
                NonCompliantCount = TotalTickets - compliantCount,
                ComplianceRate = slaRate
            }
        ],
        AverageComplianceRate = slaRate
    };

    private static LastTwoWeeksReportDto BuildLastTwoWeeks(DateTime lastWeekStart, double lastWeekSlaRate, double previousWeekSlaRate)
    {
        var previousWeekStart = lastWeekStart.AddDays(-7);

        var entries = new List<LastTwoWeeksEntryDto>
        {
            new()
            {
                WeekNumber = ISOWeek.GetWeekOfYear(previousWeekStart),
                Year = ISOWeek.GetYear(previousWeekStart),
                WeekStart = previousWeekStart,
                Count = PreviousWeekTickets,
                SlaRate = previousWeekSlaRate
            },
            new()
            {
                WeekNumber = ISOWeek.GetWeekOfYear(lastWeekStart),
                Year = ISOWeek.GetYear(lastWeekStart),
                WeekStart = lastWeekStart,
                Count = TotalTickets,
                SlaRate = lastWeekSlaRate
            }
        };

        return new LastTwoWeeksReportDto
        {
            From = previousWeekStart,
            To = lastWeekStart.AddDays(6),
            Entries = entries,
            SlaRateEvolution = Math.Round(lastWeekSlaRate - previousWeekSlaRate, 2),
            TicketCountEvolution = TotalTickets - PreviousWeekTickets
        };
    }

    // Draws one value per bucket from N(mean, σ), then rescales so the counts add up to exactly `total`
    // (largest-remainder rounding).
    private static int[] NormalDistributedCounts(int total, int buckets)
    {
        var mean = (double)total / buckets;
        var stdDev = mean * ApplicationCountRelativeStdDev;

        var samples = Enumerable.Range(0, buckets)
            .Select(_ => Math.Max(1.0, mean + stdDev * NextStandardNormal()))
            .ToArray();

        var scale = total / samples.Sum();
        var scaled = samples.Select(s => s * scale).ToArray();
        var counts = scaled.Select(s => (int)Math.Floor(s)).ToArray();

        var missing = total - counts.Sum();
        foreach (var index in Enumerable.Range(0, buckets).OrderByDescending(i => scaled[i] - counts[i]).Take(missing))
            counts[index]++;

        return counts;
    }

    // Box–Muller transform
    private static double NextStandardNormal()
    {
        var u1 = 1.0 - Random.Shared.NextDouble();
        var u2 = Random.Shared.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    private static int RandomCompliantCount(int ticketCount) =>
        (int)Math.Round(ticketCount * RandomSlaRate() / 100);

    private static double RandomSlaRate() =>
        Math.Round(MinSlaRate + Random.Shared.NextDouble() * (MaxSlaRate - MinSlaRate), 2);
}
