namespace SIGRA.Domain.Options;

public class ReportScheduleOptions
{
    public DayOfWeek SendDay { get; set; } = DayOfWeek.Monday;
    public TimeSpan SendTime { get; set; } = new(8, 0, 0);
}
