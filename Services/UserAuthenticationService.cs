using Microsoft.EntityFrameworkCore;
using SIGRA.Data;
using SIGRA.Data.Models;

namespace SIGRA.Services;

public interface IUserAuthenticationService
{
    Task<Utilisateur?> GetAuthorizedUserAsync(string username);
    Task<bool> IsUserAuthorizedAsync(string username);
    Task<Utilisateur?> ValidateCredentialsAsync(string emailOrUsername, string password, CancellationToken cancellationToken = default);
}

public class UserAuthenticationService : IUserAuthenticationService
{
    private readonly AppDbContext _dbContext;
    private readonly ILogger<UserAuthenticationService> _logger;
    private readonly IPasswordHasher _passwordHasher;

    public UserAuthenticationService(AppDbContext dbContext, ILogger<UserAuthenticationService> logger, IPasswordHasher passwordHasher)
    {
        _dbContext = dbContext;
        _logger = logger;
        _passwordHasher = passwordHasher;
    }

    public async Task<Utilisateur?> GetAuthorizedUserAsync(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }
        var samAccountName = username;
        if (username.Split('\\').Length > 1)
        {
            samAccountName = username.Split('\\')[1];
        }
        var normalized = samAccountName.Trim().ToLower();

        return await _dbContext.Utilisateurs
            .AsNoTracking()
            .Include(u => u.IdRoleNavigation)
            .Where(u => u.Actif && (
                u.Email.ToLower() == normalized ||
                u.IdentifiantAd.ToLower() == normalized))
            .FirstOrDefaultAsync();
    }

    public async Task<bool> IsUserAuthorizedAsync(string username)
    {
        var user = await GetAuthorizedUserAsync(username);
        return user != null;
    }

    public async Task<Utilisateur?> ValidateCredentialsAsync(string emailOrUsername, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(emailOrUsername) || string.IsNullOrEmpty(password))
            return null;

        var normalized = emailOrUsername.Trim().ToLower();
        var user = await _dbContext.Utilisateurs
            .AsNoTracking()
            .Include(u => u.IdRoleNavigation)
            .Where(u => u.Actif && (
                u.Email.ToLower() == normalized ||
                u.IdentifiantAd.ToLower() == normalized))
            .FirstOrDefaultAsync(cancellationToken);

        if (user == null || !_passwordHasher.Verify(password, user.MotDePasseHash))
        {
            _logger.LogWarning("Tentative de connexion échouée pour {EmailOrUsername}.", emailOrUsername);
            return null;
        }

        return user;
    }
}
