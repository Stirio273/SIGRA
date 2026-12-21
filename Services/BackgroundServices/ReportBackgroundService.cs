using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SIGRA.Data;
using SIGRA.Domain.Options;
using SIGRA.Data.Models;
using SIGRA.Views;

namespace SIGRA.Services;

public class ReportBackgroundService : BackgroundService
{
    private readonly ILogger<ReportBackgroundService> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly WeeklyReportViewModelMapper _mapper;
    private readonly IOptionsMonitor<ReportScheduleOptions> _scheduleOptions;

    public ReportBackgroundService(
        ILogger<ReportBackgroundService> logger,
        IServiceScopeFactory scopeFactory, WeeklyReportViewModelMapper mapper,
        IOptionsMonitor<ReportScheduleOptions> scheduleOptions)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
        _mapper = mapper;
        _scheduleOptions = scheduleOptions;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
             // Vérifie immédiatement au démarrage si un envoi a été manqué
            // await TryGenerateAndSendReportAsync(stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await WaitForNextRunAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                await TryGenerateAndSendReportAsync(stoppingToken);
            }
        }
        catch (System.Exception e)
        {
            _logger.LogError(
                "Erreur BackgroundService concernant le rapport hebdomadaire {message}",
                e.Message);
            return;
        }
    }

    private async Task TryGenerateAndSendReportAsync(CancellationToken stoppingToken)
    {
        using var scope = _scopeFactory.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var reportBuilder = scope.ServiceProvider.GetRequiredService<IWeeklyReportBuilder>();
        var pdfGenerator = scope.ServiceProvider.GetRequiredService<IPdfReportGenerator>();
        var htmlBuilder = scope.ServiceProvider.GetRequiredService<IWeeklyReportHtmlBuilder>();
        var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();

        var weekStart = GetLastWeekMonday();
        var weekEnd = weekStart.AddDays(7);

        // Protection anti-doublon — même avec plusieurs instances
        var rapport = new Rapport
        {
            DateDebutSemaine = weekStart.ToUniversalTime(),
            TypeRapport = "Hebdomadaire",
            DateEnvoie = DateTime.UtcNow
        };

        db.Rapports.Add(rapport);

        try
        {
            // Tentative d'insertion — échoue si déjà envoyé (contrainte unique)
            await db.SaveChangesAsync(stoppingToken);
        }
        catch (DbUpdateException)
        {
            _logger.LogInformation(
                "Rapport déjà envoyé pour la semaine du {weekStart}, on ignore.",
                weekStart);
            return;
        }

        try
        {
            _logger.LogInformation("Génération du rapport hebdomadaire...");

            var report = await reportBuilder.BuildAsync(weekStart, weekEnd);
            var viewModel = _mapper.ToViewModel(report);
            var html = await htmlBuilder.BuildAsync(viewModel);
            var pdfContent = await pdfGenerator.GenerateFromHtmlAsync(html);

            await emailService.SendWeeklyReportAsync(pdfContent, report);

            _logger.LogInformation("Rapport hebdomadaire envoyé avec succès.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Erreur lors de la génération/envoi du rapport hebdomadaire.");

            // On retire l'entrée pour permettre un nouvel essai
            // (au prochain redémarrage ou déclenchement manuel)
            db.Rapports.Remove(rapport);
            await db.SaveChangesAsync(stoppingToken);
        }
    }

    // Re-reads the schedule on each configuration reload so a change to appsettings.json
    // applies to the wait already in progress.
    private async Task WaitForNextRunAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            var schedule = GetSchedule();
            var nextRun = GetNextRun(schedule.SendDay, schedule.SendTime);
            var remaining = nextRun - DateTime.Now;
            if (remaining <= TimeSpan.Zero)
                return;

            _logger.LogInformation(
                "Prochain rapport hebdomadaire prévu le {NextRun} (dans {Delay}).", nextRun, remaining);

            using var reloadCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            using var registration = _scheduleOptions.OnChange(_ => reloadCts.Cancel());

            try
            {
                await Task.Delay(remaining, reloadCts.Token);
                return;
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("Report schedule configuration reloaded.");
            }
        }
    }

    private ReportScheduleOptions GetSchedule()
    {
        var schedule = _scheduleOptions.CurrentValue;
        if (schedule.SendTime >= TimeSpan.Zero && schedule.SendTime < TimeSpan.FromDays(1))
            return schedule;

        _logger.LogWarning("Invalid ReportSchedule:SendTime value {SendTime}; falling back to 08:00.", schedule.SendTime);
        return new ReportScheduleOptions { SendDay = schedule.SendDay, SendTime = new TimeSpan(8, 0, 0) };
    }

    private static DateTime GetNextRun(DayOfWeek sendDay, TimeSpan sendTime)
    {
        var now = DateTime.Now;
        var daysUntilSendDay = ((int)sendDay - (int)now.DayOfWeek + 7) % 7;
        var nextRun = now.Date.AddDays(daysUntilSendDay).Add(sendTime);

        if (nextRun <= now)
            nextRun = nextRun.AddDays(7);

        return nextRun;
    }

    // Lundi de la dernière semaine écoulée (le rapport couvre la semaine précédente, pas la semaine en cours)
    private static DateTime GetLastWeekMonday()
    {
        var now = DateTime.Now;
        var diff = (7 + (now.DayOfWeek - DayOfWeek.Monday)) % 7;
        return now.Date.AddDays(-diff - 7);
    }
}
