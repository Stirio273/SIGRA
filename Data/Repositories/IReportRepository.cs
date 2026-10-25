using SIGRA.Data.Models;
using SIGRA.Services;

namespace SIGRA.Data.Repositories;

public interface IReportRepository
{
    Task<WeeklyRequestsReportDto> GetWeeklyRequestsAsync(
        DateTime from,
        DateTime to);

    Task<RequestsByApplicationReportDto> GetRequestsByApplicationAsync(
        DateTime from,
        DateTime to);

    Task<SlaComplianceReportDto> GetSlaComplianceAsync(
        DateTime from,
        DateTime to,
        int? idClasseService = null);

    Task<MeanResolutionTimeDto> GetMeanResolutionTimeAsync(
        DateTime from,
        DateTime to);

    Task<LastTwoWeeksReportDto> GetLastTwoWeeksAsync();

    Task<int> GetTicketsEscaladesCountAsync();

    Task<int> GetTicketsRejetesCountAsync();
}