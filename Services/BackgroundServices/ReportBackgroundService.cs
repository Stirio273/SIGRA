using Microsoft.EntityFrameworkCore;
using SIGRA.Data;
using SIGRA.Data.Models;
using SIGRA.Views;

namespace SIGRA.Services;

public class ReportBackgroundService : BackgroundService
{
    private readonly ILogger<ReportBackgroundService> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly WeeklyReportViewModelMapper _mapper;

    public ReportBackgroundService(
        ILogger<ReportBackgroundService> logger,
        IServiceScopeFactory scopeFactory, WeeklyReportViewModelMapper mapper)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
        _mapper = mapper;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
             // Vérifie immédiatement au démarrage si un envoi a été manqué
            await TryGenerateAndSendReportAsync(stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                var delay = GetDelayUntilNextMonday8AM();

                _logger.LogInformation(
                    "Prochain rapport hebdomadaire prévu dans {delay}.", delay);

                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (TaskCanceledException)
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

    private static TimeSpan GetDelayUntilNextMonday8AM()
    {
        var now = DateTime.Now;
        var daysUntilMonday = ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7;
        var nextRun = now.Date.AddDays(daysUntilMonday).AddHours(8);

        if (nextRun <= now)
            nextRun = nextRun.AddDays(7);

        return nextRun - now;
    }

    // Lundi de la dernière semaine écoulée (le rapport couvre la semaine précédente, pas la semaine en cours)
    private static DateTime GetLastWeekMonday()
    {
        var now = DateTime.Now;
        var diff = (7 + (now.DayOfWeek - DayOfWeek.Monday)) % 7;
        return now.Date.AddDays(-diff - 7);
    }
}
